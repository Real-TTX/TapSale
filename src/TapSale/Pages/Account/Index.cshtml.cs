using Microsoft.AspNetCore.Mvc;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Accounts;

namespace TapSale.Pages.Account;

/// <summary>The profile: name, language, time zone, the look; an account of before names its address here. The theme button of the menu saves here too (handler Theme).</summary>
public sealed class IndexModel(AppDbContext db) : ShellPageModel
{
    [BindProperty] public string DisplayName { get; set; } = string.Empty;

    [BindProperty] public string Email { get; set; } = string.Empty;

    [BindProperty] public string Language { get; set; } = string.Empty;

    [BindProperty] public string TimeZone { get; set; } = string.Empty;

    [BindProperty] public string Scheme { get; set; } = "standard";

    /// <summary>The user name of before, while the account has no address.</summary>
    public string? UserName { get; private set; }

    public List<Choice> Zones { get; } = [.. Dates.ZoneIds.Select(z => new Choice(z, z.Replace('_', ' ')))];

    public List<Choice> LanguageChoices { get; } = [new(string.Empty, Text.T("Common.Language.Auto")), .. Languages.Supported.Select(l => new Choice(l.Code, l.Name))];

    public List<Choice> Schemes { get; } =
    [
        new("standard", Text.T("Settings.Scheme.Standard")), new("paper", Text.T("Settings.Scheme.Paper")),
        new("contrast", Text.T("Settings.Scheme.Contrast")), new("oled", Text.T("Settings.Scheme.Oled")),
    ];

    public async Task<IActionResult> OnGetAsync()
    {
        if (await Profiles.GetAsync(db, UserId, Ct) is not { } user)
        {
            return NotFound();
        }

        (DisplayName, Email, UserName, Language, TimeZone, Scheme) = (user.DisplayName, user.Email, user.UserName, user.Language, user.TimeZone, user.Scheme);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var (user, errors) = await Profiles.UpdateAsync(db, UserId, new ProfileInput(DisplayName, Language, TimeZone, Scheme, Email), Ct);
        if (user is null)
        {
            var now = await Profiles.GetAsync(db, UserId, Ct);
            UserName = now?.UserName;
            Email = now?.UserName is null ? now?.Email ?? string.Empty : Email;
            errors.ForEach(e => AddError(e.Field, e.Message));
            return Page();
        }

        if (user.Language.Length > 0)
        {
            Languages.SetCookie(Response, user.Language, Request.IsHttps);
        }
        else
        {
            Response.Cookies.Delete(Languages.CookieName);
        }

        SessionService.Invalidate();

        // the message is written in the language just chosen
        Flash(user.Language.Length > 0 ? Languages.In(user.Language, () => Text.T("Common.Saved")) : Text.T("Common.Saved"));
        return To("/Account");
    }

    /// <summary>The theme button of the menu (system, light, dark), saved per person.</summary>
    public async Task<IActionResult> OnPostThemeAsync(string theme)
    {
        if (await Profiles.SetThemeAsync(db, UserId, theme, Ct))
        {
            SessionService.Invalidate();
        }

        return new NoContentResult();
    }
}
