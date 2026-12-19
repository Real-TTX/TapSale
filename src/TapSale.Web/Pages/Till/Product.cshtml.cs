using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>
/// A product: new, or changed. Its name, price and kind belong to a version that is never changed (the sales of before keep theirs); this page names a new version when one
/// of the three changes and keeps the old one otherwise.
/// </summary>
public sealed class ProductModel(ListService lists, SaleOptions where) : ListPageModel(lists)
{
    /// <summary>The ids of a new product and of the next version, made with the form: the button pressed twice makes one of each.</summary>
    [BindProperty] public Guid ProductId { get; set; }

    [BindProperty] public Guid VersionId { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Price { get; set; } = string.Empty;

    [BindProperty] public ProductKind Kind { get; set; }

    [BindProperty] public string? Category { get; set; }

    [BindProperty] public string Icon { get; set; } = ProductIcons.Default;

    [BindProperty] public string Color { get; set; } = Limits.DefaultColor;

    [BindProperty] public bool Active { get; set; } = true;

    [BindProperty] public IFormFile? Picture { get; set; }

    [BindProperty] public bool RemovePicture { get; set; }

    public Product? Known { get; private set; }

    public bool IsNew => Known is null;

    public Currency Currency => Currencies.Of(List.Currency);

    public string? PictureUrl => Known?.ImageId is { } image ? $"{where.BrowserApi}/images/{image}" : null;

    public IEnumerable<Choice> Kinds { get; } = Enum.GetValues<ProductKind>().Select(k => new Choice(k.ToString(), Text.T("Products.Kind." + k)));

    public IEnumerable<Choice> Categories => List.Categories.Select(c => new Choice(c.Id.ToString(), c.Name)).Prepend(new Choice(string.Empty, Text.T("Products.Category.None")));

    public async Task<IActionResult> OnGetAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        (ProductId, VersionId) = (id ?? Guid.NewGuid(), Guid.NewGuid());
        if (Known is { } p)
        {
            (Name, Price, Kind, Category, Icon, Color, Active) = (p.Name, Ui.Amount(p.PriceCents, Currency), p.Kind, p.CategoryId?.ToString(), p.Icon, p.Color, p.IsActive);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        if (!Money.TryParse(Price, Currency, Limits.MaxPriceCents, out var cents))
        {
            AddError(nameof(Price), Text.T("Products.Price.Invalid", Ui.Example(350, Currency)));
        }

        if (Picture is { Length: > Limits.ImageBytes })
        {
            AddError(nameof(Picture), Text.T("Products.Image.TooLarge"));
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var product = new Product
        {
            Id = id ?? ProductId, VersionId = VersionId, Name = Limits.CleanName(Name), PriceCents = cents, Kind = Kind, CategoryId = Guid.TryParse(Category, out var c) ? c : null,
            Icon = Icon, Color = Color, IsActive = Active,
            SortOrder = Known?.SortOrder ?? List.Products.Select(p => p.SortOrder).DefaultIfEmpty(0).Max() + 10,
        };
        if (Known is { } known && known.Version().IsSameAs(product.Name, product.PriceCents, product.Kind))
        {
            product.VersionId = known.VersionId;
        }

        var saved = await Lists.SaveProductAsync(Me, listId, product.Id, product, Ct);
        if (saved.Ok && Picture is { Length: > 0 })
        {
            using var buffer = new MemoryStream();
            await Picture.CopyToAsync(buffer, Ct);
            saved = await Lists.SavePictureAsync(Me, listId, product.Id, buffer.ToArray(), Ct);
            if (!saved.Ok)
            {
                // the product is there already: the page goes on with it, only the picture is missing
                FlashError(saved.Problem!.Message);
                return RedirectToPage("/Till/Product", new { listId, id = product.Id });
            }
        }
        else if (saved.Ok && RemovePicture && Known?.ImageId is not null)
        {
            saved = await Lists.DeletePictureAsync(Me, listId, product.Id, Ct);
        }

        if (!saved.Ok)
        {
            return Refused(saved.Problem!, ("name", nameof(Name)), ("priceCents", nameof(Price)), ("kind", nameof(Kind)), ("icon", nameof(Icon)), ("color", nameof(Color)));
        }

        Flash(Text.T("Common.SavedNamed", saved.Value!.Name));
        return RedirectToPage("/Till/List", new { id = listId });
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid listId, Guid id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        var gone = await Lists.DeleteProductAsync(Me, listId, id, Ct);
        if (!gone.Ok)
        {
            FlashError(gone.Problem!.Message);
            return RedirectToPage("/Till/Product", new { listId, id });
        }

        Flash(Text.T("Common.DeletedNamed", Known!.Name));
        return RedirectToPage("/Till/List", new { id = listId });
    }

    private async Task<IActionResult?> LoadAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, toChange: true) is { } out_)
        {
            return out_;
        }

        Known = id is null ? null : List.Products.FirstOrDefault(p => p.Id == id);
        return id is not null && Known is null ? NotFound() : null;
    }
}
