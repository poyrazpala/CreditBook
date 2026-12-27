using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PocketFull.Phone;

public record PhoneDevice(string Id, string Name, bool CanWrite, DateTimeOffset AddedAt, DateTimeOffset LastSeenAt);

/// <summary>Paired phones and the on/off choice. Only the SHA-256 of each device key is stored.</summary>
internal sealed class DeviceStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly TimeProvider _clock;
    private readonly object _sync = new();
    private State _state = new();

    private sealed class State
    {
        public bool Enabled { get; set; }
        public List<Entry> Devices { get; set; } = [];
    }

    private sealed class Entry
    {
        public string Id { get; set; } = "";
        public string KeyHash { get; set; } = "";
        public string Name { get; set; } = "";
        public bool CanWrite { get; set; }
        public DateTimeOffset AddedAt { get; set; }
        public DateTimeOffset LastSeenAt { get; set; }
        public PhoneDevice Snapshot() => new(Id, Name, CanWrite, AddedAt, LastSeenAt);
    }

    public DeviceStore(string path, TimeProvider clock)
    {
        _path = path;
        _clock = clock;
        // A damaged file means no paired phones and access off; it never blocks the desktop.
        try { if (File.Exists(path)) _state = JsonSerializer.Deserialize<State>(File.ReadAllBytes(path), Json) ?? new State(); }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public bool Enabled
    {
        get { lock (_sync) return _state.Enabled; }
        set { lock (_sync) { _state.Enabled = value; Save(); } }
    }

    public IReadOnlyList<PhoneDevice> Devices
    {
        get { lock (_sync) return _state.Devices.Where(Active).Select(d => d.Snapshot()).ToList(); }
    }

    public string Add(string name, bool canWrite)
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = _clock.GetUtcNow();
        lock (_sync)
        {
            _state.Devices.RemoveAll(d => !Active(d));
            var entry = new Entry { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)), KeyHash = Convert.ToHexString(Hash(key)),
                Name = name, CanWrite = canWrite, AddedAt = now, LastSeenAt = now };
            _state.Devices.Add(entry);
            try { Save(); }
            catch { _state.Devices.Remove(entry); throw; }
        }
        return key;
    }

    public PhoneDevice? Authenticate(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var hash = Hash(key);
        lock (_sync)
        {
            Entry? match = null;
            foreach (var entry in _state.Devices)
                if (CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(entry.KeyHash))) match = entry;
            if (match is null || !Active(match)) return null;
            var now = _clock.GetUtcNow();
            if (now - match.LastSeenAt >= TimeSpan.FromMinutes(1))
            {
                match.LastSeenAt = now;
                try { Save(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return match.Snapshot();
        }
    }

    public bool Remove(string id)
    {
        lock (_sync)
        {
            var index = _state.Devices.FindIndex(d => d.Id == id);
            if (index < 0) return false;
            var removed = _state.Devices[index];
            _state.Devices.RemoveAt(index);
            // A phone that would come back after a restart must not look disconnected.
            try { Save(); }
            catch { _state.Devices.Insert(index, removed); throw; }
            return true;
        }
    }

    private bool Active(Entry entry) => _clock.GetUtcNow() - entry.AddedAt < Lifetime;
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
    private void Save() => PhoneFiles.Write(_path, JsonSerializer.SerializeToUtf8Bytes(_state, Json));
}
