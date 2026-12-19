using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TapSale.Domain.Selling;

namespace TapSale.Tests.Platform;

/// <summary>
/// fiskaly SIGN DE V2 as its description says (OpenAPI 2.2.3), in memory: the ways of a device, its PIN, its tills, transactions by revision, exports – and it says no where the
/// real one does. Its signatures are real ones of a key of its own, over a text of its own.
/// </summary>
public sealed partial class FakeTse : HttpMessageHandler
{
    public const string Key = "test_key", Secret = "test_secret", LiveKey = "live_key";

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Device> _devices = [];
    private readonly Dictionary<string, HashSet<Guid>> _admins = [];
    private int _tokens;

    /// <summary>Not reached at all.</summary>
    public bool IsDown { get; set; }

    /// <summary>Every answer takes so long.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>The next transaction is done, but its answer gets lost.</summary>
    public bool LosesNextAnswer { get; set; }

    public List<string> Calls { get; } = [];

    public sealed class Device
    {
        public string State { get; set; } = "CREATED";

        public string Env { get; set; } = "TEST";

        public string Puk { get; } = RandomNumberGenerator.GetString("0123456789", 10);

        public string? Pin { get; set; }

        public string Serial { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

        public ECDsa Signer { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public string PublicKey => Convert.ToBase64String(Signer.ExportSubjectPublicKeyInfo());

        public Dictionary<Guid, string> Tills { get; } = [];

        public Dictionary<Guid, Transaction> Transactions { get; } = [];

        public Dictionary<Guid, int> Exports { get; } = [];

        public long Counter { get; set; } = 7;
    }

    public sealed class Transaction
    {
        public required long Number { get; init; }

        public required Guid Till { get; init; }

        public required DateTimeOffset Start { get; init; }

        public int Revision { get; set; } = 1;

        public string State { get; set; } = "ACTIVE";

        public string ProcessData { get; set; } = string.Empty;

        public DateTimeOffset Last { get; set; }

        public long Counter { get; set; }

        public string Signature { get; set; } = string.Empty;
    }

    public Device DeviceOf(Guid id)
    {
        lock (_lock)
        {
            return _devices[id];
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath["/api/v2/".Length..];
        var revision = Revision().Match(request.RequestUri.Query) is { Success: true } m ? m.Groups[1].Value : null;
        var (status, content, type) = await AnswerAsync(request.Method.Method, path, revision, request.Headers.Authorization?.ToString(), request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken), cancellationToken);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue(type) } } };
    }

    [GeneratedRegex(@"tx_revision=(\d+)")]
    private static partial Regex Revision();

    [GeneratedRegex(@"^(?!\s)[A-Za-z0-9 '()+,\-.:=?]{1,70}(?<!\s)$")]
    private static partial Regex Serial();

    [GeneratedRegex(@"^-?\d+(\.\d{2,5})$")]
    private static partial Regex Amount();

    private sealed class Refusal(int status, string code) : Exception(code)
    {
        public int Status { get; } = status;
    }

    public async Task<(int Status, byte[] Content, string Type)> AnswerAsync(string method, string path, string? revision, string? authorization, string body, CancellationToken ct)
    {
        lock (_lock)
        {
            Calls.Add($"{method} {path}");
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, ct);
        }

        if (IsDown)
        {
            throw new HttpRequestException("No connection.");
        }

        try
        {
            lock (_lock)
            {
                if (path.EndsWith("/file", StringComparison.Ordinal))
                {
                    return (200, Encoding.ASCII.GetBytes("TAR of " + path.Split('/')[1]), "application/x-tar");
                }

                var answer = Answer(method, path.Split('/'), revision is null ? null : int.Parse(revision, CultureInfo.InvariantCulture), authorization, body.Length == 0 ? [] : (JsonObject)JsonNode.Parse(body)!);
                if (LosesNextAnswer && path.Contains("/tx/", StringComparison.Ordinal))
                {
                    LosesNextAnswer = false;
                    throw new HttpRequestException("The connection broke.");
                }

                return (200, Encoding.UTF8.GetBytes(answer.ToJsonString()), "application/json");
            }
        }
        catch (Refusal no)
        {
            return (no.Status, Encoding.UTF8.GetBytes(new JsonObject { ["status_code"] = no.Status, ["error"] = "Refused", ["code"] = no.Message, ["message"] = no.Message }.ToJsonString()), "application/json");
        }
    }

    private JsonObject Answer(string method, string[] path, int? revision, string? authorization, JsonObject body)
    {
        if (path is ["auth"])
        {
            var key = (string?)body["api_key"];
            if (key is not (Key or LiveKey) || (string?)body["api_secret"] != Secret)
            {
                throw new Refusal(401, "E_UNAUTHORIZED");
            }

            return new JsonObject
            {
                ["access_token"] = $"{key}.{++_tokens}", ["access_token_expires_in"] = 86400, ["access_token_claims"] = new JsonObject { ["env"] = key == LiveKey ? "LIVE" : "TEST", ["organization_id"] = Guid.NewGuid().ToString() },
            };
        }

        var token = authorization?.Split(' ') is ["Bearer", { } t] && t.StartsWith("test_key.", StringComparison.Ordinal) ? t : throw new Refusal(401, "E_UNAUTHORIZED");
        var id = path is ["tss", { } text, ..] && Guid.TryParse(text, out var found) && text[14] == '4' ? found : throw new Refusal(400, "E_BAD_REQUEST");
        if (path.Length == 2 && method == "PUT")
        {
            var made = _devices.TryGetValue(id, out var old) ? old : _devices[id] = new Device();
            if (made.State != "CREATED")
            {
                throw new Refusal(409, "E_TSS_CONFLICT");
            }

            return Describe(id, made, withPuk: true);
        }

        var device = _devices.GetValueOrDefault(id) ?? throw new Refusal(404, "E_TSS_NOT_FOUND");
        var isAdmin = _admins.TryGetValue(token, out var of) && of.Contains(id);
        switch (method, path.Skip(2).ToArray())
        {
            case ("GET", []):
                return Describe(id, device, withPuk: false);

            case ("PATCH", []):
                var wanted = (string?)body["state"];
                var isNext = (device.State, wanted) is ("CREATED", "UNINITIALIZED") or ("UNINITIALIZED", "INITIALIZED");
                if (!isNext && device.State != wanted)
                {
                    throw new Refusal(400, "E_ILLEGAL_TSS_STATE_CHANGE");
                }

                if (wanted == "INITIALIZED" && !isAdmin)
                {
                    throw new Refusal(401, "E_UNAUTHORIZED");
                }

                device.State = wanted!;
                return Describe(id, device, withPuk: false);

            case ("PATCH", ["admin"]):
                if (device.State == "CREATED" || (string?)body["admin_puk"] != device.Puk || ((string?)body["new_admin_pin"])?.Length is null or < 6)
                {
                    throw new Refusal(400, "E_CHANGE_ADMIN_PIN_FAILED");
                }

                device.Pin = (string)body["new_admin_pin"]!;
                return [];

            case ("POST", ["admin", "auth"]):
                if (device.Pin is null || (string?)body["admin_pin"] != device.Pin)
                {
                    throw new Refusal(401, "E_ADMIN_LOGIN_FAILED");
                }

                (_admins.TryGetValue(token, out var mine) ? mine : _admins[token] = []).Add(id);
                return [];

            case ("POST", ["admin", "logout"]):
                of?.Remove(id);
                return [];

            case ("PUT", ["client", var name]):
                var serial = (string?)body["serial_number"] ?? string.Empty;
                if (!isAdmin)
                {
                    throw new Refusal(401, "E_UNAUTHORIZED");
                }

                if (!Serial().IsMatch(serial) || device.State != "INITIALIZED")
                {
                    throw new Refusal(400, device.State == "INITIALIZED" ? "E_ILLEGAL_CLIENT_SERIAL" : "E_TSS_NOT_INITIALIZED");
                }

                if (device.Tills.ContainsKey(Guid.Parse(name)) || device.Tills.ContainsValue(serial))
                {
                    throw new Refusal(409, "E_CLIENT_CONFLICT");
                }

                device.Tills[Guid.Parse(name)] = serial;
                return new JsonObject { ["_id"] = name, ["_type"] = "CLIENT", ["state"] = "REGISTERED", ["serial_number"] = serial, ["tss_id"] = id.ToString() };

            case ("GET", ["client", var name]):
                return device.Tills.TryGetValue(Guid.Parse(name), out var known) ? new JsonObject { ["_id"] = name, ["state"] = "REGISTERED", ["serial_number"] = known } : throw new Refusal(404, "E_CLIENT_NOT_FOUND");

            case ("PUT", ["tx", var name]):
                return Change(device, Guid.Parse(name), name[14] == '4', revision, body);

            case ("GET", ["tx", var name]):
                return device.Transactions.TryGetValue(Guid.Parse(name), out var there) ? Describe(device, Guid.Parse(name), there) : throw new Refusal(404, "E_TX_NOT_FOUND");

            case ("PUT", ["export", var name]):
                device.Exports[Guid.Parse(name)] = 0;
                return new JsonObject { ["_id"] = name, ["_type"] = "EXPORT", ["state"] = "PENDING", ["time_request"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };

            case ("GET", ["export", var name]):
                var asked = device.Exports.TryGetValue(Guid.Parse(name), out var n) ? device.Exports[Guid.Parse(name)] = n + 1 : throw new Refusal(404, "E_EXPORT_NOT_FOUND");
                return new JsonObject { ["_id"] = name, ["_type"] = "EXPORT", ["state"] = asked > 1 ? "COMPLETED" : "WORKING" };

            default:
                throw new Refusal(404, "E_ID_NOT_FOUND");
        }
    }

    private static JsonObject Change(Device device, Guid id, bool isV4, int? revision, JsonObject body)
    {
        var state = (string?)body["state"];
        var till = Guid.Parse((string?)body["client_id"] ?? string.Empty);
        if (device.State != "INITIALIZED" || !isV4 || revision is null)
        {
            throw new Refusal(400, "E_BAD_REQUEST");
        }

        if (!device.Tills.ContainsKey(till))
        {
            throw new Refusal(400, "E_CLIENT_NOT_FOUND");
        }

        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var there = device.Transactions.GetValueOrDefault(id);
        if (there is null)
        {
            if (revision != 1 || state != "ACTIVE" || body["schema"] is not null)
            {
                throw new Refusal(400, "E_TX_UPSERT"); // a transaction begins without data
            }

            there = device.Transactions[id] = new Transaction { Number = device.Transactions.Count + 1, Till = till, Start = now };
        }
        else
        {
            if (revision != there.Revision + 1 || there.State != "ACTIVE" || there.Till != till)
            {
                throw new Refusal(400, "E_TX_UPSERT");
            }

            there.ProcessData = DataOf((JsonObject?)body["schema"] ?? throw new Refusal(400, "E_TX_NO_TYPE_DEFINED"));
            (there.Revision, there.State) = (revision.Value, state!);
        }

        (there.Last, there.Counter) = (now, ++device.Counter);
        there.Signature = Convert.ToBase64String(device.Signer.SignData(Encoding.UTF8.GetBytes($"{there.Number};{there.Counter};{there.ProcessData};{now.ToUnixTimeSeconds()}"), HashAlgorithmName.SHA256));
        return Describe(device, id, there);
    }

    /// <summary>The process data the device makes of the amounts (DSFinV-K, annex I).</summary>
    private static string DataOf(JsonObject schema)
    {
        var receipt = (JsonObject)schema["standard_v1"]!["receipt"]!;
        var rates = ((JsonArray)receipt["amounts_per_vat_rate"]!).ToDictionary(x => (string)x!["vat_rate"]!, x => (string)x!["amount"]!);
        var payments = ((JsonArray?)receipt["amounts_per_payment_type"] ?? []).Select(x => ((string)x!["payment_type"]!, (string)x!["amount"]!, (string?)x!["currency_code"])).ToList();
        if (rates.Values.Concat(payments.Select(p => p.Item2)).Any(a => !Amount().IsMatch(a)) || payments.Exists(p => p is not ("CASH", _, "EUR")))
        {
            throw new Refusal(400, "E_BAD_REQUEST");
        }

        string[] names = ["NORMAL", "REDUCED_1", "SPECIAL_RATE_1", "SPECIAL_RATE_2", "NULL"];
        var kind = (string)receipt["receipt_type"]! switch { "RECEIPT" => "Beleg", "CANCELLATION" => "AVBelegabbruch", _ => throw new Refusal(400, "E_BAD_REQUEST") };
        return $"{kind}^{string.Join('_', names.Select(x => rates.GetValueOrDefault(x, "0.00")))}^{string.Join('_', payments.Select(p => p.Item2 + ":Bar"))}";
    }

    private static JsonObject Describe(Device device, Guid id, Transaction t)
    {
        var isEnded = t.State != "ACTIVE";
        var answer = new JsonObject
        {
            ["_id"] = id.ToString(), ["_type"] = "TRANSACTION", ["_env"] = device.Env, ["state"] = t.State, ["number"] = t.Number, ["revision"] = t.Revision, ["latest_revision"] = t.Revision,
            ["client_id"] = t.Till.ToString(), ["client_serial_number"] = device.Tills[t.Till], ["tss_serial_number"] = device.Serial, ["time_start"] = t.Start.ToUnixTimeSeconds(),
            ["log"] = new JsonObject { ["operation"] = isEnded ? "FinishTransaction" : "StartTransaction", ["timestamp"] = t.Last.ToUnixTimeSeconds(), ["timestamp_format"] = "unixTime" },
            ["signature"] = new JsonObject { ["value"] = t.Signature, ["algorithm"] = "ecdsa-plain-SHA256", ["counter"] = t.Counter.ToString(CultureInfo.InvariantCulture), ["public_key"] = device.PublicKey },
        };
        if (isEnded)
        {
            answer["time_end"] = t.Last.ToUnixTimeSeconds();
            answer["qr_code_data"] = FiscalRules.Code(device.Tills[t.Till], t.ProcessData, t.Number, t.Counter, t.Start, t.Last, "ecdsa-plain-SHA256", "unixTime", t.Signature, device.PublicKey);
        }

        return answer;
    }

    private static JsonObject Describe(Guid id, Device d, bool withPuk)
    {
        var answer = new JsonObject
        {
            ["_id"] = id.ToString(), ["_type"] = "TSS", ["_env"] = d.Env, ["state"] = d.State, ["serial_number"] = d.Serial, ["public_key"] = d.PublicKey, ["certificate"] = Convert.ToBase64String(SHA512.HashData(d.Signer.ExportSubjectPublicKeyInfo())) + string.Concat(Enumerable.Repeat("QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVo0", 70)),
            ["signature_algorithm"] = "ecdsa-plain-SHA256", ["signature_timestamp_format"] = "unixTime", ["transaction_data_encoding"] = "UTF-8", ["signature_counter"] = d.Counter.ToString(CultureInfo.InvariantCulture),
            ["bsi_certification_id"] = "BSI-K-TR-0000-2026",
        };
        if (withPuk)
        {
            answer["admin_puk"] = d.Puk;
        }

        return answer;
    }
}
