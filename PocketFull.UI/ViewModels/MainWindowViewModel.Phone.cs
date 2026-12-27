using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using PocketFull.Phone;
using PocketFull.Storage;

namespace PocketFull.UI.ViewModels;

public partial class MainWindowViewModel
{
    private readonly Func<Ledger, PhoneServer>? _phoneFactory;
    private PhoneServer? _phone;
    private bool _phoneStartAttempted;
    [ObservableProperty] private bool isPhoneRunning;
    public int PhonePort { get; init; } = PhoneServer.DefaultPort;

    public PhoneServer GetPhoneServer()
    {
        if (_phone is not null) return _phone;
        var ledger = _ledger ?? throw new InvalidOperationException("Defter henüz açılmadı.");
        _phone = _phoneFactory?.Invoke(ledger) ?? new PhoneServer(ledger, ledger.DatabasePath);
        var ui = SynchronizationContext.Current;
        _phone.LedgerChanged += (_, _) =>
        {
            if (ui is null) _ = RefreshInBackgroundAsync();
            else ui.Post(_ => _ = RefreshInBackgroundAsync(), null);
        };
        return _phone;
    }

    /// <summary>Turns phone access on or off and remembers the choice.</summary>
    public async Task SetPhoneEnabledAsync(bool enabled)
    {
        var server = GetPhoneServer();
        try
        {
            if (enabled) await server.StartAsync(PhonePort);
            else await server.StopAsync();
            server.Enabled = enabled;
        }
        finally { IsPhoneRunning = server.IsRunning; }
    }

    private async Task StartPhoneIfEnabledAsync()
    {
        _phoneStartAttempted = true;
        try
        {
            var server = GetPhoneServer();
            if (!server.Enabled) return;
            await server.StartAsync(PhonePort);
            IsPhoneRunning = server.IsRunning;
        }
        catch (Exception ex) { ErrorMessage = "Telefon erişimi açılamadı: " + ex.Message; }
    }

    public void ShutdownPhone()
    {
        if (_phone is { } phone) Task.Run(async () => await phone.DisposeAsync()).GetAwaiter().GetResult();
    }
}
