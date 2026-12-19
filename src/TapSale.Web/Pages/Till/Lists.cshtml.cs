using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The sale lists of the person: the own ones and those others shared with them.</summary>
public sealed class ListsModel(ListService lists) : SalePageModel
{
    public List<SaleList> Rows { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public EmptyStateModel Empty { get; private set; } = null!;

    /// <summary>They own a list that could use a certified security device (TSE), or does.</summary>
    public bool HasFiscalChoice { get; private set; }

    public async Task OnGetAsync()
    {
        var all = (await lists.ListsAsync(Me.PersonId, Ct)).Lists;
        var search = ListQuery.Text(Request, "q");
        var status = Request.Query["status"].ToString() is "active" or "archived" ? Request.Query["status"].ToString() : null;
        Rows = [.. all
            .Where(l => search is null || l.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) || l.Owner.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .Where(l => status is null || l.IsActive == (status == "active"))
            .OrderByDescending(l => l.IsActive)];
        HasFiscalChoice = all.Exists(l => l.Role == ListRole.Owner && l.Currency == FiscalRules.Currency);
        Toolbar = new ToolbarModel
        {
            Id = "lists",
            Action = Url.Page("/Till/Lists")!,
            Label = Text.T("Lists.Title"),
            Search = search,
            SearchPlaceholder = Text.T("Lists.Search"),
            Filters = [new FilterField("status", Text.T("Common.Status"), [new("active", Text.T("Common.Active")), new("archived", Text.T("Common.Archived"))], status)],
            SortOptions = [],
            Total = all.Count,
            Matching = Rows.Count,
            Noun = Text.T("Lists.Many"),
            NounOne = Text.T("Lists.One"),
        };
        Empty = all.Count > 0
            ? new EmptyStateModel("list", Text.T("Lists.NoMatch"), Text.T("Common.ChangeTools"), false, ResetUrl: Url.Page("/Till/Lists"))
            : new EmptyStateModel("list", Text.T("Lists.Empty.Title"), Text.T("Lists.Empty.Text"), true, Url.Page("/Till/ListNew"), Text.T("Lists.New"));
    }
}
