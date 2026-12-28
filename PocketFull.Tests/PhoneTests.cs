using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketFull.Core;
using PocketFull.Phone;
using PocketFull.Storage;
using PocketFull.Storage.Backup;
using PocketFull.UI.ViewModels;
using PocketFull.UI.Views;

public static class PhoneTests
{
    private const string Cookie = "__Host-pocketfull";
    private static string Today => DateTime.Today.ToString("yyyy-MM-dd");

    /// <summary>Real Kestrel on a free port, a temporary ledger and nothing else.</summary>
    /// <summary>A UI thread that is busy waiting: nothing posted to it ever runs.</summary>
    private sealed class BlockedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    private sealed class Rig : IDisposable
    {
        public string Folder { get; } = Path.Combine(Path.GetTempPath(), "pocketfull-phone-" + Guid.NewGuid().ToString("N"));
        public string Database => Path.Combine(Folder, "phone.db");
        public Ledger Ledger { get; }
        public PhoneServer Server { get; private set; }
        private readonly TimeProvider? _clock;

        public Rig(TimeProvider? clock = null)
        {
            Directory.CreateDirectory(Folder);
            _clock = clock;
            Ledger = new Ledger(Database, clock);
            Server = new PhoneServer(Ledger, Database, clock);
            Start(Server);
        }

        public void Restart()
        {
            Server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Server = new PhoneServer(Ledger, Database, _clock);
            Start(Server);
        }

        private static void Start(PhoneServer server) => server.StartAsync(0).GetAwaiter().GetResult();

        public Client Connect(bool canWrite = true, string name = "Test telefonu")
        {
            var client = new Client(Server);
            var code = Server.CreatePairing(canWrite).Code;
            Status(200, client.Post("/api/pair", new { code, name }, key: null));
            return client;
        }

        public void Dispose()
        {
            Server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(Folder, true);
        }
    }

    private sealed record Answer(int Status, string Text, HttpResponseMessage Response)
    {
        public JsonElement Json => JsonDocument.Parse(Text).RootElement;
        public string Header(string name) => Response.Headers.TryGetValues(name, out var values) ? string.Join(",", values)
            : Response.Content.Headers.TryGetValues(name, out var content) ? string.Join(",", content) : "";
    }

    private sealed class Client
    {
        private readonly HttpClient _http;
        public string Base { get; }
        public string? Key { get; set; }
        public string CookieName { get; set; } = Cookie;
        /// <summary>The ledger id the phone last saw; sent with every write.</summary>
        public string? Ledger { get; set; }

        public Client(PhoneServer server)
        {
            var fingerprint = server.CertificateFingerprint!;
            _http = new HttpClient(new HttpClientHandler
            {
                UseCookies = false, UseProxy = false,
                ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                    certificate!.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) == fingerprint.Replace(":", "")
            }) { Timeout = TimeSpan.FromSeconds(60) };
            Base = $"https://127.0.0.1:{server.Port}";
        }

        public async Task<Answer> SendAsync(HttpMethod method, string path, string? body = null, string? key = null,
            string? origin = null, string? host = null, string type = "application/json")
        {
            using var request = new HttpRequestMessage(method, Base + path);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, type);
            if (Key is not null) request.Headers.Add("Cookie", $"{CookieName}={Key}");
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            if (method == HttpMethod.Post && Ledger is not null && path != "/api/pair") request.Headers.Add("X-Ledger", Ledger);
            if (origin is not null) request.Headers.Add("Origin", origin);
            if (host is not null) request.Headers.Host = host;
            var response = await _http.SendAsync(request).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (path == "/api/pair" && response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                Key = cookies.Single().Split(';')[0][(Cookie.Length + 1)..];
                Ledger = JsonDocument.Parse(text).RootElement.GetProperty("ledger").GetString();
            }
            return new Answer((int)response.StatusCode, text, response);
        }

        public void SeeLedger() => Ledger = Get("/api/session").Json.GetProperty("ledger").GetString();
        public Answer Get(string path, string? host = null) => SendAsync(HttpMethod.Get, path, host: host).GetAwaiter().GetResult();
        public Task<Answer> PostAsync(string path, object body, string? key) => SendAsync(HttpMethod.Post, path, JsonSerializer.Serialize(body), key);
        public Answer Post(string path, object body) => Post(path, body, Guid.NewGuid().ToString("N"));
        public Answer Post(string path, object body, string? key) => PostAsync(path, body, key).GetAwaiter().GetResult();
    }

    private static void Status(int expected, Answer answer)
    {
        if (answer.Status != expected) throw new Exception($"Expected HTTP {expected}, got {answer.Status}: {answer.Text}");
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
    }
    private static void True(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Wait(Func<bool> done, string what)
    {
        if (!SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20))) throw new Exception("Timed out: " + what);
    }
    private static decimal Balance(Ledger ledger, int customer) => ledger.GetAccount(customer).Customer.Balance;
    private static int Customer(Ledger ledger, decimal debt, string name = "Ahmet Yılmaz", string phone = "05551234567")
    {
        var id = ledger.AddCustomer(name, phone);
        if (debt > 0) ledger.AddDebt(id, debt, "Satış", DateTime.Today);
        return id;
    }
    private static object Payment(string amount, string? date = null) => new { amount, date = date ?? Today };

    public static void Run(Action<string, Action> test)
    {
        test("Phone server stops even when the caller blocks the UI thread", () =>
        {
            using var rig = new Rig();
            rig.Connect();   // the phone's connection stays open
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new BlockedContext());
            Task stop, start;
            try
            {
                stop = rig.Server.StopAsync();
                True(stop.Wait(TimeSpan.FromSeconds(15)), "Stopping waits for the blocked thread");
                start = rig.Server.StartAsync(0);
                True(start.Wait(TimeSpan.FromSeconds(15)), "Starting waits for the blocked thread");
            }
            finally { SynchronizationContext.SetSynchronizationContext(before); }
        });
        test("Phone pairing rejects a wrong code", () =>
        {
            using var rig = new Rig();
            var client = new Client(rig.Server);
            var code = rig.Server.CreatePairing(true).Code;
            True(code.Length == 8 && code.All(char.IsAsciiDigit), "Code is not eight digits");
            var wrong = code == "00000000" ? "00000001" : "00000000";
            Status(400, client.Post("/api/pair", new { code = wrong, name = "x" }, null));
            Equal(0, rig.Server.Devices.Count);
            var paired = client.Post("/api/pair", new { code, name = "Ayşe'nin telefonu" }, null);
            Status(200, paired);
            var cookie = paired.Header("Set-Cookie").ToLowerInvariant();
            foreach (var attribute in new[] { "httponly", "secure", "samesite=strict", "max-age=15552000" })
                True(cookie.Contains(attribute), "Cookie lacks " + attribute);
            var session = client.Get("/api/session");
            Equal("Ayşe'nin telefonu", session.Json.GetProperty("name").GetString());
            Equal(true, session.Json.GetProperty("canWrite").GetBoolean());
            Equal(Today, session.Json.GetProperty("today").GetString());
            client.CookieName = "__Host-creditbook"; // A phone that was paired before the product was renamed.
            Status(200, client.Get("/api/session"));
        });
        test("Phone pairing code expires after five minutes", () =>
        {
            var clock = new MutableClock(DateTimeOffset.UtcNow);
            using var rig = new Rig(clock);
            var code = rig.Server.CreatePairing(true).Code;
            clock.Value = clock.Value.AddMinutes(5).AddSeconds(1);
            Equal<PhonePairing?>(null, rig.Server.ActivePairing);
            Status(400, new Client(rig.Server).Post("/api/pair", new { code, name = "x" }, null));
            var client = rig.Connect();
            clock.Value = clock.Value.AddDays(181);
            Status(401, client.Get("/api/session"));
        });
        test("Phone pairing code works only once", () =>
        {
            using var rig = new Rig();
            var code = rig.Server.CreatePairing(true).Code;
            Status(200, new Client(rig.Server).Post("/api/pair", new { code, name = "a" }, null));
            Status(400, new Client(rig.Server).Post("/api/pair", new { code, name = "b" }, null));
            Equal(1, rig.Server.Devices.Count);
        });
        test("Phone pairing code is cancelled after five wrong attempts", () =>
        {
            using var rig = new Rig();
            var client = new Client(rig.Server);
            var old = rig.Server.CreatePairing(true).Code;
            var code = rig.Server.CreatePairing(true).Code;
            if (old != code) Status(400, client.Post("/api/pair", new { code = old, name = "x" }, null));
            var wrong = code == "00000000" ? "00000001" : "00000000";
            for (var attempt = old != code ? 1 : 0; attempt < 5; attempt++)
                Status(400, client.Post("/api/pair", new { code = wrong, name = "x" }, null));
            Status(400, client.Post("/api/pair", new { code, name = "x" }, null));
            Equal(0, rig.Server.Devices.Count);
        });
        test("Phone requests without a device key get 401", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = new Client(rig.Server);
            foreach (var path in new[] { "/api/session", "/api/overview", $"/api/customers/{customer}" }) Status(401, client.Get(path));
            Status(401, client.Post($"/api/customers/{customer}/payments", Payment("10")));
            client.Key = "forged";
            Status(401, client.Get("/api/overview"));
            Equal(100m, Balance(rig.Ledger, customer));
        });
        test("Phone read-only device gets 403 on writes", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect(canWrite: false);
            Status(200, client.Get($"/api/customers/{customer}"));
            Status(403, client.Post($"/api/customers/{customer}/payments", Payment("10")));
            Status(403, client.Post("/api/customers", new { name = "x", phone = "05550000000" }));
            Equal(100m, Balance(rig.Ledger, customer));
        });
        test("Revoked phone gets 401 on its next request", () =>
        {
            using var rig = new Rig();
            var changes = 0;
            rig.Server.DevicesChanged += (_, _) => changes++;
            var first = rig.Connect(name: "Bir");
            var second = rig.Connect(name: "İki");
            Status(200, first.Get("/api/session"));
            rig.Server.Revoke(rig.Server.Devices.Single(d => d.Name == "Bir").Id);
            Status(401, first.Get("/api/session"));
            Status(200, second.Get("/api/session"));
            Equal(3, changes);
        });
        test("Ten concurrent collections with one key write one record", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            var changes = 0;
            rig.Server.LedgerChanged += (_, _) => Interlocked.Increment(ref changes);
            var key = Guid.NewGuid().ToString("N");
            var answers = Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() =>
                client.PostAsync($"/api/customers/{customer}/payments", Payment("25,50"), key)))).GetAwaiter().GetResult();
            foreach (var answer in answers) { Status(200, answer); Equal(answers[0].Text, answer.Text); }
            Equal(1, rig.Ledger.GetAccount(customer).Payments.Count);
            Equal(74.50m, Balance(rig.Ledger, customer));
            Equal(1, changes);
            Status(400, client.Post($"/api/customers/{customer}/payments", Payment("1"), key: null));
        });
        test("Reused key with a different body gets 409", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            var key = Guid.NewGuid().ToString("N");
            Status(200, client.Post($"/api/customers/{customer}/payments", Payment("10"), key));
            Status(409, client.Post($"/api/customers/{customer}/payments", Payment("11"), key));
            Status(409, client.Post($"/api/customers/{customer}/debts", Payment("10"), key));
            Equal(90m, Balance(rig.Ledger, customer));
        });
        test("Excess phone collection returns 400 and leaves the ledger unchanged", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            var revision = rig.Ledger.GetRevision();
            var excess = client.Post($"/api/customers/{customer}/payments", Payment("100,01"));
            Status(400, excess);
            True(excess.Json.GetProperty("error").GetString()!.Contains("fazla olamaz"), excess.Text);
            foreach (var amount in new[] { "1.000", "12.5", "0", "-5", "1,001", "", "abc" })
                Status(400, client.Post($"/api/customers/{customer}/payments", Payment(amount)));
            Status(400, client.Post($"/api/customers/{customer}/payments", new { amount = 5, date = Today }));
            Status(400, client.SendAsync(HttpMethod.Post, $"/api/customers/{customer}/payments", "{bad", "bad-json-key").GetAwaiter().GetResult());
            Equal(revision, rig.Ledger.GetRevision());
        });
        test("Phone collections can be back-dated but not before the debt", () =>
        {
            using var rig = new Rig();
            var customer = rig.Ledger.AddCustomer("Ali", "05551234567");
            rig.Ledger.AddDebt(customer, 100, null, DateTime.Today.AddDays(-5));
            var client = rig.Connect();
            var path = $"/api/customers/{customer}/payments";
            string Day(int days) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd");
            Status(400, client.Post(path, Payment("10", Day(-6))));
            Status(400, client.Post(path, Payment("10", Day(1))));
            Status(400, client.Post(path, Payment("10", "05.01.2026")));
            Status(200, client.Post(path, Payment("40", Day(-2))));
            Equal(DateTime.Today.AddDays(-2), rig.Ledger.GetAccount(customer).Payments.Single().Date);
            var before = DateTime.Now;
            Status(200, client.Post(path, Payment("10")));
            var today = rig.Ledger.GetAccount(customer).Payments.First().Date;
            True(today >= before && today <= DateTime.Now, "Today's collection lost its time of day");
        });
        test("Same-name customers stay separate on the phone", () =>
        {
            using var rig = new Rig();
            var first = Customer(rig.Ledger, 0);
            var second = Customer(rig.Ledger, 0, phone: "05551234568");
            rig.Ledger.AddDebt(second, 500, null, DateTime.Today.AddDays(-60));
            var client = rig.Connect();
            var overview = client.Get("/api/overview").Json;
            Equal(500m, overview.GetProperty("totalReceivable").GetDecimal());
            Equal(500m, overview.GetProperty("totalOverdue").GetDecimal());
            var rows = overview.GetProperty("customers").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetInt32());
            Equal(0m, rows[first].GetProperty("overdue").GetDecimal());
            Equal(500m, rows[second].GetProperty("overdue").GetDecimal());
            Equal("05551234568", rows[second].GetProperty("phone").GetString());
            var account = client.Get($"/api/customers/{second}").Json;
            Equal("05551234568", account.GetProperty("customer").GetProperty("phone").GetString());
            Equal(true, account.GetProperty("debts")[0].GetProperty("isOverdue").GetBoolean());
            Equal(0, client.Get($"/api/customers/{first}").Json.GetProperty("debts").GetArrayLength());
        });
        test("Foreign Origin, Host, content type and oversized bodies are rejected", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            var path = $"/api/customers/{customer}/payments";
            var body = JsonSerializer.Serialize(Payment("10"));
            Answer Send(string? origin = null, string? host = null, string type = "application/json", string? text = null) =>
                client.SendAsync(HttpMethod.Post, path, text ?? body, Guid.NewGuid().ToString("N"), origin, host, type).GetAwaiter().GetResult();
            Status(403, Send(origin: "https://evil.example"));
            Status(403, Send(origin: "null"));
            Status(403, Send(origin: client.Base.Replace("https", "http")));
            Status(403, Send(host: "evil.example"));
            Status(403, client.Get("/api/overview", host: "attacker.com:47800"));
            Status(403, client.Get("/", host: "127.0.0.1.nip.io"));
            Status(415, Send(type: "text/plain"));
            Status(413, Send(text: "{\"amount\":\"" + new string('1', 17000) + "\"}"));
            Equal(100m, Balance(rig.Ledger, customer));
            foreach (var host in new[] { "localhost", "dukkan.local", "pc.tail1234.ts.net", "192.168.1.5:47800" })
                Status(200, client.Get("/api/overview", host));
            Status(200, Send(origin: client.Base));
        });
        test("Paused phone server answers 503 after running writes finish", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            Task<Answer> write;
            Task pause;
            using (var blocker = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + rig.Database))
            {
                blocker.Open();
                using var command = blocker.CreateCommand();
                command.CommandText = "BEGIN IMMEDIATE"; command.ExecuteNonQuery();
                write = Task.Run(() => client.PostAsync($"/api/customers/{customer}/payments", Payment("10"), "held-write-key"));
                Thread.Sleep(1000);
                pause = rig.Server.PauseAsync();
                Thread.Sleep(200);
                True(!pause.IsCompleted, "Pause did not wait for the running write");
                Status(503, client.Get("/api/session"));
                command.CommandText = "COMMIT"; command.ExecuteNonQuery();
            }
            Status(200, write.GetAwaiter().GetResult());
            True(pause.Wait(TimeSpan.FromSeconds(10)), "Pause never finished");
            Status(503, client.Post($"/api/customers/{customer}/payments", Payment("10")));
            Status(200, client.Get("/"));
            rig.Server.Resume();
            Status(200, client.Get("/api/session"));
            Equal(90m, Balance(rig.Ledger, customer));
        });
        test("Restart keeps paired phones, certificate and the on/off choice", () =>
        {
            using var rig = new Rig();
            Equal(false, rig.Server.Enabled);
            rig.Server.Enabled = true;
            var key = rig.Connect().Key;
            var fingerprint = rig.Server.CertificateFingerprint;
            rig.Restart();
            Equal(true, rig.Server.Enabled);
            Equal(fingerprint, rig.Server.CertificateFingerprint);
            Status(200, new Client(rig.Server) { Key = key }.Get("/api/session"));
        });
        test("Phone state file holds no plain key and is owner-only", () =>
        {
            using var rig = new Rig();
            var client = rig.Connect();
            var state = File.ReadAllText(rig.Database + ".phones.json");
            True(client.Key!.Length >= 43 && !state.Contains(client.Key), "Device key is stored in clear text");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(client.Key)));
            True(state.Contains(hash), "Key hash is missing");
            if (!OperatingSystem.IsWindows())
                foreach (var file in new[] { ".phones.json", ".phone.pfx" })
                    Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(rig.Database + file));
        });
        test("Desktop and phone writing together keep correct totals", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 1000);
            var client = rig.Connect();
            var desktop = Task.Run(() =>
            {
                for (var i = 0; i < 20; i++) { rig.Ledger.AddDebt(customer, 10, null, DateTime.Today); rig.Ledger.RecordPayment(customer, 3, DateTime.Now); }
            });
            var phone = Enumerable.Range(0, 20).Select(_ => Task.Run(() => client.PostAsync($"/api/customers/{customer}/payments", Payment("5"), Guid.NewGuid().ToString("N")))).ToArray();
            foreach (var answer in Task.WhenAll(phone).GetAwaiter().GetResult()) Status(200, answer);
            desktop.GetAwaiter().GetResult();
            var account = rig.Ledger.GetAccount(customer);
            Equal(1040m, account.Customer.Balance);
            Equal(40, account.Payments.Count);
            Equal(160m, account.Payments.Sum(p => p.Amount));
        });
        test("Phone page has no inline script and sends security headers", () =>
        {
            using var rig = new Rig();
            var client = new Client(rig.Server);
            var page = client.Get("/");
            Status(200, page);
            True(Regex.Matches(page.Text, "<script\\b[^>]*>(.*?)</script>", RegexOptions.Singleline)
                .All(m => m.Value.Contains("src=") && m.Groups[1].Value.Trim().Length == 0), "Inline script found");
            True(!Regex.IsMatch(page.Text, "<style|\\sstyle=|\\son\\w+=", RegexOptions.IgnoreCase), "Inline style or handler found");
            Equal("default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'", page.Header("Content-Security-Policy"));
            Equal("nosniff", page.Header("X-Content-Type-Options"));
            Equal("no-referrer", page.Header("Referrer-Policy"));
            Equal("no-store", client.Get("/api/session").Header("Cache-Control"));
            foreach (var file in new[] { "/app.css", "/app.js", "/manifest.webmanifest", "/icon.png" }) Status(200, client.Get(file));
            True(!client.Get("/app.js").Text.Contains("innerHTML"), "innerHTML is used");
            Status(404, client.Get("/phone.db"));
        });
        test("Phone actions cover customers, debts, due dates, voids, settlement and reversal", () =>
        {
            using var rig = new Rig();
            var client = rig.Connect();
            var created = client.Post("/api/customers", new { name = "Şule Işık", phone = "05551234567" });
            Status(200, created);
            var customer = created.Json.GetProperty("id").GetInt32();
            Status(400, client.Post("/api/customers", new { name = "x", phone = "05551234567" }));
            int Debt(string amount)
            {
                var answer = client.Post($"/api/customers/{customer}/debts", new { amount, description = "Un", date = Today, dueDate = "" });
                Status(200, answer);
                return answer.Json.GetProperty("id").GetInt32();
            }
            var first = Debt("125,50");
            var second = Debt("40");
            Equal(DateTime.Today.AddDays(30), rig.Ledger.GetAccount(customer).Debts.First().DueDate);
            var due = DateTime.Today.AddDays(45).ToString("yyyy-MM-dd");
            Status(400, client.Post($"/api/debts/{first}/due-date", new { dueDate = due, reason = " " }));
            Status(200, client.Post($"/api/debts/{first}/due-date", new { dueDate = due, reason = "Görüşüldü" }));
            Status(400, client.Post($"/api/debts/{second}/void", new { }));
            Status(200, client.Post($"/api/debts/{second}/void", new { reason = "Mükerrer" }));
            Status(200, client.Post($"/api/debts/{first}/settle", new { outstanding = "125.50" }));
            Equal(0m, Balance(rig.Ledger, customer));
            var payment = rig.Ledger.GetAccount(customer).Payments.Single().Id;
            Status(400, client.Post($"/api/payments/{payment}/reverse", new { reason = "" }));
            Status(200, client.Post($"/api/payments/{payment}/reverse", new { reason = "Yanlış" }));
            Equal(125.50m, Balance(rig.Ledger, customer));
            var account = client.Get($"/api/customers/{customer}").Json;
            Equal(1, account.GetProperty("dueDateChanges").GetArrayLength());
            Equal(true, account.GetProperty("payments")[0].GetProperty("isReversed").GetBoolean());
            Status(400, client.Get("/api/customers/999"));
            Status(404, client.Post("/api/debts/abc/settle", new { }));
            Status(404, client.Post("/api/unknown", new { }));
        });
        test("Busy phone port is reported in Turkish", () =>
        {
            using var rig = new Rig();
            var other = new PhoneServer(rig.Ledger, rig.Database);
            try { other.StartAsync(rig.Server.Port).GetAwaiter().GetResult(); throw new Exception("Second server took the port"); }
            catch (IOException ex) { True(ex.Message.Contains("açılamadı"), ex.Message); }
            Equal(false, other.IsRunning);
            other.DisposeAsync().AsTask().GetAwaiter().GetResult();
        });
        test("Phone addresses skip loopback and mark private and Tailscale ranges", () =>
        {
            PhoneAddress? Of(string ip) => PhoneNetwork.Classify(IPAddress.Parse(ip));
            foreach (var ip in new[] { "127.0.0.1", "169.254.3.4", "::1", "0.0.0.0" }) Equal<PhoneAddress?>(null, Of(ip));
            foreach (var ip in new[] { "10.1.2.3", "172.16.0.1", "172.31.255.1", "192.168.1.5" }) Equal(true, Of(ip)!.IsPrivate);
            foreach (var ip in new[] { "172.32.0.1", "8.8.8.8", "100.128.0.1" }) Equal(new PhoneAddress(ip, false, false), Of(ip));
            Equal(true, Of("100.101.102.103")!.IsTailscale);
        });
        test("Phone writes refresh the desktop balance and keep drafts", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            rig.Server.Enabled = true;
            var vm = new MainWindowViewModel(rig.Ledger) { PhonePort = 0 };
            try
            {
                vm.InitializeAsync().GetAwaiter().GetResult();
                Equal(true, vm.IsPhoneRunning);
                var server = vm.GetPhoneServer();
                var client = new Client(server);
                Status(200, client.Post("/api/pair", new { code = server.CreatePairing(true).Code, name = "x" }, null));
                TestUi.Select(vm, customer);
                vm.NewPaymentAmount = "12";
                vm.EditCustomerNote = "Taslak";
                Status(200, client.Post($"/api/customers/{customer}/payments", Payment("100")));
                Wait(() => !vm.IsBusy && vm.TotalDebtOfSelectedCustomer == 0 && vm.Payments.Count == 1, "desktop refresh");
                Equal(customer, vm.SelectedCustomer?.Id);
                Equal("12", vm.NewPaymentAmount);
                Equal("Taslak", vm.EditCustomerNote);

                vm.IsBusy = true;
                Status(200, client.Post($"/api/customers/{customer}/debts", new { amount = "50", date = Today }));
                Thread.Sleep(300);
                Equal(0m, vm.TotalDebtOfSelectedCustomer);
                vm.IsBusy = false;
                Wait(() => !vm.IsBusy && vm.TotalDebtOfSelectedCustomer == 50, "refresh after busy work");
                Equal("Taslak", vm.EditCustomerNote);
            }
            finally { vm.ShutdownPhone(); }
        });
        test("Restore pauses the phone server and forgets remembered answers", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var backup = Path.Combine(rig.Folder, "copy.db");
            rig.Ledger.Backup(backup);
            var vm = new MainWindowViewModel(rig.Ledger) { PhonePort = 0 };
            try
            {
                vm.InitializeAsync().GetAwaiter().GetResult();
                TestUi.Select(vm, customer);
                vm.SetPhoneEnabledAsync(true).GetAwaiter().GetResult();
                var server = vm.GetPhoneServer();
                var client = new Client(server);
                Status(200, client.Post("/api/pair", new { code = server.CreatePairing(true).Code, name = "x" }, null));
                var path = $"/api/customers/{customer}/payments";
                Status(200, client.Post(path, Payment("10"), "same-restore-key"));
                Wait(() => !vm.IsBusy && vm.TotalDebtOfSelectedCustomer == 90, "desktop refresh");
                vm.RestoreAsync(backup).GetAwaiter().GetResult();
                Equal("", vm.ErrorMessage);
                Equal(100m, Balance(rig.Ledger, customer));
                Status(412, client.Post(path, Payment("10"), "same-restore-key"));
                client.SeeLedger();
                Status(200, client.Post(path, Payment("10"), "same-restore-key"));
                Equal(90m, Balance(rig.Ledger, customer));
                // A refresh that still reads the ledger would keep Windows from deleting the test folder.
                Wait(() => !vm.IsBusy && vm.TotalDebtOfSelectedCustomer == 90, "desktop refresh after restore");
                vm.SetPhoneEnabledAsync(false).GetAwaiter().GetResult();
                Equal(false, vm.IsPhoneRunning);
                Equal(false, server.Enabled);
            }
            finally { vm.ShutdownPhone(); }
        });
        test("Phone settlement collects only the remaining amount the phone saw", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 874.50m);
            var debt = rig.Ledger.GetAccount(customer).Debts.Single().Id;
            var client = rig.Connect();
            var path = $"/api/debts/{debt}/settle";
            rig.Ledger.RecordPayment(customer, 100, DateTime.Now);
            var revision = rig.Ledger.GetRevision();
            Status(400, client.Post(path, new { }));
            Status(400, client.Post(path, new { outstanding = "774,50" }));
            var stale = client.Post(path, new { outstanding = "874.50" });
            Status(400, stale);
            True(stale.Json.GetProperty("error").GetString()!.Contains("kalan tutarı değişti"), stale.Text);
            Equal(revision, rig.Ledger.GetRevision());
            Status(200, client.Post(path, new { outstanding = "774.5" }));
            Equal(0m, Balance(rig.Ledger, customer));
            Status(400, client.Post(path, new { outstanding = "774.5" }));
            Status(400, client.Post(path, new { outstanding = "0" }));
        });
        test("Settlement checks an expected amount and keeps its old behaviour without one", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 0);
            var paid = rig.Ledger.AddDebt(customer, 10, null, DateTime.Today);
            var voided = rig.Ledger.AddDebt(customer, 20, null, DateTime.Today);
            rig.Ledger.VoidDebt(voided, "Test");
            foreach (var (id, expected) in new[] { (paid, 9m), (voided, 20m), (voided, 0m) })
                try { rig.Ledger.SettleDebt(id, expected); throw new Exception("Stale settlement accepted"); } catch (ArgumentException) { }
            rig.Ledger.SettleDebt(paid, 10);
            rig.Ledger.SettleDebt(paid);
            rig.Ledger.SettleDebt(voided);
            Equal(1, rig.Ledger.GetAccount(customer).Payments.Count);
        });
        test("Phone writes need the current ledger id and a refusal is not remembered", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var client = rig.Connect();
            var id = client.Ledger;
            foreach (var read in new[] { "/api/session", "/api/overview", $"/api/customers/{customer}" })
                Equal(id, client.Get(read).Json.GetProperty("ledger").GetString());
            var path = $"/api/customers/{customer}/payments";
            foreach (var wrong in new[] { null, "0000" })
            {
                client.Ledger = wrong;
                var refused = client.Post(path, Payment("10"), "ledger-check-key");
                Status(412, refused);
                True(refused.Json.GetProperty("error").GetString()!.Contains("kaydedilmedi"), refused.Text);
                Status(412, client.Post("/api/customers", new { name = "x", phone = "05550000000" }));
            }
            Equal(100m, Balance(rig.Ledger, customer));
            Equal(1, rig.Ledger.GetCustomers().Count);
            client.Ledger = id;
            Status(200, client.Post(path, Payment("10"), "ledger-check-key"));
            rig.Server.PauseAsync().GetAwaiter().GetResult();
            rig.Server.Resume();
            Status(412, client.Post(path, Payment("10"), "ledger-check-key"));
            client.SeeLedger();
            True(client.Ledger != id, "Pause kept the ledger id");
            var key = client.Key;
            var before = client.Ledger;
            rig.Restart();
            var again = new Client(rig.Server) { Key = key, Ledger = before };
            Status(412, again.Post(path, Payment("10")));
            again.SeeLedger();
            True(again.Ledger != before, "A new server kept the ledger id");
            Equal(90m, Balance(rig.Ledger, customer));
        });
        test("Phone server serves only local, private and Tailscale sources", () =>
        {
            foreach (var ip in new[] { "127.0.0.1", "::1", "10.0.0.5", "172.31.0.1", "192.168.1.9", "169.254.10.1", "100.64.0.1", "::ffff:192.168.1.9" })
                True(PhoneNetwork.IsAllowedRemote(IPAddress.Parse(ip)), "Refused " + ip);
            foreach (var ip in new[] { "8.8.8.8", "172.32.0.1", "100.128.0.1", "::ffff:8.8.8.8", "2001:db8::1", "fe80::1" })
                True(!PhoneNetwork.IsAllowedRemote(IPAddress.Parse(ip)), "Served " + ip);
            True(!PhoneNetwork.IsAllowedRemote(null), "Served an unknown source");
            using var rig = new Rig();
            var client = new Client(rig.Server);
            Status(200, client.Get("/"));
            Status(403, client.Get("/", host: "[::1]"));
            using var v6 = new TcpClient(AddressFamily.InterNetworkV6);
            try { v6.Connect(IPAddress.IPv6Loopback, rig.Server.Port); throw new Exception("Server listens on IPv6"); }
            catch (SocketException) { }
        });
        test("Closing the phone server does not wait for a stalled upload", () =>
        {
            using var rig = new Rig();
            using var tcp = new TcpClient();
            tcp.Connect(IPAddress.Loopback, rig.Server.Port);
            using var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            tls.AuthenticateAsClient("localhost");
            tls.Write(Encoding.ASCII.GetBytes("POST /api/customers HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/json\r\nContent-Length: 100\r\n\r\n{"));
            tls.Flush();
            Thread.Sleep(300);
            var watch = Stopwatch.StartNew();
            rig.Server.StopAsync().GetAwaiter().GetResult();
            True(watch.Elapsed < TimeSpan.FromSeconds(4), $"Stop took {watch.Elapsed.TotalSeconds:F1} s");
        });
        test("Amounts above the limit are refused while stored ones stay readable", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 0);
            var client = rig.Connect();
            var debt = rig.Ledger.AddDebt(customer, 999_999_999.99m, null, DateTime.Today);
            var refused = client.Post($"/api/customers/{customer}/debts", new { amount = "1000000000", date = Today });
            Status(400, refused);
            True(refused.Json.GetProperty("error").GetString()!.Contains("999.999.999,99"), refused.Text);
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + rig.Database))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = $"UPDATE DebtRecords SET Amount='5000000000.0' WHERE Id={debt}";
                command.ExecuteNonQuery();
            }
            Equal(5_000_000_000m, Balance(rig.Ledger, customer));
            Status(200, client.Get("/api/overview"));
            rig.Ledger.RecordPayment(customer, 1, DateTime.Now);
            Equal(4_999_999_999m, Balance(rig.Ledger, customer));
        });
        test("A phone stays listed when disconnecting it cannot be saved", () =>
        {
            using var rig = new Rig();
            var client = rig.Connect();
            var id = rig.Server.Devices.Single().Id;
            var state = rig.Database + ".phones.json";
            // A folder in place of the file makes every save fail.
            File.Delete(state);
            Directory.CreateDirectory(state);
            try { rig.Server.Revoke(id); throw new Exception("Failed save was swallowed"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Equal(1, rig.Server.Devices.Count);
            Status(200, client.Get("/api/session"));
            Directory.Delete(state);
            rig.Server.Revoke(id);
            Status(401, client.Get("/api/session"));
        });
        test("Background refresh keeps the screen usable, runs once and never hides a newer write", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var vm = new MainWindowViewModel(rig.Ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            TestUi.Select(vm, customer);
            Task refresh, payment;
            using (new WriteBlock(rig.Database))
            {
                refresh = vm.RefreshInBackgroundAsync();
                True(!refresh.IsCompleted && !vm.IsBusy && vm.CanEdit, "Background refresh disabled the screen");
                True(ReferenceEquals(refresh, vm.RefreshInBackgroundAsync()), "A second refresh started");
                vm.NewPaymentAmount = "10";
                payment = vm.RecordPaymentCommand.ExecuteAsync(null);
                True(!payment.IsCompleted, "The write did not wait for the refresh");
            }
            Task.WhenAll(refresh, payment).GetAwaiter().GetResult();
            Wait(() => !vm.IsBusy, "payment");
            Equal("", vm.ErrorMessage);
            Equal(90m, vm.TotalDebtOfSelectedCustomer);
            // The timer's refresh keeps the open account when its debt is gone.
            rig.Ledger.RecordPayment(customer, 90, DateTime.Now);
            vm.RefreshInBackgroundAsync().GetAwaiter().GetResult();
            Equal(customer, vm.SelectedCustomer?.Id);
            Equal(0m, vm.TotalDebtOfSelectedCustomer);
        });
        test("Restore and backup wait for a running refresh and really happen", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var copy = Path.Combine(rig.Folder, "copy.db");
            rig.Ledger.Backup(copy);
            rig.Ledger.RecordPayment(customer, 40, DateTime.Now);
            var vm = new MainWindowViewModel(() => rig.Ledger, false, ledger => new BackupService(ledger.DatabasePath, new HttpClient(), new Secrets()));
            vm.InitializeAsync().GetAwaiter().GetResult();
            Task restore;
            using (new WriteBlock(rig.Database))
            {
                _ = vm.RefreshInBackgroundAsync();
                restore = vm.RestoreAsync(copy);
                True(!restore.IsCompleted, "Restore did not wait");
            }
            restore.GetAwaiter().GetResult();
            Equal("", vm.ErrorMessage);
            True(vm.InfoMessage.Contains("geri yüklendi"), "Restore did not run");
            Equal(100m, Balance(rig.Ledger, customer));
            Task backup;
            using (new WriteBlock(rig.Database))
            {
                _ = vm.RefreshInBackgroundAsync();
                backup = vm.BackupNowAsync(false);
                True(!backup.IsCompleted, "Backup did not wait");
            }
            backup.GetAwaiter().GetResult();
            Equal("", vm.ErrorMessage);
            Equal(1, Directory.GetFiles(Path.Combine(rig.Folder, "Yedekler"), "pocketfull-manual-*.db").Length);
        });
        test("A request made during other work leaves an error instead of looking successful", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var copy = Path.Combine(rig.Folder, "copy.db");
            rig.Ledger.Backup(copy);
            rig.Ledger.RecordPayment(customer, 40, DateTime.Now);
            var vm = new MainWindowViewModel(rig.Ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            TestUi.Select(vm, customer);
            vm.IsBusy = true;
            var export = Path.Combine(rig.Folder, "statement.csv");
            foreach (var action in new Func<Task>[] { () => vm.RestoreAsync(copy), () => vm.BackupNowAsync(false), () => vm.ExportAsync(export, false) })
            {
                vm.ErrorMessage = "";
                action().GetAwaiter().GetResult();
                True(vm.ErrorMessage.Contains("uygulanmadı"), "Skipped action looks successful");
            }
            Equal(60m, Balance(rig.Ledger, customer));
            True(!File.Exists(export), "Export ran while busy");
        });
        test("Pressing a desktop button twice records one collection", () =>
        {
            using var rig = new Rig();
            var customer = Customer(rig.Ledger, 100);
            var vm = new MainWindowViewModel(rig.Ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            TestUi.Select(vm, customer);
            vm.NewPaymentAmount = "10";
            Task first, second;
            using (new WriteBlock(rig.Database))
            {
                _ = vm.RefreshInBackgroundAsync();
                first = vm.RecordPaymentCommand.ExecuteAsync(null);
                second = vm.RecordPaymentCommand.ExecuteAsync(null);
            }
            Task.WhenAll(first, second).GetAwaiter().GetResult();
            Wait(() => !vm.IsBusy, "payment");
            Equal(1, rig.Ledger.GetAccount(customer).Payments.Count);
        });
        if (NodeAvailable()) test("Phone page keeps forms, locks and notices safe", () =>
        {
            using var rig = new Rig();
            var client = new Client(rig.Server);
            foreach (var file in new[] { "index.html", "app.js" })
                File.WriteAllText(Path.Combine(rig.Folder, file), client.Get(file == "index.html" ? "/" : "/" + file).Text);
            True(client.Get("/").Text.Contains("<meta name=\"mobile-web-app-capable\" content=\"yes\">"), "Android meta is missing");
            var start = new ProcessStartInfo("node") { RedirectStandardError = true, RedirectStandardOutput = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "PhonePageTest.js"));
            start.ArgumentList.Add(rig.Folder);
            using var node = Process.Start(start)!;
            var error = node.StandardError.ReadToEndAsync();
            var output = node.StandardOutput.ReadToEnd();
            True(node.WaitForExit(30000), "Page test timed out");
            True(node.ExitCode == 0, output + error.GetAwaiter().GetResult());
        });
        else Console.WriteLine("SKIP Phone page keeps forms, locks and notices safe: node bulunamadı");
    }

    /// <summary>Runs after DesktopTests, which owns the headless Avalonia setup.</summary>
    public static void RunWindow(Action<string, Action> test)
    {
        test("Phone window shows address, code, QR and paired phones", () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "pocketfull-phone-window-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                if (Application.Current is null)
                    AppBuilder.Configure(() => new PocketFull.UI.App(Path.Combine(folder, "pocketfull.theme"))).UseSkia().WithInterFont()
                        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
                var vm = new MainWindowViewModel(new Ledger(Path.Combine(folder, "window.db"))) { PhonePort = 0 };
                try
                {
                    Pump(vm.InitializeAsync());
                    Pump(vm.SetPhoneEnabledAsync(true));
                    var server = vm.GetPhoneServer();
                    var window = new PhoneWindow(vm) { Height = 1250 };
                    try
                    {
                        window.Show();
                        Dispatcher.UIThread.RunJobs();
                        var code = server.ActivePairing?.Code ?? throw new Exception("Opening the window created no code");
                        Status(200, new Client(server).Post("/api/pair", new { code, name = "Mutfak telefonu" }, null));
                        Dispatcher.UIThread.RunJobs();
                        var newCode = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Yeni kod üret");
                        newCode.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                        var next = server.ActivePairing!.Code;
                        True(texts.Contains(next[..4] + " " + next[4..]), "Code is not shown");
                        True(texts.Contains("Mutfak telefonu"), "Paired phone is not listed");
                        True(texts.Contains(server.CertificateFingerprint!), "Fingerprint is not shown");
                        // A computer without a network has no address to put in a QR code.
                        if (server.Addresses.Count > 0)
                        {
                            True(window.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null && i.IsEffectivelyVisible), "QR code is missing");
                            True(window.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text == $"https://{server.Addresses[0].Ip}:{server.Port}/"), "Address is missing");
                        }
                        True(window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("error")).All(t => !t.IsVisible),
                            "An empty error message takes up space");
                        using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Window did not render");
                        frame.Save(Path.Combine(Path.GetTempPath(), "pocketfull-phone-window.png"));
                    }
                    finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
                }
                finally { vm.ShutdownPhone(); }
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(folder, true);
            }
        });
        test("Phone writes do not interrupt typing on the desktop", TypingSurvivesPhoneWrites);
    }

    private static void TypingSurvivesPhoneWrites()
    {
        using var rig = new Rig();
        var customer = Customer(rig.Ledger, 100);
        rig.Server.Enabled = true;
        var vm = new MainWindowViewModel(rig.Ledger) { PhonePort = 0 };
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy && vm.IsPhoneRunning);
            var server = vm.GetPhoneServer();
            var client = new Client(server);
            Status(200, client.Post("/api/pair", new { code = server.CreatePairing(true).Code, name = "x" }, null));
            var opened = vm.OpenAccountAsync(customer);
            Pump(() => opened.IsCompleted && !vm.IsBusy && vm.IsAccountShown);
            vm.OpenPaymentFormCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var amount = window.FindControl<TextBox>("PaymentAmountBox")!;
            True(amount.Focus(), "Amount box cannot be focused");
            window.KeyTextInput("12");
            var becameBusy = false;
            vm.PropertyChanged += (_, e) => becameBusy |= e.PropertyName == nameof(vm.IsBusy) && vm.IsBusy;
            Status(200, client.Post($"/api/customers/{customer}/payments", Payment("10")));
            Pump(() => vm.Payments.Count == 1);
            True(!becameBusy, "A phone write made the screen busy");
            True(amount.IsFocused && amount.IsEffectivelyEnabled, "The amount box lost focus");
            window.KeyTextInput("50");
            Dispatcher.UIThread.RunJobs();
            Equal("1250", vm.NewPaymentAmount);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            vm.ShutdownPhone();
        }
    }

    private static bool NodeAvailable()
    {
        try
        {
            using var node = Process.Start(new ProcessStartInfo("node", "--version") { RedirectStandardOutput = true })!;
            node.WaitForExit();
            return node.ExitCode == 0;
        }
        catch (Win32Exception) { return false; }
    }

    /// <summary>Holds SQLite's write lock, so a load that needs it stays running until disposed.</summary>
    private sealed class WriteBlock : IDisposable
    {
        private readonly Microsoft.Data.Sqlite.SqliteConnection _connection;

        public WriteBlock(string database)
        {
            _connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + database);
            _connection.Open();
            Execute("BEGIN IMMEDIATE");
        }

        private void Execute(string sql)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        public void Dispose()
        {
            Execute("COMMIT");
            _connection.Dispose();
        }
    }

    private sealed class Secrets : ISecretStore
    {
        private readonly Dictionary<string, string> _values = [];
        public string? Read(string name) => _values.GetValueOrDefault(name);
        public void Write(string name, string value) => _values[name] = value;
        public void Delete(string name) => _values.Remove(name);
    }

    private static void Pump(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Dispatcher.UIThread.RunJobs();
            if (DateTime.UtcNow > deadline) throw new Exception("Desktop operation timed out");
            Thread.Sleep(5);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Pump(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            if (DateTime.UtcNow > deadline) throw new Exception("Desktop operation timed out");
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }
}
