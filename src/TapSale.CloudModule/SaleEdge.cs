using System.Globalization;
using MatCloud.Modules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TapSale.Localization;

namespace TapSale.CloudModule;

/// <summary>
/// The edge of TapSale in MatCloud, around its pages and what they fetch: only while the app <c>tapsale</c> is on (else 404, as MatCloud's own pages), only for the browser
/// of an account (a device has the API for apps, behind MatCloud's guard), in the language of the host.
/// </summary>
public sealed class SaleEdge(ICloudAccounts accounts, ICloudAppSwitch apps, IModuleShell shell) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (!await OpenAsync(context.HttpContext.RequestAborted))
        {
            context.Result = new NotFoundResult();
            return;
        }

        CultureInfo.CurrentUICulture = Languages.UiCulture(shell.Language);
        await next();
    }

    /// <summary>The same for the endpoints.</summary>
    public static async ValueTask<object?> EndpointAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var edge = context.HttpContext.RequestServices.GetRequiredService<SaleEdge>();
        if (!await edge.OpenAsync(context.HttpContext.RequestAborted))
        {
            return Results.NotFound();
        }

        CultureInfo.CurrentUICulture = Languages.UiCulture(edge.Language);
        return await next(context);
    }

    private string Language => shell.Language;

    private async Task<bool> OpenAsync(CancellationToken ct) => accounts.Current is not { DeviceId: not null } && await apps.IsEnabledAsync(SaleModule.Id, ct);
}
