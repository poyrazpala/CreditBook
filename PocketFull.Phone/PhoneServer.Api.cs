using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketFull.Core;
using Microsoft.AspNetCore.Http;

namespace PocketFull.Phone;

public sealed partial class PhoneServer
{
    private const string CookieName = "__Host-pocketfull";
    private const string EarlierCookieName = "__Host-creditbook"; // Phones paired before the product was renamed.
    private const int ReplayLimit = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, (string Resource, string Type)> Files = new(StringComparer.Ordinal)
    {
        ["/"] = ("index.html", "text/html; charset=utf-8"),
        ["/app.css"] = ("app.css", "text/css; charset=utf-8"),
        ["/app.js"] = ("app.js", "text/javascript; charset=utf-8"),
        ["/manifest.webmanifest"] = ("manifest.webmanifest", "application/manifest+json"),
        ["/icon.png"] = ("icon.png", "image/png")
    };

    private record Reply(int Status, object Body);
    private record Replay(string Fingerprint, Task<Reply> Reply);
    private sealed class ReplayCache
    {
        public readonly Dictionary<string, Replay> Entries = new(StringComparer.Ordinal);
        public readonly Queue<string> Order = new();
    }
    // Per device and in memory only; clients never resend on their own after a restart.
    private readonly Dictionary<string, ReplayCache> _replays = new(StringComparer.Ordinal);

    private static Reply Error(int status, string message) => new(status, new { error = message });

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        var path = request.Path.Value ?? "/";
        var isApi = path.StartsWith("/api/", StringComparison.Ordinal);
        headers.CacheControl = isApi ? "no-store" : "no-cache";

        Reply reply;
        try
        {
            if (!PhoneNetwork.IsAllowedRemote(context.Connection.RemoteIpAddress)) reply = Error(403, "Bu ağdan erişime izin verilmiyor.");
            else if (!IsAllowedHost(request.Host.Host)) reply = Error(403, "Bu adresten erişime izin verilmiyor.");
            else if (!isApi)
            {
                if (HttpMethods.IsGet(request.Method) && Files.TryGetValue(path, out var file))
                {
                    context.Response.ContentType = file.Type;
                    await using var stream = typeof(PhoneServer).Assembly.GetManifestResourceStream(file.Resource)!;
                    await stream.CopyToAsync(context.Response.Body);
                    return;
                }
                reply = Error(404, "Sayfa bulunamadı.");
            }
            else reply = await ApiAsync(context, path);
        }
        catch (BadHttpRequestException ex) { reply = Error(ex.StatusCode, "Geçersiz veya çok büyük istek."); }
        catch (Exception ex) { reply = Failure(ex); }

        context.Response.StatusCode = reply.Status;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.Body.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(reply.Body, Json));
    }

    private static Reply Failure(Exception ex)
    {
        if (ex is ArgumentException) return Error(400, ex.Message);
        if (ex is JsonException) return Error(400, "Geçersiz istek.");
        System.Diagnostics.Trace.TraceError("Phone request failed: {0}", ex);
        return Error(500, "İşlem tamamlanamadı. Bilgisayardaki PocketFull'u kontrol edin.");
    }

    // Names that DNS rebinding cannot point somewhere else.
    private static bool IsAllowedHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)) return true;
        // The server listens on IPv4 only.
        return host.Split('.').Length == 4 && IPAddress.TryParse(host, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork;
    }

    private async Task<Reply> ApiAsync(HttpContext context, string path)
    {
        var request = context.Request;
        var isPost = HttpMethods.IsPost(request.Method);
        if (!isPost && !HttpMethods.IsGet(request.Method)) return Error(405, "Bu işlem desteklenmiyor.");

        var body = Array.Empty<byte>();
        if (isPost)
        {
            var type = (request.ContentType ?? "").Split(';')[0].Trim();
            if (!type.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return Error(415, "İstek JSON olmalı.");
            var origin = request.Headers.Origin.ToString();
            if (origin.Length > 0 && !origin.Equals("https://" + request.Host.Value, StringComparison.OrdinalIgnoreCase))
                return Error(403, "Bu kaynaktan işlem yapılamaz.");
            if (request.ContentLength > MaxBodyBytes) return Error(413, "İstek çok büyük.");
            // Read before entering the gate, so a slow upload cannot hold up a pause.
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while ((read = await request.Body.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBodyBytes) return Error(413, "İstek çok büyük.");
            }
            body = buffer.ToArray();
        }

        if (!TryEnter()) return Error(503, "Bilgisayarda defter geri yükleniyor. Birazdan tekrar deneyin.");
        try
        {
            if (isPost && path == "/api/pair") return Pair(context, body);
            var device = _devices.Authenticate(request.Cookies[CookieName] ?? request.Cookies[EarlierCookieName]);
            if (device is null) return Error(401, "Bu telefon eşleşmemiş. Bilgisayardaki Telefon penceresinden yeni kod alın.");
            return isPost ? await PostAsync(request, device, path, body) : await Task.Run(() => Get(device, path));
        }
        finally { Exit(); }
    }

    private Reply Pair(HttpContext context, byte[] body)
    {
        using var json = Parse(body);
        var name = Text(json.RootElement, "name").Trim();
        if (name.Length == 0) name = "Telefon";
        if (name.Length > 60) name = name[..60];
        if (TryPair(Text(json.RootElement, "code").Trim(), name) is not { } paired)
            return Error(400, "Kod hatalı veya süresi dolmuş. Bilgisayardan yeni kod alın.");
        context.Response.Cookies.Append(CookieName, paired.Key, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = DeviceStore.Lifetime
        });
        return new Reply(200, Session(paired.Device));
    }

    private DateTime Today => _clock.GetLocalNow().Date;
    private object Session(PhoneDevice device) => new { name = device.Name, canWrite = device.CanWrite, today = Day(Today), ledger = _ledgerId };

    private Reply Get(PhoneDevice device, string path)
    {
        if (path == "/api/session") return new Reply(200, Session(device));
        if (path == "/api/overview") return new Reply(200, Overview());
        var parts = path.Split('/');
        if (parts is ["", "api", "customers", var id] && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var customer))
            return new Reply(200, Account(customer));
        return Error(404, "Kayıt bulunamadı.");
    }

    private object Overview()
    {
        var customers = _ledger.GetCustomers();
        var overdue = _ledger.GetOverdue().ToLookup(o => o.CustomerId, o => o.Outstanding);
        return new
        {
            ledger = _ledgerId,
            totalReceivable = customers.Sum(c => c.Balance),
            totalOverdue = overdue.Sum(group => group.Sum()),
            customers = customers.Select(c => new { id = c.Id, name = c.Name, phone = c.Phone, balance = c.Balance, overdue = overdue[c.Id].Sum() })
        };
    }

    private object Account(int id)
    {
        var account = _ledger.GetAccount(id);
        var today = Today;
        return new
        {
            ledger = _ledgerId,
            customer = new { id = account.Customer.Id, name = account.Customer.Name, phone = account.Customer.Phone,
                balance = account.Customer.Balance, note = account.Customer.Note },
            familyBalance = account.FamilyBalance,
            debts = account.Debts.Reverse().Select(d => new
            {
                id = d.Id, amount = d.Amount, outstanding = d.Outstanding, description = d.Description,
                date = Day(d.Date), dueDate = Day(d.DueDate), isVoided = d.IsVoided, canVoid = d.CanVoid,
                voidReason = d.VoidReason, isOverdue = !d.IsVoided && d.Outstanding > 0 && d.DueDate.Date < today
            }),
            payments = account.Payments.Select(p => new
            {
                id = p.Id, amount = p.Amount, date = Day(p.Date), isReversed = p.ReversedAt.HasValue, reversalReason = p.ReversalReason,
                allocations = p.Allocations.Select(a => new { debtId = a.DebtId, description = a.Description, amount = a.Amount })
            }),
            relatives = account.Relatives.Select(r => new { id = r.Id, name = r.Name, phone = r.Phone, balance = r.Balance }),
            dueDateChanges = account.DueDateChanges.Select(c => new
            {
                debtId = c.DebtId, oldDueDate = Day(c.OldDueDate), newDueDate = Day(c.NewDueDate), reason = c.Reason
            })
        };
    }

    private async Task<Reply> PostAsync(HttpRequest request, PhoneDevice device, string path, byte[] body)
    {
        if (!device.CanWrite) return Error(403, "Bu telefon yalnız görüntüleyebilir.");
        // Checked before the replay cache, so a refused request is never remembered.
        if (request.Headers["X-Ledger"].ToString() != _ledgerId)
            return Error(412, "Kayıt kaydedilmedi: defter bu form açıldıktan sonra bilgisayarda yenilendi. Hesabı kontrol edip yeniden girin.");
        var key = request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 8 or > 128) return Error(400, "Geçersiz istek: işlem anahtarı eksik.");
        var fingerprint = Convert.ToHexString(SHA256.HashData([.. Encoding.UTF8.GetBytes(path + "\n"), .. body]));

        var completion = new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously);
        Replay? earlier;
        lock (_replays)
        {
            if (!_replays.TryGetValue(device.Id, out var cache)) _replays[device.Id] = cache = new ReplayCache();
            if (!cache.Entries.TryGetValue(key, out earlier))
            {
                cache.Entries[key] = new Replay(fingerprint, completion.Task);
                cache.Order.Enqueue(key);
                if (cache.Order.Count > ReplayLimit) cache.Entries.Remove(cache.Order.Dequeue());
            }
        }
        if (earlier is not null)
            return earlier.Fingerprint == fingerprint ? await earlier.Reply
                : Error(409, "Aynı işlem anahtarı farklı bir kayıt için kullanılmış. Hesabı yenileyip kontrol edin.");

        var reply = await Task.Run(() =>
        {
            try { return Write(path, body); }
            catch (Exception ex) { return Failure(ex); }
        });
        completion.SetResult(reply);
        return reply;
    }

    private Reply Write(string path, byte[] body)
    {
        using var json = Parse(body);
        var input = json.RootElement;
        var parts = path.Split('/');
        var id = 0;
        if (parts.Length == 5 && !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out id))
            return Error(404, "Kayıt bulunamadı.");

        int? created = null;
        switch (parts)
        {
            case ["", "api", "customers"]:
                created = _ledger.AddCustomer(Text(input, "name"), Text(input, "phone"));
                break;
            case ["", "api", "customers", _, "debts"]:
                var due = Text(input, "dueDate");
                created = _ledger.AddDebt(id, LedgerRules.ParseAmount(Text(input, "amount")), Text(input, "description"),
                    ParseDay(Text(input, "date")), due.Length == 0 ? null : ParseDay(due));
                break;
            case ["", "api", "customers", _, "payments"]:
                created = _ledger.RecordPayment(id, LedgerRules.ParseAmount(Text(input, "amount")),
                    LedgerRules.PaymentDate(ParseDay(Text(input, "date")), _clock.GetLocalNow().DateTime));
                break;
            case ["", "api", "debts", _, "settle"]:
                if (!decimal.TryParse(Text(input, "outstanding"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var expected))
                    throw new ArgumentException("Geçersiz istek: borcun kalan tutarı eksik.");
                _ledger.SettleDebt(id, expected);
                break;
            case ["", "api", "debts", _, "void"]:
                _ledger.VoidDebt(id, Text(input, "reason"));
                break;
            case ["", "api", "debts", _, "due-date"]:
                _ledger.ChangeDueDate(id, ParseDay(Text(input, "dueDate")), Text(input, "reason"));
                break;
            case ["", "api", "payments", _, "reverse"]:
                _ledger.ReversePayment(id, Text(input, "reason"));
                break;
            default:
                return Error(404, "Kayıt bulunamadı.");
        }
        Raise(LedgerChanged);
        return new Reply(200, new { id = created });
    }

    private static JsonDocument Parse(byte[] body)
    {
        var json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind == JsonValueKind.Object) return json;
        json.Dispose();
        throw new ArgumentException("Geçersiz istek.");
    }

    private static string Text(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return "";
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new ArgumentException("Geçersiz istek.");
    }

    private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTime ParseDay(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new ArgumentException("Geçerli bir tarih girin.");
}
