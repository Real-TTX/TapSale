using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Api;

/// <summary>The body of <c>legacy-sales</c>: pending sales of the till of before.</summary>
public sealed record LegacySales
{
    public List<LegacySale> Sales { get; set; } = [];
}

/// <summary>
/// What the till in the browser fetches and sends (<see cref="SaleOptions.BrowserApi"/>: <c>/api/app</c>, in MatCloud <c>/live/tapsale</c>): the same records as the API for
/// apps, behind the cookie of the host and its anti-forgery token. And the service worker that starts the till without a network.
/// </summary>
public static class TillApi
{
    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    internal static RouteGroupBuilder MapTillApi(this IEndpointRouteBuilder routes)
    {
        var where = routes.ServiceProvider.GetRequiredService<SaleOptions>();
        var my = routes.MapGroup(where.BrowserApi).RequireAuthorization().DisableAntiforgery().AddEndpointFilter(PlainAsync).AddEndpointFilter(TapSaleWeb.EnsurePersonAsync);

        // everything the till needs, and the token its next call has to carry (a till that was started without a network has an old one)
        my.MapGet("till", async (HttpContext http, CurrentPerson me, ISaleHost host, ListService lists, SaleService sales, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var answer = await lists.ListsAsync(me.Required.PersonId, ct);
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Results.Json(new
            {
                person = Mapping.IdOf(me.Required.PersonId),
                till = await TillOfAsync(host, me.Required, ct),
                state = answer.State,
                header = tokens.HeaderName,
                token = tokens.RequestToken,
                lists = answer.Lists.Where(l => l.IsActive),
                currencies = CurrenciesOf(answer.Lists),
                shifts = await sales.OpenShiftsAsync(me.Required.PersonId, ct),
            }, TillJson);
        });

        my.MapGet("wait", async (string? state, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.Ok(new WaitAnswer { State = await lists.WaitAsync(me.Required.PersonId, state, TimeSpan.FromSeconds(25), ct) }));

        my.MapPost("sales", (HttpContext http, CurrentPerson me, SaleService sales, IAntiforgery antiforgery, CancellationToken ct)
            => GuardedAsync(http, antiforgery, () => ApiResults.WithAsync<SalesInput>(http, body => AppsApi.TakeAsync(me.Required, body, sales, ct))));

        my.MapPost("tse/{id:guid}/start", (Guid id, HttpContext http, CurrentPerson me, Fiscal.FiscalService fiscal, IAntiforgery antiforgery, CancellationToken ct)
            => GuardedAsync(http, antiforgery, () => ApiResults.WithAsync<FiscalStartInput>(http, async body => ApiResults.Of(await fiscal.StartAsync(me.Required, id, body, ct)))));
        my.MapPost("tse/{id:guid}/abort", (Guid id, HttpContext http, CurrentPerson me, Fiscal.FiscalService fiscal, IAntiforgery antiforgery, CancellationToken ct)
            => GuardedAsync(http, antiforgery, () => ApiResults.WithAsync<FiscalAbortInput>(http, async body => ApiResults.Of(await fiscal.AbortAsync(me.Required, id, body, ct)))));

        my.MapPost("legacy-sales", (HttpContext http, CurrentPerson me, SaleService sales, IAntiforgery antiforgery, CancellationToken ct) => GuardedAsync(http, antiforgery, async () =>
        {
            LegacySales? body;
            try
            {
                body = await http.Request.ReadFromJsonAsync<LegacySales>(Web, ct);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or BadHttpRequestException)
            {
                return ApiResults.BadBody();
            }

            return body?.Sales is not { } batch || batch.Count > Limits.SalesPerBatch
                ? ApiResults.BadBody(Text.T("Api.TooManySales", Limits.SalesPerBatch))
                : ApiResults.Ok(await sales.TakeLegacyAsync(me.Required, batch, ct));
        }));

        my.MapGet("images/{imageId:guid}", (Guid imageId, HttpContext http, CurrentPerson me, ListService lists) => ApiResults.PictureAsync(http, lists, me.Required.PersonId, imageId));

        // the service worker lies beside the pages, so that it may serve them
        routes.MapGet(where.BasePath + "/sw.js", (HttpContext http) => Worker(http, where)).AllowAnonymous();
        return my;
    }

    /// <summary>What a receipt says of the person and the till, also without a network (js/receipt.js).</summary>
    internal static async Task<object> TillOfAsync(ISaleHost host, SaleActor me, CancellationToken ct)
        => new { seller = (await host.ActorAsync(ct))?.DisplayName ?? me.DisplayName, device = me.Device, timeZone = me.TimeZone };

    /// <summary>What js/money.js has to know about the currencies of these lists, by their code.</summary>
    internal static Dictionary<string, object> CurrenciesOf(IEnumerable<SaleList> lists)
        => lists.Select(l => l.Currency).Distinct().Select(Currencies.Of).ToDictionary(c => c.Code, object (c) => new { code = c.Code, digits = c.Digits, sign = c.Sign, notes = c.Notes });

    /// <summary>The records of the domain inside an answer of the till's own.</summary>
    private static readonly System.Text.Json.JsonSerializerOptions TillJson = new(RecordFormat.Options)
    {
        TypeInfoResolver = System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.Combine(RecordJsonContext.Default, new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()),
    };

    /// <summary>The worker, named after what it carries: another version of the till is another worker, which starts with an empty cache.</summary>
    public static IResult Worker(HttpContext http, SaleOptions where)
    {
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.Headers["Service-Worker-Allowed"] = where.BasePath + "/";
        var script = WorkerScript.Value
            .Replace("__VERSION__", Build.Value, StringComparison.Ordinal)
            .Replace("__BASE__", where.BasePath, StringComparison.Ordinal)
            .Replace("__API__", where.BrowserApi, StringComparison.Ordinal);
        return Results.Text(script, "text/javascript", Encoding.UTF8);
    }

    private static readonly Lazy<string> WorkerScript = new(() => SaleAssets.Read("TapSale.Web.sw.js"));

    /// <summary>The build of TapSale.Web: its module version id changes with every compile.</summary>
    private static readonly Lazy<string> Build = new(() =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(typeof(TillApi).Module.ModuleVersionId + WorkerScript.Value)))[..12]);

    private static async Task<IResult> GuardedAsync(HttpContext http, IAntiforgery antiforgery, Func<Task<IResult>> call)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(http);
        }
        catch (AntiforgeryValidationException)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "bad_token", Text.T("Api.BadToken"));
        }

        return await call();
    }

    private static ValueTask<object?> PlainAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Features.Get<IStatusCodePagesFeature>() is { } pages)
        {
            pages.Enabled = false;
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return next(context);
    }
}
