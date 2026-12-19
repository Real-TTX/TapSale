using Microsoft.AspNetCore.Mvc;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>What every page of the shell behind the sign-in needs: the signed-in account and the messages after a redirect (the layout shows them as toasts).</summary>
public abstract class ShellPageModel : UiPageModel
{
    protected CurrentUser Account => HttpContext.RequestServices.GetRequiredService<CurrentUser>();

    protected long UserId => Account.RequiredId;

    public string Zone => Account.TimeZone;

    protected IActionResult To(string address) => LocalRedirect(address);
}
