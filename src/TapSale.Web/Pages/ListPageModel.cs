using Microsoft.AspNetCore.Mvc;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>A page of one sale list: its products, categories, people or settings. A list that is none of the person's is not there.</summary>
public abstract class ListPageModel(ListService lists) : SalePageModel
{
    protected ListService Lists { get; } = lists;

    public SaleList List { get; private set; } = new();

    public bool Manages => List.Role != ListRole.Seller;

    public bool Owns => List.Role == ListRole.Owner;

    /// <summary>Loads the list; what keeps the person out of this page, or null.</summary>
    protected async Task<IActionResult?> LoadAsync(Guid id, bool toChange = false)
    {
        if (await Lists.GetAsync(Me.PersonId, id, Ct) is not { } list)
        {
            return NotFound();
        }

        List = list;
        return toChange && !Manages ? StatusCode(StatusCodes.Status403Forbidden) : null;
    }
}
