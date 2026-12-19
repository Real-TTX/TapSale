using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The cash shift of a person at a list: starting one with the opening cash, closing it with the counted cash. Selling works without one.</summary>
public sealed class ShiftModel(ListService lists, SaleService sales) : SalePageModel
{
    [BindProperty(SupportsGet = true)] public Guid? List { get; set; }

    /// <summary>Made with the form: the same form sent twice opens one shift.</summary>
    [BindProperty] public Guid Id { get; set; }

    /// <summary>Which till this browser is (js/shell.js), for a list with a security device.</summary>
    [BindProperty] public Guid? TillId { get; set; }

    [BindProperty] public string Opening { get; set; } = string.Empty;

    [BindProperty] public string Counted { get; set; } = string.Empty;

    [BindProperty] public string Name { get; set; } = string.Empty;

    public List<SaleList> Lists { get; private set; } = [];

    public SaleList Current { get; private set; } = new();

    public Currency Currency => Currencies.Of(Current.Currency);

    public (Shift Shift, long ExpectedCents, int Sales)? Open { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostOpenAsync()
    {
        await LoadAsync();
        if (Money.TryParse(Opening, Currency, Limits.MaxCashCents, out var cents))
        {
            var opened = await sales.OpenShiftAsync(Me, Id, new ShiftInput { ListId = Current.Id, OpeningCents = cents, TillId = TillId }, Ct);
            if (opened.Ok)
            {
                Flash(Text.T("Shifts.Started"));
                return RedirectToPage("/Till/Sale", new { list = Current.Id });
            }

            return Refused(opened.Problem!, ("openingCents", nameof(Opening)));
        }

        AddError(nameof(Opening), Text.T("Shifts.Amount.Invalid", Ui.Example(12050, Currency)));
        return Page();
    }

    public async Task<IActionResult> OnPostCloseAsync()
    {
        await LoadAsync();
        if (Money.TryParse(Counted, Currency, Limits.MaxCashCents, out var cents))
        {
            var closed = await sales.CloseShiftAsync(Me, Id, new ShiftCloseInput { CountedCents = cents, Name = Name, TillId = TillId }, Ct);
            if (closed.Ok)
            {
                var difference = Open is { } open && open.Shift.Id == Id ? cents - open.ExpectedCents : 0;
                Flash(difference == 0 ? Text.T("Shifts.Closed.Exact") : Text.T("Shifts.Closed.Difference", Ui.Money(difference, Currency)));
                return RedirectToPage("/Till/Reports", new { shift = Id });
            }

            return Refused(closed.Problem!, ("countedCents", nameof(Counted)), ("name", nameof(Name)));
        }

        AddError(nameof(Counted), Text.T("Shifts.Amount.Invalid", Ui.Example(12050, Currency)));
        return Page();
    }

    private async Task LoadAsync()
    {
        Lists = [.. (await lists.ListsAsync(Me.PersonId, Ct)).Lists.Where(l => l.IsActive || l.Id == List)];
        Current = Lists.FirstOrDefault(l => l.Id == List) ?? Lists.FirstOrDefault() ?? new SaleList();
        Open = Current.Id == Guid.Empty ? null : await sales.OpenShiftAsync(Me.PersonId, Current.Id, Ct);
    }
}
