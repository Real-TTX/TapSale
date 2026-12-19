using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Accounts;
using Microsoft.AspNetCore.Mvc;

namespace TapSale.Pages.Account;

/// <summary>A new password: the current one first. Every other session and every app of the person ends.</summary>
public sealed class PasswordModel(Profiles profiles) : ShellPageModel
{
    [BindProperty] public string Current { get; set; } = string.Empty;

    [BindProperty] public string New { get; set; } = string.Empty;

    [BindProperty] public string Repeat { get; set; } = string.Empty;

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await profiles.ChangePasswordAsync(UserId, Current, New, Repeat, SessionService.CurrentSessionId(HttpContext), Ct) is { } error)
        {
            ModelState.AddModelError(error.Field, error.Message);
            return Page();
        }

        Flash(Text.T("Password.Changed"));
        return LocalRedirect("/Account/Password");
    }
}
