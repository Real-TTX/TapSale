using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>A new sale list. Its id is made with the form, so the button pressed twice makes one list.</summary>
public sealed class ListNewModel(ListService lists) : SalePageModel
{
    [BindProperty] public Guid Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    /// <summary>ISO 4217: that of the last list of the person, else that of the region of their browser.</summary>
    [BindProperty] public string? Currency { get; set; }

    [BindProperty] public CategoryDisplayMode Display { get; set; }

    public IEnumerable<Choice> CurrencyChoices { get; } = Ui.Currencies(Currencies.All);

    public IEnumerable<Choice> Displays { get; } = ListSettingsModel.DisplayChoices();

    public async Task OnGetAsync()
    {
        Id = Guid.NewGuid();
        Currency = await lists.LastCurrencyAsync(Me.PersonId, Ct) ?? OfBrowser() ?? Currencies.Default;
    }

    /// <summary>The currency of the region the browser names first (<c>de-CH</c>: the franc); null without one.</summary>
    private string? OfBrowser()
    {
        var first = Request.Headers.AcceptLanguage.ToString().Split(',', ';')[0].Trim().Split('-');
        return first.Length > 1 ? Currencies.OfRegion(first[^1])?.Code : null;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var made = await lists.SaveAsync(Me, Id, new ListInput { Name = Name ?? string.Empty, Currency = Currency, CategoryDisplayMode = Display }, Ct);
        if (!made.Ok)
        {
            return Refused(made.Problem!, ("name", nameof(Name)), ("currency", nameof(Currency)), ("categoryDisplayMode", nameof(Display)));
        }

        Flash(Text.T("Common.SavedNamed", made.Value!.Name));
        return RedirectToPage("/Till/List", new { id = Id });
    }
}
