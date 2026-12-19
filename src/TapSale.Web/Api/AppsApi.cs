using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Api;

/// <summary>
/// The API for apps (docs/APP-API.md): TapSale for Windows, macOS, iPhone and iPad. <c>/api/apps/v1</c> on an own server, <c>/api/v1/tapsale</c> in MatCloud
/// (<see cref="SaleOptions.AppApi"/>). How a device signs in is the host's: it guards the group, and every call runs as the person of the device – the cookie of a browser is
/// never accepted here. The endpoints only read the request and call the services; who may do what is decided there.
/// </summary>
public static class AppsApi
{
    /// <summary>The rate limit of the calls: per token.</summary>
    public const string CallPolicy = "tapsale-apps";

    /// <summary>The calls of one token a minute.</summary>
    public const int CallsPerMinute = 600;

    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    /// <summary>The group of the API: JSON of its own, no anti-forgery, nothing cached. A host maps the sign-in of its devices into it.</summary>
    public static RouteGroupBuilder TapSaleAppsGroup(this IEndpointRouteBuilder routes)
        => routes.MapGroup(routes.ServiceProvider.GetRequiredService<SaleOptions>().AppApi).DisableAntiforgery().AddEndpointFilter(PlainAsync);

    /// <summary>
    /// Maps the calls into <paramref name="api"/> (<see cref="TapSaleAppsGroup"/>); <paramref name="guard"/> is the host's: it lets only a signed-in device through (the
    /// standalone TapSale: its bearer scheme; MatCloud: <c>IDeviceRoutes.ForApp</c>).
    /// </summary>
    public static void MapTapSaleAppsApi(this RouteGroupBuilder api, Func<RouteGroupBuilder, RouteGroupBuilder> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var my = guard(api.MapGroup(string.Empty)).RequireRateLimiting(CallPolicy).AddEndpointFilter(LanguageAsync).AddEndpointFilter(TapSaleWeb.EnsurePersonAsync);

        my.MapGet("me", (CurrentPerson me, ISaleHost host) => ApiResults.Ok(new MeAnswer
        {
            Id = Mapping.IdOf(me.Required.PersonId),
            Name = me.Required.DisplayName,
            Email = me.Required.Email,
            Language = Languages.Current,
            TimeZone = me.Required.TimeZone,
            Server = host.ServerKind,
            Version = host.Version,
            Features = ["share", "images", "wait", "currency", "tax", "barcode", "receipt", "tse"],
        }));

        // ---- lists -------------------------------------------------------------------------------------------------------------------------------------------
        my.MapGet("lists", async (HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct) =>
        {
            if (KnownState(http) is { } known && known == await lists.StateAsync(me.Required.PersonId, ct))
            {
                http.Response.Headers.ETag = $"\"{known}\"";
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            var answer = await lists.ListsAsync(me.Required.PersonId, ct);
            http.Response.Headers.ETag = $"\"{answer.State}\"";
            return ApiResults.Ok(answer);
        });

        my.MapGet("wait", async (string? state, string? timeout, CurrentPerson me, ListService lists, CancellationToken ct) =>
        {
            var seconds = double.TryParse(timeout, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 0, MaxWait.TotalSeconds) : 25;
            return ApiResults.Ok(new WaitAnswer { State = await lists.WaitAsync(me.Required.PersonId, state, TimeSpan.FromSeconds(seconds), ct) });
        });

        my.MapPut("lists/{id:guid}", (Guid id, HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.WithAsync<ListInput>(http, async body => ApiResults.Of(await lists.SaveAsync(me.Required, id, body, ct), created: true)));
        my.MapDelete("lists/{id:guid}", async (Guid id, bool? sales, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.Of(await lists.DeleteAsync(me.Required, id, sales == true, ct)));

        my.MapPut("lists/{id:guid}/categories/{categoryId:guid}", (Guid id, Guid categoryId, HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.WithAsync<Category>(http, async body => ApiResults.Of(await lists.SaveCategoryAsync(me.Required, id, categoryId, body, ct))));
        my.MapDelete("lists/{id:guid}/categories/{categoryId:guid}", async (Guid id, Guid categoryId, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.Of(await lists.DeleteCategoryAsync(me.Required, id, categoryId, ct)));

        my.MapPut("lists/{id:guid}/products/{productId:guid}", (Guid id, Guid productId, HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.WithAsync<Product>(http, async body => ApiResults.Of(await lists.SaveProductAsync(me.Required, id, productId, body, ct))));
        my.MapDelete("lists/{id:guid}/products/{productId:guid}", async (Guid id, Guid productId, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.Of(await lists.DeleteProductAsync(me.Required, id, productId, ct)));
        my.MapPut("lists/{id:guid}/order", (Guid id, HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.WithAsync<OrderInput>(http, async body => ApiResults.Of(await lists.OrderAsync(me.Required, id, body, ct))));

        // ---- pictures ----------------------------------------------------------------------------------------------------------------------------------------
        my.MapPut("lists/{id:guid}/products/{productId:guid}/image", async (Guid id, Guid productId, HttpContext http, CurrentPerson me, ListService lists, CancellationToken ct) =>
        {
            var (bytes, tooLarge) = await ReadPictureAsync(http, ct);
            return tooLarge
                ? ApiResults.Error(StatusCodes.Status413PayloadTooLarge, "too_large", Text.T("Products.Image.TooLarge"), "image")
                : ApiResults.Of(await lists.SavePictureAsync(me.Required, id, productId, bytes, ct));
        });
        my.MapDelete("lists/{id:guid}/products/{productId:guid}/image", async (Guid id, Guid productId, CurrentPerson me, ListService lists, CancellationToken ct)
            => ApiResults.Of(await lists.DeletePictureAsync(me.Required, id, productId, ct)));
        my.MapGet("images/{imageId:guid}", (Guid imageId, HttpContext http, CurrentPerson me, ListService lists) => ApiResults.PictureAsync(http, lists, me.Required.PersonId, imageId));

        // ---- sales and shifts --------------------------------------------------------------------------------------------------------------------------------
        my.MapPost("sales", (HttpContext http, CurrentPerson me, SaleService sales, CancellationToken ct)
            => ApiResults.WithAsync<SalesInput>(http, body => TakeAsync(me.Required, body, sales, ct)));
        my.MapPost("tse/{id:guid}/start", (Guid id, HttpContext http, CurrentPerson me, Fiscal.FiscalService fiscal, CancellationToken ct)
            => ApiResults.WithAsync<FiscalStartInput>(http, async body => ApiResults.Of(await fiscal.StartAsync(me.Required, id, body, ct))));
        my.MapPost("tse/{id:guid}/abort", (Guid id, HttpContext http, CurrentPerson me, Fiscal.FiscalService fiscal, CancellationToken ct)
            => ApiResults.WithAsync<FiscalAbortInput>(http, async body => ApiResults.Of(await fiscal.AbortAsync(me.Required, id, body, ct))));
        my.MapPost("sales/{id:guid}/cancel", (Guid id, HttpContext http, CurrentPerson me, SaleService sales, CancellationToken ct)
            => ApiResults.WithAsync<CancelInput>(http, async body => ApiResults.Of(await sales.CancelAsync(me.Required, id, body, ct), created: true)));
        my.MapPut("shifts/{id:guid}", (Guid id, HttpContext http, CurrentPerson me, SaleService sales, CancellationToken ct)
            => ApiResults.WithAsync<ShiftInput>(http, async body => ApiResults.Of(await sales.OpenShiftAsync(me.Required, id, body, ct), created: true)));
        my.MapPost("shifts/{id:guid}/close", (Guid id, HttpContext http, CurrentPerson me, SaleService sales, CancellationToken ct)
            => ApiResults.WithAsync<ShiftCloseInput>(http, async body => ApiResults.Of(await sales.CloseShiftAsync(me.Required, id, body, ct))));
        my.MapGet("lists/{id:guid}/feed", async (Guid id, long? after, int? limit, CurrentPerson me, FeedService feed, CancellationToken ct)
            => ApiResults.Of(await feed.ReadAsync(me.Required, id, Math.Max(after ?? 0, 0), limit ?? FeedService.MaxLimit, ct)));

        // ---- members -----------------------------------------------------------------------------------------------------------------------------------------
        my.MapGet("lists/{id:guid}/members", async (Guid id, CurrentPerson me, ShareService share, CancellationToken ct) => ApiResults.Of(await share.MembersAsync(me.Required, id, ct)));
        my.MapPost("lists/{id:guid}/members", (Guid id, HttpContext http, CurrentPerson me, ShareService share, CancellationToken ct)
            => ApiResults.WithAsync<MemberInput>(http, async body => ApiResults.Of(await share.AddAsync(me.Required, id, body.Person, body.Role, ct), created: true)));
        my.MapPut("lists/{id:guid}/members/{personId}", (Guid id, string personId, HttpContext http, CurrentPerson me, ShareService share, CancellationToken ct)
            => ApiResults.WithAsync<MemberInput>(http, async body => Mapping.TryPerson(personId, out var person)
                ? ApiResults.Of(await share.SetRoleAsync(me.Required, id, person, body.Role, ct))
                : ApiResults.Of(Problem.NotFound())));
        my.MapDelete("lists/{id:guid}/members/{personId}", async (Guid id, string personId, CurrentPerson me, ShareService share, CancellationToken ct)
            => Mapping.TryPerson(personId, out var person) ? ApiResults.Of(await share.RemoveAsync(me.Required, id, person, ct)) : ApiResults.Of(Problem.NotFound()));

        // anything else under the address of the API is an error of it, not a page
        my.MapFallback("{**path}", () => ApiResults.Of(Problem.NotFound("Api.NoCall")));
    }

    /// <summary>A batch of sales: 200 with an answer per sale; more than a batch holds is no batch.</summary>
    internal static async Task<IResult> TakeAsync(SaleActor me, SalesInput body, SaleService sales, CancellationToken ct)
        => body.Sales is not { } batch || batch.Count > Limits.SalesPerBatch
            ? ApiResults.BadBody(Text.T("Api.TooManySales", Limits.SalesPerBatch))
            : ApiResults.Ok(await sales.TakeAsync(me, batch, body.SentAt, ct));

    /// <summary>The bytes of a picture; what is larger than one may be is not read to its end.</summary>
    internal static async Task<(ReadOnlyMemory<byte> Bytes, bool TooLarge)> ReadPictureAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Request.ContentLength > Limits.ImageBytes)
        {
            return (default, true);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > Limits.ImageBytes)
            {
                return (default, true);
            }

            buffer.Write(chunk, 0, read);
        }

        return (buffer.ToArray(), false);
    }

    public static void AddRateLimits(RateLimiterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddPolicy(CallPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
            http.Request.Headers.Authorization.ToString() is { Length: > 0 } token ? token : http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = CallsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        var before = options.OnRejected;
        options.OnRejected = async (context, ct) =>
        {
            var http = context.HttpContext;
            if (http.RequestServices.GetService<SaleOptions>() is { } where && http.Request.Path.StartsWithSegments(where.AppApi) && !http.Response.HasStarted)
            {
                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = "30";
                await ApiResults.Error(StatusCodes.Status429TooManyRequests, "rate_limited", Text.T("Api.RateLimited")).ExecuteAsync(http);
            }
            else if (before is not null)
            {
                await before(context, ct);
            }
        };
    }

    private static string? KnownState(HttpContext http)
    {
        var tag = http.Request.Headers.IfNoneMatch.ToString().Trim();
        tag = tag.StartsWith("W/", StringComparison.Ordinal) ? tag[2..] : tag;
        return tag.Length > 2 && tag[0] == '"' && tag[^1] == '"' ? tag[1..^1] : null;
    }

    /// <summary>The answers are this API's own: no page for an error status, nothing kept by a cache on the way, bodies of a sane size.</summary>
    private static ValueTask<object?> PlainAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.Features.Get<IStatusCodePagesFeature>() is { } pages)
        {
            pages.Enabled = false;
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = ApiResults.MaxBody;
        }

        http.Response.Headers.CacheControl = "no-store";
        return next(context);
    }

    /// <summary>The messages are in the language of the person, else in the one the device asks for.</summary>
    private static ValueTask<object?> LanguageAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.RequestServices.GetRequiredService<ISaleHost>().Actor is { Language: { Length: > 0 } language })
        {
            CultureInfo.CurrentUICulture = Languages.UiCulture(language);
        }

        return next(context);
    }
}
