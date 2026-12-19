using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace TapSale.Fiscal;

/// <summary>The key of an organisation at fiskaly.</summary>
public sealed record TseAccess(string Key, string Secret);

/// <summary>A security device as the provider describes it.</summary>
public sealed record TseInfo(Guid Id, string State, bool IsTest, string Serial, string PublicKey, string Certificate, string Algorithm, string TimeFormat, string Encoding, string? CertificationId, string? Puk);

/// <summary>A transaction of a device: its beginning, and its end with the signature once it has one.</summary>
public sealed record TseTransaction(string State, int Revision, long Number, DateTimeOffset Start, DateTimeOffset? End, long? Counter, string? Signature, string? Code)
{
    public bool IsEnded => State is "FINISHED" or "CANCELLED";
}

/// <summary>An export of everything a device signed.</summary>
public sealed record TseExport(Guid Id, string State, string? Problem);

/// <summary>The device said no, or nothing. <paramref name="Status"/> null: it was not reached in time.</summary>
public sealed class TseException(string message, HttpStatusCode? status = null, string? code = null, Exception? inner = null) : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;

    /// <summary>The provider's word for it (<c>E_TSS_NOT_FOUND</c> …).</summary>
    public string? Code { get; } = code;
}

/// <summary>
/// fiskaly SIGN DE V2: a certified security device (TSE) in the cloud, spoken to over HTTPS (workspace.fiskaly.com, OpenAPI 2.2.3). Only the server speaks to it: the keys never
/// reach a till. A token lives a day and is kept in memory. Every failure is a <see cref="TseException"/>.
/// </summary>
public sealed class FiskalyClient(IHttpClientFactory http, IOptions<FiscalOptions> options, TimeProvider clock)
{
    public const string HttpName = "TapSale.Tse";

    private readonly ConcurrentDictionary<string, (string Token, bool IsTest, DateTimeOffset Until)> _tokens = new();

    /// <summary>Signs in with a key and says whether it is one of the test environment.</summary>
    public async Task<bool> IsTestAsync(TseAccess access, CancellationToken ct) => (await TokenAsync(access, fresh: true, Setup, ct)).IsTest;

    // ---- the device ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Makes a device. The same id again answers the one there is, with its PUK while nothing else was done to it.</summary>
    public async Task<TseInfo> CreateAsync(TseAccess access, Guid device, CancellationToken ct) => Info(await SendAsync(access, HttpMethod.Put, $"tss/{device}", new JsonObject { ["metadata"] = new JsonObject() }, Setup, ct));

    public async Task<TseInfo> ReadAsync(TseAccess access, Guid device, CancellationToken ct) => Info(await SendAsync(access, HttpMethod.Get, $"tss/{device}", null, Setup, ct));

    public Task DeployAsync(TseAccess access, Guid device, CancellationToken ct) => SendAsync(access, HttpMethod.Patch, $"tss/{device}", new JsonObject { ["state"] = "UNINITIALIZED" }, Setup, ct);

    public Task SetPinAsync(TseAccess access, Guid device, string puk, string pin, CancellationToken ct)
        => SendAsync(access, HttpMethod.Patch, $"tss/{device}/admin", new JsonObject { ["admin_puk"] = puk, ["new_admin_pin"] = pin }, Setup, ct);

    public async Task<TseInfo> InitializeAsync(TseAccess access, Guid device, string pin, CancellationToken ct)
        => Info(await AsAdminAsync(access, device, pin, () => SendAsync(access, HttpMethod.Patch, $"tss/{device}", new JsonObject { ["state"] = "INITIALIZED" }, Setup, ct), ct));

    /// <summary>Makes a till known to the device (a "client"); once more is fine.</summary>
    public async Task RegisterAsync(TseAccess access, Guid device, string pin, Guid till, string serial, CancellationToken ct)
    {
        try
        {
            await AsAdminAsync(access, device, pin, () => SendAsync(access, HttpMethod.Put, $"tss/{device}/client/{till}", new JsonObject { ["serial_number"] = serial }, Setup, ct), ct);
        }
        catch (TseException ex) when (ex.Status == HttpStatusCode.Conflict)
        {
            // it is there: the answer of the first time was lost
            await SendAsync(access, HttpMethod.Get, $"tss/{device}/client/{till}", null, Setup, ct);
        }
    }

    private async Task<JsonObject> AsAdminAsync(TseAccess access, Guid device, string pin, Func<Task<JsonObject>> work, CancellationToken ct)
    {
        await SendAsync(access, HttpMethod.Post, $"tss/{device}/admin/auth", new JsonObject { ["admin_pin"] = pin }, Setup, ct);
        try
        {
            return await work();
        }
        finally
        {
            try
            {
                await SendAsync(access, HttpMethod.Post, $"tss/{device}/admin/logout", [], Setup, CancellationToken.None);
            }
            catch (TseException)
            {
                // the rights end with the token
            }
        }
    }

    // ---- transactions --------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Begins a transaction: the device gives it its number and its first moment. Nothing of the sale is said yet (DSFinV-K).</summary>
    public async Task<TseTransaction> StartAsync(TseAccess access, Guid device, Guid till, Guid transaction, CancellationToken ct)
    {
        try
        {
            return Transaction(await SendAsync(access, HttpMethod.Put, $"tss/{device}/tx/{transaction}?tx_revision=1", new JsonObject { ["state"] = "ACTIVE", ["client_id"] = till }, Sign, ct));
        }
        catch (TseException ex) when (ex.Status is HttpStatusCode.Conflict or HttpStatusCode.BadRequest && ex.Code?.StartsWith("E_TX", StringComparison.Ordinal) == true)
        {
            // it was begun, and the answer got lost
            if (await FindAsync(access, device, transaction, ct) is { IsEnded: false } there)
            {
                return there;
            }

            throw;
        }
    }

    /// <summary>Ends it with what was sold; the answer carries the signature. <paramref name="isAbort"/>: the order was given up, nothing was paid.</summary>
    public async Task<TseTransaction> FinishAsync(TseAccess access, Guid device, Guid till, Guid transaction, int revision, IReadOnlyList<long> amounts, long cashCents, bool isAbort, CancellationToken ct)
    {
        var rates = new JsonArray();
        for (var i = 0; i < amounts.Count; i++)
        {
            if (amounts[i] != 0)
            {
                rates.Add(new JsonObject { ["vat_rate"] = Rates[i], ["amount"] = FiscalRules.Amount(amounts[i]) });
            }
        }

        if (rates.Count == 0)
        {
            rates.Add(new JsonObject { ["vat_rate"] = Rates[^1], ["amount"] = FiscalRules.Amount(0) });
        }

        var receipt = new JsonObject { ["receipt_type"] = isAbort ? "CANCELLATION" : "RECEIPT", ["amounts_per_vat_rate"] = rates };
        if (cashCents != 0)
        {
            receipt["amounts_per_payment_type"] = new JsonArray(new JsonObject { ["payment_type"] = "CASH", ["amount"] = FiscalRules.Amount(cashCents), ["currency_code"] = FiscalRules.Currency });
        }

        return Transaction(await SendAsync(access, HttpMethod.Put, $"tss/{device}/tx/{transaction}?tx_revision={revision}", new JsonObject
        {
            ["state"] = isAbort ? "CANCELLED" : "FINISHED",
            ["client_id"] = till,
            ["schema"] = new JsonObject { ["standard_v1"] = new JsonObject { ["receipt"] = receipt } },
        }, Sign, ct));
    }

    /// <summary>A transaction as the device has it; null when it never heard of it.</summary>
    public async Task<TseTransaction?> FindAsync(TseAccess access, Guid device, Guid transaction, CancellationToken ct)
    {
        try
        {
            return Transaction(await SendAsync(access, HttpMethod.Get, $"tss/{device}/tx/{transaction}", null, Setup, ct));
        }
        catch (TseException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private static readonly string[] Rates = ["NORMAL", "REDUCED_1", "SPECIAL_RATE_1", "SPECIAL_RATE_2", "NULL"];

    // ---- exports -------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Asks for everything the device signed, as the tax office takes it (a TAR of BSI TR-03153). The device signs nothing while it works on it (some 10 – 20 seconds).</summary>
    public async Task<TseExport> ExportAsync(TseAccess access, Guid device, Guid export, CancellationToken ct) => Export(await SendAsync(access, HttpMethod.Put, $"tss/{device}/export/{export}", null, Setup, ct));

    public async Task<TseExport> ExportStateAsync(TseAccess access, Guid device, Guid export, CancellationToken ct) => Export(await SendAsync(access, HttpMethod.Get, $"tss/{device}/export/{export}", null, Setup, ct));

    /// <summary>The bytes of an export that is ready. The caller disposes of the answer.</summary>
    public async Task<HttpResponseMessage> DownloadAsync(TseAccess access, Guid device, Guid export, CancellationToken ct)
    {
        var token = await TokenAsync(access, fresh: false, Setup, ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url($"tss/{device}/export/{export}/file"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var answer = await http.CreateClient(HttpName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!answer.IsSuccessStatusCode)
        {
            answer.Dispose();
            throw new TseException($"The export answered {(int)answer.StatusCode}.", answer.StatusCode);
        }

        return answer;
    }

    // ---- one call ------------------------------------------------------------------------------------------------------------------------------------------

    private TimeSpan Sign => TimeSpan.FromSeconds(Math.Clamp(options.Value.SignSeconds, 1, 30));

    private TimeSpan Setup => TimeSpan.FromSeconds(Math.Clamp(options.Value.SetupSeconds, 30, 300));

    private string Url(string path) => options.Value.Address.TrimEnd('/') + "/api/v2/" + path;

    private async Task<(string Token, bool IsTest, DateTimeOffset Until)> TokenAsync(TseAccess access, bool fresh, TimeSpan patience, CancellationToken ct)
    {
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(access.Key + "\n" + access.Secret)));
        if (!fresh && _tokens.TryGetValue(name, out var known) && known.Until > clock.GetUtcNow())
        {
            return known;
        }

        var answer = await CallAsync(HttpMethod.Post, "auth", null, new JsonObject { ["api_key"] = access.Key, ["api_secret"] = access.Secret }, patience, ct);
        var token = Text(answer, "access_token") ?? throw new TseException("The answer has no token.");
        var isTest = (answer["access_token_claims"] as JsonObject)?["env"]?.GetValue<string>() != "LIVE";
        var seconds = answer["access_token_expires_in"] is JsonValue v && v.TryGetValue<long>(out var s) ? s : 600;
        return _tokens[name] = (token, isTest, clock.GetUtcNow().AddSeconds(Math.Max(seconds - 300, 30)));
    }

    private async Task<JsonObject> SendAsync(TseAccess access, HttpMethod method, string path, JsonObject? body, TimeSpan patience, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var token = await TokenAsync(access, fresh: attempt > 1, patience, ct);
            try
            {
                return await CallAsync(method, path, token.Token, body, patience, ct);
            }
            catch (TseException ex) when (attempt == 1 && ex.Status == HttpStatusCode.Unauthorized && ex.Code?.Contains("AUTHENTICATION_FAILED", StringComparison.Ordinal) != true)
            {
                // the token ended before its time
            }
        }
    }

    private async Task<JsonObject> CallAsync(HttpMethod method, string path, string? token, JsonObject? body, TimeSpan patience, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(patience);
        using var request = new HttpRequestMessage(method, Url(path));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        try
        {
            using var answer = await http.CreateClient(HttpName).SendAsync(request, limit.Token);
            var text = await answer.Content.ReadAsStringAsync(limit.Token);
            JsonObject? json = null;
            try
            {
                json = text.Length == 0 ? [] : JsonNode.Parse(text) as JsonObject;
            }
            catch (JsonException)
            {
                // a page of something in between
            }

            if (!answer.IsSuccessStatusCode)
            {
                throw new TseException(json is null ? $"{(int)answer.StatusCode}" : $"{(int)answer.StatusCode} {Text(json, "message") ?? Text(json, "error")}".Trim(), answer.StatusCode, json is null ? null : Text(json, "code"));
            }

            return json ?? throw new TseException("The answer is not one of the device.");
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new TseException("No answer in time.", inner: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new TseException("Not reached.", inner: ex);
        }
    }

    private static string? Text(JsonObject json, string name) => json[name] is JsonValue value ? value.TryGetValue<string>(out var text) ? text : value.ToString() : null;

    private static string Need(JsonObject json, string name) => Text(json, name) ?? throw new TseException($"The answer has no {name}.");

    private static long? Number(JsonNode? node) => node is JsonValue v && long.TryParse(v.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static DateTimeOffset? Moment(JsonNode? node) => Number(node) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    private static TseInfo Info(JsonObject j) => new(Guid.Parse(Need(j, "_id")), Need(j, "state"), Text(j, "_env") != "LIVE", Need(j, "serial_number"), Need(j, "public_key"), Need(j, "certificate"),
        Need(j, "signature_algorithm"), Need(j, "signature_timestamp_format"), Need(j, "transaction_data_encoding"), Text(j, "bsi_certification_id"), Text(j, "admin_puk"));

    private static TseTransaction Transaction(JsonObject j)
    {
        var state = Need(j, "state");
        var isEnded = state is "FINISHED" or "CANCELLED";
        var signature = j["signature"] as JsonObject;
        return new TseTransaction(state, (int)(Number(j["latest_revision"]) ?? Number(j["revision"]) ?? 1), Number(j["number"]) ?? throw new TseException("The answer has no number."),
            Moment(j["time_start"]) ?? throw new TseException("The answer has no time_start."), isEnded ? Moment(j["time_end"]) ?? Moment((j["log"] as JsonObject)?["timestamp"]) : null,
            isEnded ? Number(signature?["counter"]) : null, isEnded ? signature is null ? null : Text(signature, "value") : null, isEnded ? Text(j, "qr_code_data") : null);
    }

    private static TseExport Export(JsonObject j) => new(Guid.Parse(Need(j, "_id")), Need(j, "state"), Text(j, "exception"));
}
