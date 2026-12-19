using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages.Admin;

/// <summary>How the installation looks for everybody: one of MatUi's looks and an accent of the club's own. Light or dark is each person's choice.</summary>
public sealed class AppearanceModel(AppearanceService appearance) : ShellPageModel
{
    [BindProperty] public string Look { get; set; } = AppearanceService.DefaultLook;

    [BindProperty] public string AccentColor { get; set; } = string.Empty;

    public List<Choice> Looks { get; } = [.. AppearanceService.Looks.Select(l => new Choice(l, Text.T("Appearance.Look." + l)))];

    /// <summary>TapSale's own and colours of clubs that white can be read on.</summary>
    public string Swatches { get; } = string.Join(',', ((string[])["167D6D:Petrol", "2D6A4F:Forest", "1F6FB2:Sky", "1D3F8F:Navy", "6A3FA0:Lilac", "9B2C4D:Berry", "B3261E:Fire", "A4500F:Copper", "3F4A4A:Slate"])
        .Select(s => s.Split(':')).Select(s => $"#{s[0]}:{Text.T("Appearance.Colour." + s[1])}"));

    public async Task OnGetAsync()
    {
        var now = await appearance.GetAsync(Ct);
        Look = now.Look;
        AccentColor = now.Accent ?? string.Empty;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await appearance.SaveAsync(Look, AccentColor, Ct) is { } error)
        {
            AddError(error.Field, error.Message);
            return Page();
        }

        Flash(Text.T("Common.Saved"));
        return To("/Admin/Appearance");
    }
}
