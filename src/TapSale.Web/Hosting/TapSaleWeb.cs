using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Razor.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using TapSale.Api;
using TapSale.Data;
using TapSale.Fiscal;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Hosting;

/// <summary>
/// What a host does to carry TapSale (MatDesign docs/PRODUCT-MODULES.md section 1): register its services next to its own <see cref="ISaleHost"/>, add its rate limits, run
/// its migrations, map its endpoints. The pages come with the assembly (Razor class library); the host maps its Razor Pages and draws its layout with the partial
/// <c>_TapSaleHead</c>, the menu <c>_TapSaleMenu</c> and <c>_TapSaleShell</c>.
/// </summary>
public static class TapSaleWeb
{
    /// <summary>TapSale's services. The host registers its <see cref="ISaleHost"/> (scoped) itself.</summary>
    public static IServiceCollection AddTapSaleWeb(this IServiceCollection services, Action<SaleOptions>? configure = null)
    {
        var options = new SaleOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        services.AddDbContext<TapSaleDb>((sp, o) => TapSaleDb.Use(o, sp.GetRequiredService<ISaleHost>().ConnectionString));
        services.TryAddSingleton<IStringLocalizer<SharedResource>, CatalogLocalizer<SharedResource>>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<LiveSignals>();
        services.AddScoped<CurrentPerson>();
        services.AddScoped<ICurrentActor>(sp => sp.GetRequiredService<CurrentPerson>());
        services.AddScoped<PictureStore>();
        services.AddScoped<PeopleService>();
        services.AddScoped<ListService>();
        services.AddScoped<SaleService>();
        services.AddScoped<ShareService>();
        services.AddScoped<FeedService>();
        services.AddScoped<HistoryService>();

        // the certified security device (TSE) of a list, and what the tax office takes
        services.AddOptions<FiscalOptions>().BindConfiguration(FiscalOptions.Section);
        services.AddHttpClient(FiskalyClient.HttpName, c => c.Timeout = Timeout.InfiniteTimeSpan).RemoveAllLoggers(); // every call has a limit of its own, and what went wrong is said by the service
        services.AddDataProtection();
        services.AddSingleton<FiskalyClient>();
        services.AddSingleton<FiscalSecrets>();
        services.AddSingleton<TseGate>();
        services.AddScoped<FiscalService>();
        services.AddScoped<ClosingService>();
        services.AddScoped<FiscalSetup>();
        services.AddScoped<DsfinvkExport>();
        services.AddHostedService<FiscalWorker>();
        return services;
    }

    /// <summary>The rate limit of the API for apps: per token. A refused call answers JSON.</summary>
    public static void AddTapSaleRateLimits(this RateLimiterOptions options) => AppsApi.AddRateLimits(options);

    /// <summary>Runs TapSale's migrations (schema tapsale, history tapsale.__EFMigrationsHistory) on the host's database.</summary>
    public static async Task MigrateTapSaleAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TapSaleDb>().Database.MigrateAsync(ct);
    }

    /// <summary>The Razor Pages of TapSale.Web, as page names (<c>/Till/Sale</c>): what a host serves of TapSale, and checks against its own pages.</summary>
    public static IReadOnlyList<string> PageNames { get; } = [.. new RazorCompiledItemLoader().LoadItems(typeof(TapSaleWeb).Assembly)
        .Where(i => i.Kind == "mvc.1.0.razor-page" && i.Identifier.StartsWith("/Pages/", StringComparison.Ordinal))
        .Select(i => i.Identifier["/Pages".Length..^".cshtml".Length])
        .Order(StringComparer.Ordinal)];

    /// <summary>
    /// Serves TapSale's pages under a base path (<paramref name="prefix"/>, e.g. <c>TapSale</c>: <c>/TapSale/Sale</c>) and leaves the host's own pages alone; links made with
    /// <c>asp-page</c> and <c>Url.Page</c> follow. A host at <c>/</c> (the standalone TapSale) adds none.
    /// </summary>
    public static void PrefixPages(this PageConventionCollection conventions, string prefix)
    {
        var mine = PageNames.ToHashSet(StringComparer.Ordinal);
        var trimmed = prefix.Trim('/');
        conventions.AddFolderRouteModelConvention("/", model =>
        {
            if (!mine.Contains(model.ViewEnginePath))
            {
                return;
            }

            foreach (var selector in model.Selectors)
            {
                if (selector.AttributeRouteModel is { } route)
                {
                    var path = (route.Template ?? string.Empty).TrimStart('~').TrimStart('/');
                    route.Template = path.Length == 0 ? trimmed : trimmed + "/" + path;
                }
            }
        });
    }

    /// <summary>The endpoints of TapSale's pages: what the till fetches and sends, the pictures, the service worker. Behind the sign-in of the host (the worker is anonymous).</summary>
    public static RouteGroupBuilder MapTapSaleWeb(this IEndpointRouteBuilder routes) => routes.MapTillApi();

    /// <summary>The person of the host's actor exists in TapSale before anything of it runs.</summary>
    public static async ValueTask<object?> EnsurePersonAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await EnsurePersonAsync(context.HttpContext);
        return await next(context);
    }

    internal static async Task EnsurePersonAsync(HttpContext http)
    {
        var services = http.RequestServices;
        if (await services.GetRequiredService<CurrentPerson>().ResolveAsync(http.RequestAborted) is { } actor)
        {
            await services.GetRequiredService<PeopleService>().EnsureAsync(new SalePerson(actor.PersonId, actor.DisplayName, actor.Email), http.RequestAborted);
        }
    }
}

/// <summary>What a host puts into its pages for TapSale besides the partials: the icons of TapSale's own sprite, next to MatUi's.</summary>
public static class SaleAssets
{
    private static readonly Lazy<string> Icons = new(() => Read("TapSale.Web.app-icons.svg"));

    /// <summary>TapSale's own icons (an inline SVG sprite of symbols <c>mat-i-…</c>).</summary>
    public static string AppIcons => Icons.Value;

    /// <summary>The address of a script or a stylesheet of TapSale.Web (static web assets of the library).</summary>
    public const string Content = "/_content/TapSale.Web";

    internal static string Read(string resource)
    {
        using var stream = typeof(SaleAssets).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
