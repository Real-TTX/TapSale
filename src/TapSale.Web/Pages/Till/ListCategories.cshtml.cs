using Microsoft.AspNetCore.Mvc;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The categories of a sale list in the order of the till.</summary>
public sealed class ListCategoriesModel(ListService lists) : ListPageModel(lists)
{
    public List<OrderRow> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (await LoadAsync(id, toChange: true) is { } out_)
        {
            return out_;
        }

        Rows = [.. List.Categories.Select(c => new OrderRow(
            c.Id, c.Name, string.Join(", ", List.Products.Where(p => p.CategoryId == c.Id).Take(6).Select(p => p.Name)), ProductIcons.SymbolOf(c.Icon), c.Color, null, null, c.IsActive,
            Url.Page("/Till/Category", new { listId = id, id = c.Id })))];
        return Page();
    }
}
