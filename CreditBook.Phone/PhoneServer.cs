using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CreditBook.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CreditBook.Phone;

public record PhonePairing(string Code, DateTimeOffset ExpiresAt, bool CanWrite);

/// <summary>HTTPS access to the open ledger for paired phones on the local network.</summary>
public sealed partial class PhoneServer : IAsyncDisposable
{
    public const int DefaultPort = 47800;
    private const int MaxBodyBytes = 16 * 1024;

    private readonly Ledger _ledger;
    private readonly TimeProvider _clock;
    private readonly DeviceStore _devices;
    private readonly string _certificatePath;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _pairingSync = new();
    private readonly object _gate = new();
    private PhonePairing? _pairing;
    private int _failedAttempts;
    private WebApplication? _app;
    private X509Certificate2? _certificate;
    private int _active;
    private bool _paused;
    private TaskCompletionSource? _drained;
    // Names the ledger contents a phone is looking at; writes based on another one are refused.
    private volatile string _ledgerId = NewLedgerId();

    /// <summary>Raised on a server thread after each successful write from a phone.</summary>
    public event EventHandler? LedgerChanged;
    public event EventHandler? DevicesChanged;

    public PhoneServer(Ledger ledger, string statePath, TimeProvider? clock = null)
    {
        _ledger = ledger;
        _clock = clock ?? TimeProvider.System;
        var path = Path.GetFullPath(statePath);
        _devices = new DeviceStore(path + ".phones.json", _clock);
        _certificatePath = path + ".phone.pfx";
    }

    public bool IsRunning => _app is not null;
    public int Port { get; private set; }
    public DateTimeOffset Now => _clock.GetUtcNow();
    public bool Enabled { get => _devices.Enabled; set => _devices.Enabled = value; }
    public string? CertificateFingerprint => _certificate is null ? null : PhoneCertificate.Fingerprint(_certificate);
    public IReadOnlyList<PhoneAddress> Addresses => PhoneNetwork.Addresses();
    public IReadOnlyList<PhoneDevice> Devices => _devices.Devices;

    public async Task StartAsync(int port)
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_app is not null) return;
            _certificate ??= await Task.Run(() => PhoneCertificate.LoadOrCreate(_certificatePath, _clock.GetUtcNow())).ConfigureAwait(false);
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            // The desktop owns the process; the web host must not take over Ctrl+C or SIGTERM.
            builder.Services.AddSingleton<IHostLifetime, EmbeddedLifetime>();
            // A stalled phone connection must not keep the desktop from closing.
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
            builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxRequestBodySize = MaxBodyBytes;
                options.Listen(IPAddress.Any, port, listen => listen.UseHttps(_certificate));
            });
            var app = builder.Build();
            app.Run(HandleAsync);
            try { await OffCallerAsync(() => app.StartAsync()).ConfigureAwait(false); }
            catch (Exception ex)
            {
                await OffCallerAsync(() => app.DisposeAsync().AsTask()).ConfigureAwait(false);
                if (ex is IOException or SocketException)
                    throw new IOException($"Telefon sunucusu {port} numaralı bağlantı noktasında açılamadı. Bu numarayı başka bir program veya ikinci bir CreditBook kullanıyor olabilir.", ex);
                throw;
            }
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            Port = int.Parse(address[(address.LastIndexOf(':') + 1)..].TrimEnd('/'));
            _app = app;
        }
        finally { _lifecycle.Release(); }
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_app is null) return;
            bool wasPaused;
            lock (_gate) wasPaused = _paused;
            // Running writes finish before the caller releases the ledger.
            await DrainAsync().ConfigureAwait(false);
            try
            {
                try { await OffCallerAsync(() => _app.StopAsync()).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* Connections still open after the timeout are dropped. */ }
                await OffCallerAsync(() => _app.DisposeAsync().AsTask()).ConfigureAwait(false);
            }
            finally
            {
                _app = null;
                Port = 0;
                lock (_pairingSync) _pairing = null;
                if (!wasPaused) Resume();
            }
        }
        finally { _lifecycle.Release(); }
    }

    // ASP.NET Core continues on the caller's context. On a UI thread that waits for the result, neither would ever finish.
    private static Task OffCallerAsync(Func<Task> work) => Task.Run(work);

    public PhonePairing CreatePairing(bool canWrite)
    {
        lock (_pairingSync)
        {
            _failedAttempts = 0;
            return _pairing = new PhonePairing(RandomNumberGenerator.GetInt32(100_000_000).ToString("D8"),
                _clock.GetUtcNow().AddMinutes(5), canWrite);
        }
    }

    /// <summary>The code that can still be used, or null when it was used, cancelled or expired.</summary>
    public PhonePairing? ActivePairing
    {
        get { lock (_pairingSync) return _pairing is { } p && _clock.GetUtcNow() < p.ExpiresAt ? p : null; }
    }

    private (PhoneDevice Device, string Key)? TryPair(string code, string name)
    {
        string key;
        lock (_pairingSync)
        {
            if (ActivePairing is not { } pairing) return null;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(pairing.Code)))
            {
                if (++_failedAttempts >= 5) _pairing = null;
                return null;
            }
            key = _devices.Add(name, pairing.CanWrite);
            _pairing = null;
        }
        var device = _devices.Authenticate(key)!;
        Raise(DevicesChanged);
        return (device, key);
    }

    public void Revoke(string id)
    {
        if (!_devices.Remove(id)) return;
        lock (_replays) _replays.Remove(id);
        Raise(DevicesChanged);
    }

    /// <summary>Waits for running requests; later API requests get 503 until <see cref="Resume"/>.</summary>
    public async Task PauseAsync()
    {
        await DrainAsync().ConfigureAwait(false);
        // The ledger is about to be replaced, so remembered answers and open phone forms no longer describe it.
        _ledgerId = NewLedgerId();
        lock (_replays) _replays.Clear();
    }

    private static string NewLedgerId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    public void Resume()
    {
        lock (_gate) { _paused = false; _drained = null; }
    }

    private Task DrainAsync()
    {
        lock (_gate)
        {
            _paused = true;
            if (_active == 0) return Task.CompletedTask;
            return (_drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
    }

    private bool TryEnter()
    {
        lock (_gate)
        {
            if (_paused) return false;
            _active++;
            return true;
        }
    }

    private void Exit()
    {
        lock (_gate)
            if (--_active == 0) _drained?.TrySetResult();
    }

    // A failing desktop listener must not turn a committed write into an error for the phone.
    private void Raise(EventHandler? handler)
    {
        try { handler?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Phone event handler failed: {0}", ex); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _certificate?.Dispose();
        _certificate = null;
    }

    private sealed class EmbeddedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
