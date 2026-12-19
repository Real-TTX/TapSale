using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Apps;
using Microsoft.AspNetCore.Mvc;

namespace TapSale.Pages.Account.Apps;

/// <summary>
/// The page of the sign-in of a device (the <c>verificationUrl</c> of <c>device/start</c>): behind the sign-in of TapSale (the password or MatIdentity, which come back
/// here with the code), it shows the app, the name of the device and the code the app shows, and the person allows or denies the device for their own account – any
/// person, not only administrators. Without a code (or with an old one) the person types the code.
/// </summary>
public sealed class LinkModel(AppDeviceService devices, CurrentUser account) : ShellPageModel
{
    [BindProperty(SupportsGet = true)]
    public string Code { get; set; } = string.Empty;

    public DeviceRequest? Device { get; private set; }

    public string AccountName => account.Snapshot is { } s ? $"{s.DisplayName} ({s.Email})" : string.Empty;

    public async Task OnGetAsync()
    {
        Device = await devices.FindAsync(Code, HttpContext.RequestAborted);
        if (Device is null && !string.IsNullOrWhiteSpace(Code))
        {
            ModelState.AddModelError(nameof(Code), Text.T("Apps.Link.Unknown"));
        }
    }

    public Task<IActionResult> OnPostAllowAsync() => DecideAsync(true);

    public Task<IActionResult> OnPostDenyAsync() => DecideAsync(false);

    private async Task<IActionResult> DecideAsync(bool allow)
    {
        var request = await devices.DecideAsync(UserId, Code, allow, HttpContext.RequestAborted);
        if (request is null)
        {
            ModelState.AddModelError(nameof(Code), Text.T("Apps.Link.Unknown"));
            return Page();
        }

        Flash(Text.T(allow ? "Apps.Link.Allowed" : "Apps.Link.Denied", request.DeviceName));
        return LocalRedirect("/Account/Apps");
    }
}
