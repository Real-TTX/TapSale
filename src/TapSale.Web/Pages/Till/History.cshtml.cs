using Microsoft.AspNetCore.Mvc;
using TapSale.Domain.Reports;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>What was sold: every sale and cancellation the person may see, by the days of their time zone, with the CSV of the same selection.</summary>
public sealed class HistoryModel(HistoryService history) : SalePageModel
{
    private const int PageSize = 25;

    public List<HistoryRow> Rows { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public Period Period { get; private set; } = null!;

    public EmptyStateModel Empty { get; private set; } = null!;

    /// <summary>The same selection for the CSV.</summary>
    public Dictionary<string, string?> ExportQuery { get; private set; } = [];

    public Dictionary<string, string?> ReportQuery { get; private set; } = [];

    private HistoryFilter Read() => new()
    {
        From = Dates.ParseIso(Request.Query["from"]),
        To = Dates.ParseIso(Request.Query["to"]),
        ListId = Guid.TryParse(Request.Query["list"], out var list) ? list : null,
        SellerId = Mapping.TryPerson(Request.Query["seller"], out var seller) ? seller : null,
        ShiftId = Guid.TryParse(Request.Query["shift"], out var shift) ? shift : null,
        Kind = Request.Query["kind"].ToString() switch { "sale" => SaleKind.Sale, "cancellation" => SaleKind.Cancellation, _ => null },
        Search = ListQuery.Text(Request, "q"),
    };

    public async Task OnGetAsync()
    {
        var filter = Read();
        var page = ListQuery.Page(Request);
        var ascending = Request.Query["dir"] == "asc";
        (Rows, var matching) = await history.SearchAsync(Me, filter, page, PageSize, ascending, Ct);
        var (lists, sellers) = await history.ChoicesAsync(Me, Ct);
        var days = new Dictionary<string, string?> { ["from"] = filter.From is { } f ? Dates.Iso(f) : null, ["to"] = filter.To is { } t ? Dates.Iso(t) : null };
        var choices = new Dictionary<string, string?>
        {
            ["list"] = filter.ListId?.ToString(), ["seller"] = filter.SellerId is { } s ? Mapping.IdOf(s) : null, ["shift"] = filter.ShiftId?.ToString(),
            ["kind"] = filter.Kind is { } k ? (k == SaleKind.Sale ? "sale" : "cancellation") : null, ["q"] = filter.Search,
        };
        var narrowed = choices.Values.Concat(days.Values).Any(v => v is not null);

        Toolbar = new ToolbarModel
        {
            Id = "history",
            Action = Url.Page("/Till/History")!,
            Label = Text.T("History.Title"),
            Search = filter.Search,
            SearchPlaceholder = Text.T("History.Search"),
            Filters =
            [
                .. lists.Count > 1 ? [new FilterField("list", Text.T("History.List"), [.. lists.Select(l => new FilterOption(l.Id, l.Name))], choices["list"])] : (FilterField[])[],
                .. sellers.Count > 1 ? [new FilterField("seller", Text.T("History.Seller"), [.. sellers.Select(p => new FilterOption(p.Id, p.Name))], choices["seller"])] : (FilterField[])[],
                new FilterField("kind", Text.T("History.Entry"), [new("sale", Text.T("History.Sales")), new("cancellation", Text.T("History.Cancellations"))], choices["kind"]),
            ],
            SortOptions = [new("time", Text.T("History.Time"))],
            Sort = "time",
            DefaultSort = "time",
            Descending = !ascending,
            Total = matching,
            Matching = matching,
            Noun = Text.T("History.Many"),
            NounOne = Text.T("History.One"),
            Keep = new Dictionary<string, string?> { ["from"] = days["from"], ["to"] = days["to"], ["shift"] = choices["shift"] },
        };
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = matching, Url = Toolbar.UrlWithPage };
        Period = new Period("/Till/History", filter.From, filter.To, Days.Of(DateTimeOffset.UtcNow, Days.Zone(Zone)), choices);
        ExportQuery = choices.Concat(days).Where(v => v.Value is not null).ToDictionary(v => v.Key, v => v.Value);
        ReportQuery = ExportQuery.Where(v => v.Key is not ("kind" or "q")).ToDictionary(v => v.Key, v => v.Value);
        Empty = narrowed
            ? new EmptyStateModel("history", Text.T("History.NoMatch"), Text.T("Common.ChangeTools"), false, ResetUrl: Url.Page("/Till/History"))
            : new EmptyStateModel("receipt", Text.T("History.Empty.Title"), Text.T("History.Empty.Text"), true, Url.Page("/Till/Sale"), Text.T("Menu.Sell"));
    }

    public async Task<IActionResult> OnGetExportAsync()
        => File(await history.CsvAsync(Me, Read(), Languages.Current, Ct), "text/csv", $"tapsale-{Dates.Iso(Dates.Today(Zone))}.csv");
}
