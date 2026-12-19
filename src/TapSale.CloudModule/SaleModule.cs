using MatCloud.Modules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.RateLimiting;
using TapSale.Api;
using TapSale.Data;
using TapSale.Domain.Selling;
using TapSale.Hosting;
using TapSale.Services;

namespace TapSale.CloudModule;

/// <summary>
/// TapSale in MatCloud (MatDesign docs/PRODUCT-MODULES.md): the module <c>tapsale</c> is TapSale.Web, hosted a second time. This adapter only translates: MatCloud's accounts
/// become TapSale's people (<see cref="CloudSaleHost"/>), the pages live under <c>/TapSale</c>, what they fetch under <c>/live/tapsale</c>, the API for apps
/// (docs/APP-API.md) under <c>/api/v1/tapsale</c> behind MatCloud's device tokens of the app <c>tapsale</c>, the pictures in the module's folder of the data volume. Usage,
/// erasure and housekeeping are TapSale's.
/// </summary>
public sealed class SaleModule : ICloudModule
{
    public const string Id = "tapsale";

    public const string HomePath = "/TapSale";

    public string AppId => Id;

    public string Home => HomePath;

    public string Icon => "currency";

    public string MenuTitle => "Kasse";

    public string MenuPartial => "_TapSaleCloudMenu";

    public IReadOnlyList<string> Stylesheets => [SaleAssets.Content + "/css/tapsale.css"];

    public IReadOnlyList<Type> DbContexts => [typeof(TapSaleDb)];

    /// <summary>A picture and the form around it.</summary>
    public long? MaxRequestBodyBytes => Limits.ImageBytes + (512 * 1024);

    public void AddServices(IServiceCollection services)
    {
        services.AddScoped<ISaleHost, CloudSaleHost>();
        services.AddScoped<SaleEdge>();
        services.AddTapSaleWeb(o =>
        {
            o.BasePath = HomePath;
            o.BrowserApi = "/live/" + Id;
            o.AppApi = "/api/v1/" + Id;
        });

        // after the host's own limits: theirs answer for everything that is not TapSale's API
        services.PostConfigure<RateLimiterOptions>(o => o.AddTapSaleRateLimits());
    }

    public void ConfigurePages(PageConventionCollection conventions)
    {
        conventions.PrefixPages(HomePath);
        conventions.AddFolderApplicationModelConvention("/", model =>
        {
            if (TapSaleWeb.PageNames.Contains(model.ViewEnginePath))
            {
                model.Filters.Add(new ServiceFilterAttribute(typeof(SaleEdge)));
            }
        });
    }

    public void MapEndpoints(IEndpointRouteBuilder routes)
    {
        routes.MapTapSaleWeb().AddEndpointFilter(SaleEdge.EndpointAsync);

        var devices = routes.ServiceProvider.GetRequiredService<IDeviceRoutes>();
        routes.TapSaleAppsGroup().MapTapSaleAppsApi(group => devices.ForApp(group, Id));

        routes.MapGet(HomePath, () => Results.Redirect(HomePath + "/Sale")).RequireAuthorization().ExcludeFromDescription();
    }

    public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<PeopleService>().CleanUpAsync(ct);

    public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct) => services.GetRequiredService<PeopleService>().EraseAsync(userId, ct);

    public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => UsageAsync(services, (long?)userId, ct);

    public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => UsageAsync(services, null, ct);

    private static async Task<AppUsage> UsageAsync(IServiceProvider services, long? userId, CancellationToken ct)
    {
        var used = await services.GetRequiredService<PeopleService>().UsageAsync(userId, ct);
        return new AppUsage(used.Items, used.Bytes, used.LastChange);
    }
}
