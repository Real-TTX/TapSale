using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>Name, currency, look in the till, the texts of the receipts and archive of a sale list; its owner deletes it here. With sales in it the person types its name: those go too.</summary>
public sealed class ListSettingsModel(ListService lists, HistoryService history) : ListPageModel(lists)
{
    [BindProperty] public string Name { get; set; } = string.Empty;

    /// <summary>ISO 4217; null when the field is fixed (it is not sent then).</summary>
    [BindProperty] public string? Currency { get; set; }

    [BindProperty] public CategoryDisplayMode Display { get; set; }

    [BindProperty] public bool Active { get; set; }

    /// <summary>The head and foot of the receipts.</summary>
    [BindProperty] public string? Header { get; set; }

    [BindProperty] public string? Footer { get; set; }

    [BindProperty] public string? TypedName { get; set; }

    public int Sales { get; private set; }

    public IEnumerable<Choice> CurrencyChoices { get; private set; } = [];

    /// <summary>Something was sold or counted: the amounts of the list are in this currency for good.</summary>
    public bool CurrencyIsFixed { get; private set; }

    public IEnumerable<Choice> Displays { get; } = DisplayChoices();

    public static IEnumerable<Choice> DisplayChoices() => Enum.GetValues<CategoryDisplayMode>().Select(m => new Choice(m.ToString(), Text.T("Lists.Display." + m)));

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        Show();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        var saved = await Lists.SaveAsync(Me, id, new ListInput { Name = Name ?? string.Empty, Currency = Currency, CategoryDisplayMode = Display, IsActive = Active, ReceiptHeader = Header ?? string.Empty, ReceiptFooter = Footer ?? string.Empty }, Ct);
        if (!saved.Ok)
        {
            Currency ??= List.Currency;
            return Refused(saved.Problem!, ("name", nameof(Name)), ("currency", nameof(Currency)), ("receiptHeader", nameof(Header)), ("receiptFooter", nameof(Footer)), ("categoryDisplayMode", nameof(Display)));
        }

        Flash(Text.T("Common.SavedNamed", saved.Value!.Name));
        return RedirectToPage("/Till/ListSettings", new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        if (Sales > 0 && !string.Equals(Limits.CleanName(TypedName), List.Name, StringComparison.OrdinalIgnoreCase))
        {
            Show();
            AddError(nameof(TypedName), Text.T("Lists.Delete.WrongName"));
            return Page();
        }

        var gone = await Lists.DeleteAsync(Me, id, Sales > 0, Ct);
        if (!gone.Ok)
        {
            return Refused(gone.Problem!);
        }

        Flash(Text.T("Common.DeletedNamed", List.Name));
        return RedirectToPage("/Till/Lists");
    }

    private void Show() => (Name, Currency, Display, Active, Header, Footer) = (List.Name, List.Currency, List.CategoryDisplayMode, List.IsActive, List.ReceiptHeader, List.ReceiptFooter);

    private async Task<IActionResult?> ReadyAsync(Guid id)
    {
        if (await LoadAsync(id, toChange: true) is { } out_)
        {
            return out_;
        }

        var currencies = await Lists.CurrenciesOfAsync(List, Ct);
        (CurrencyChoices, CurrencyIsFixed) = (Ui.Currencies(currencies), currencies.Count == 1);
        Sales = Owns ? await history.CountAsync(id, Ct) : 0;
        return null;
    }
}
