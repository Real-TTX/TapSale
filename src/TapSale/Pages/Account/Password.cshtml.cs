using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Accounts;
using TapSale.Services.Apps;
using Microsoft.AspNetCore.Mvc;

namespace TapSale.Pages.Account;

/// <summary>A new password: the current one first. Every other session and every app of the person ends.</summary>
public sealed class PasswordModel(AppDbContext db, PasswordService passwords, SessionService sessions, AppDeviceService devices) : ShellPageModel
{
    [BindProperty] public string Current { get; set; } = string.Empty;

    [BindProperty] public string New { get; set; } = string.Empty;

    [BindProperty] public string Repeat { get; set; } = string.Empty;

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await Profiles.ChangePasswordAsync(db, passwords, UserId, Current, New, Repeat, HttpContext.RequestAborted) is { } error)
        {
            ModelState.AddModelError(error.Field, error.Message);
            return Page();
        }

        await sessions.RevokeAllAsync(UserId, SessionService.CurrentSessionId(HttpContext));
        await devices.RevokeAllAsync(UserId, HttpContext.RequestAborted);
        Flash(Text.T("Password.Changed"));
        return LocalRedirect("/Account/Password");
    }
}
