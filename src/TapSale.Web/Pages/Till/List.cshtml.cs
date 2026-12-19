using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>A row of a list that can be put into another order (<c>_TapSaleOrder</c>).</summary>
public sealed record OrderRow(Guid Id, string Title, string Sub, string Icon, string Color, string? Picture, string? End, bool IsActive, string? Url);

public sealed record OrderModel(bool CanChange, Guid ListId, string What, string Label, IReadOnlyList<OrderRow> Rows);

/// <summary>The products of a sale list in the order of the till.</summary>
public sealed class ListModel(ListService lists, ShareService sharing, SaleOptions where) : ListPageModel(lists)
{
    public List<OrderRow> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (await LoadAsync(id) is { } out_)
        {
            return out_;
        }

        var categories = List.Categories.ToDictionary(c => c.Id, c => c.Name);
        Rows = [.. List.Products.Select(p => new OrderRow(
            p.Id, p.Name,
            string.Join(" · ", new[] { p.CategoryId is { } c ? categories.GetValueOrDefault(c) : null, p.Kind == ProductKind.Product ? null : Text.T("Products.Kind." + p.Kind) }.Where(x => x is not null)),
            ProductIcons.SymbolOf(p.Icon), p.Color, p.ImageId is { } image ? $"{where.BrowserApi}/images/{image}" : null,
            Ui.Money(p.Kind == ProductKind.DepositReturn ? -p.PriceCents : p.PriceCents, Currencies.Of(List.Currency)), p.IsActive,
            Manages ? Url.Page("/Till/Product", new { listId = id, id = p.Id }) : null))];
        return Page();
    }

    /// <summary>The new order of the products or categories (js/order.js).</summary>
    public async Task<IActionResult> OnPostOrderAsync(Guid id, string what, List<Guid> order)
    {
        var saved = await Lists.OrderAsync(Me, id, what == "categories" ? new OrderInput { Categories = order } : new OrderInput { Products = order }, Ct);
        return saved.Ok ? new NoContentResult() : StatusCode(saved.Problem!.Kind == ProblemKind.NotFound ? StatusCodes.Status404NotFound : StatusCodes.Status403Forbidden);
    }

    public async Task<IActionResult> OnPostLeaveAsync(Guid id)
    {
        if (await LoadAsync(id) is { } out_)
        {
            return out_;
        }

        var left = await sharing.RemoveAsync(Me, id, Me.PersonId, Ct);
        if (!left.Ok)
        {
            return Refused(left.Problem!);
        }

        Flash(Text.T("Lists.Left", List.Name));
        return RedirectToPage("/Till/Lists");
    }
}
