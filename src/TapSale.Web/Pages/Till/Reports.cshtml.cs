using TapSale.Domain.Reports;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The numbers of the sales the person may see: revenue, deposit, what was sold, by day, person and shift – computed as every app does (TapSale.Domain Report).</summary>
public sealed class ReportsModel(HistoryService history) : SalePageModel
{
    public Report Report { get; private set; } = null!;

    public Period Period { get; private set; } = null!;

    /// <summary>The currency of every amount of the report.</summary>
    public Currency Currency { get; private set; } = Currencies.Of(null);

    /// <summary>The currencies of the lists the report could be about; more than one: the person chooses, they are never added.</summary>
    public List<Currency> Others { get; private set; } = [];

    public List<NamedId> Lists { get; private set; } = [];

    public HistoryFilter Filter { get; private set; } = null!;

    /// <summary>The list of a shift.</summary>
    public Dictionary<Guid, string> ListOfShift { get; private set; } = [];

    public long Products => Of(ProductKind.Product);

    public long DepositIn => Of(ProductKind.DepositCharge);

    public long DepositOut => Of(ProductKind.DepositReturn);

    /// <summary>The report has only one list or the person chose one: its name is not said in every row.</summary>
    public bool ManyLists => Filter.ListId is null && Lists.Count > 1;

    public Dictionary<string, string?> Query => Period.Query(Filter.From, Filter.To);

    public async Task OnGetAsync()
    {
        var today = Dates.Today(Zone);
        var shift = Guid.TryParse(Request.Query["shift"], out var s) ? s : (Guid?)null;

        // without a choice the report is about today; one shift is looked at whole, whenever it was
        var chosen = Request.Query.ContainsKey("from") || Request.Query.ContainsKey("to") || Request.Query.ContainsKey("all");
        Filter = new HistoryFilter
        {
            From = Dates.ParseIso(Request.Query["from"]) ?? (chosen || shift is not null ? null : today),
            To = Dates.ParseIso(Request.Query["to"]) ?? (chosen || shift is not null ? null : today),
            ListId = Guid.TryParse(Request.Query["list"], out var list) ? list : null,
            SellerId = Mapping.TryPerson(Request.Query["seller"], out var seller) ? seller : null,
            ShiftId = shift,
        };
        Others = await history.CurrenciesAsync(Me, Filter, Ct);
        Currency = Others.FirstOrDefault(c => c.Code == Request.Query["currency"]) ?? Others[0];
        Filter = Filter with { Currency = Currency.Code };
        (Report, ListOfShift) = await history.ReportAsync(Me, Filter, Ct);
        (Lists, _) = await history.ChoicesAsync(Me, Ct);
        Period = new Period("/Till/Reports", Filter.From, Filter.To, today, new Dictionary<string, string?>
        {
            ["list"] = Filter.ListId?.ToString(), ["seller"] = Filter.SellerId is { } p ? Mapping.IdOf(p) : null, ["all"] = "1",
            ["currency"] = Others.Count > 1 ? Currency.Code : null,
        });
    }

    private long Of(ProductKind kind) => Report.ByProduct.Where(p => p.Kind == kind).Sum(p => p.RevenueCents);

    /// <summary>How much of the highest value a value is, for a bar (0 … 100).</summary>
    public static int Share(long value, IEnumerable<long> all)
    {
        var top = all.Select(Math.Abs).DefaultIfEmpty(0).Max();
        return top == 0 ? 0 : (int)Math.Round(100d * Math.Abs(value) / top);
    }
}
