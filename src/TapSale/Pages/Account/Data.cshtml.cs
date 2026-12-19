using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Accounts;
using TapSale.Services.Auth;

namespace TapSale.Pages.Account;

/// <summary>The data of the person (GDPR): download everything as JSON (Art. 15/20), and delete the account for good (Art. 17) after the password.</summary>
public sealed class DataModel(Profiles profiles, AccountDataService data) : ShellPageModel
{
    [BindProperty] public string Password { get; set; } = string.Empty;

    public string SignInName { get; private set; } = string.Empty;

    /// <summary>A person who only signs in through MatIdentity has none: they type their address instead.</summary>
    public bool HasPassword { get; private set; } = true;

    public Task OnGetAsync() => LoadAsync();

    /// <summary>The export: a file to keep or to take to another app.</summary>
    public async Task<IActionResult> OnGetExportAsync() => File(await data.ExportAsync(UserId, Ct), "application/json", $"tapsale-{Dates.Iso(Dates.Today(Zone))}.json");

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAsync();
        var sure = HasPassword ? await profiles.CheckPasswordAsync(UserId, Password, Ct) == true : AccountService.Normalize(Password) == SignInName;
        if (!sure)
        {
            AddError(nameof(Password), Text.T(HasPassword ? "Data.Delete.WrongPassword" : "Data.Delete.WrongName"));
            return Page();
        }

        if (!await data.EraseAsync(UserId, Ct))
        {
            AddError(null, Text.T("Data.Delete.LastAdmin"));
            return Page();
        }

        await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(HttpContext, SessionService.Scheme);
        Flash(Text.T("Data.Delete.Done"));
        return To("/Account/Login?signedOut=1");
    }

    private async Task LoadAsync()
    {
        if (await profiles.GetAsync(UserId, Ct) is { } me)
        {
            (SignInName, HasPassword) = (me.SignInName, me.HasPassword);
        }
    }
}
