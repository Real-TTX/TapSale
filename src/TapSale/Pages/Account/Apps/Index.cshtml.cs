using TapSale.Localization;
using TapSale.Services.Apps;
using Microsoft.AspNetCore.Mvc;

namespace TapSale.Pages.Account.Apps;

/// <summary>
/// "Verbundene Apps" (settings): the devices that signed in to the API for apps (TapSale on a computer, a phone or a tablet) with the app, the device, when it was connected and
/// last used; "Trennen" ends its token at once (the app signs the connection out and keeps what it has not sent yet).
/// </summary>
public sealed class IndexModel(AppDeviceService devices) : ShellPageModel
{
    public List<ConnectedApp> Devices { get; private set; } = [];

    public async Task OnGetAsync() => Devices = await devices.ListAsync(UserId, HttpContext.RequestAborted);

    public async Task<IActionResult> OnPostDisconnectAsync(long id)
    {
        if (await devices.RevokeAsync(UserId, id, HttpContext.RequestAborted) is { } name)
        {
            Flash(Text.T("Apps.Disconnected", name));
        }

        return LocalRedirect("/Account/Apps");
    }
}
