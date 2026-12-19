using System.Globalization;
using Microsoft.AspNetCore.Localization;
using TapSale.Services;

namespace TapSale.Localization;

/// <summary>Account first (the session put the person into the request), then the cookie of the sign-in page; Accept-Language and the default follow in the pipeline.</summary>
public sealed class AccountLanguageProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        var code = (httpContext.Items[CurrentUser.ItemKey] as UserSnapshot)?.Language;
        if (!Languages.IsSupported(code))
        {
            code = httpContext.Request.Cookies[Languages.CookieName];
        }

        return Task.FromResult(Languages.IsSupported(code)
            ? new ProviderCultureResult(CultureInfo.InvariantCulture.Name, Languages.Normalize(code))
            : null);
    }
}
