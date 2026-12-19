using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>
/// A product: new, or changed. Its name, price, kind and tax rate belong to a version that is never changed (the sales of before keep theirs); this page names a new version
/// when one of the four changes and keeps the old one otherwise.
/// </summary>
public sealed class ProductModel(ListService lists, SaleOptions where) : ListPageModel(lists)
{
    /// <summary>The ids of a new product and of the next version, made with the form: the button pressed twice makes one of each.</summary>
    [BindProperty] public Guid ProductId { get; set; }

    [BindProperty] public Guid VersionId { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Price { get; set; } = string.Empty;

    /// <summary>Percent as typed; empty: nothing is said about tax.</summary>
    [BindProperty] public string? Tax { get; set; }

    [BindProperty] public string? Barcode { get; set; }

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

    private static string? Percent(int? rate) => rate is { } r ? TaxRates.Plain(r, Languages.Current) : null;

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
            (Tax, Barcode) = (Percent(p.TaxRate), p.Barcode);
        }
        else
        {
            // the rate of the product before: whoever gave none gets none here either
            Tax = Percent(List.Products.Where(x => x.IsActive).MaxBy(x => x.SortOrder)?.TaxRate);
            Barcode = Request.Query["barcode"];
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

        if (!TaxRates.TryParse(Tax, out var rate))
        {
            AddError(nameof(Tax), Text.T("Products.Tax.Invalid", TaxRates.Plain(810, Languages.Current)));
        }

        if (Active && Barcodes.Other(List.Products, Barcode, id ?? ProductId) is { } other)
        {
            AddError(nameof(Barcode), Text.T("Products.Barcode.Taken", other.Name));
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
            Id = id ?? ProductId, VersionId = VersionId, Name = Limits.CleanName(Name), PriceCents = cents, Kind = Kind, TaxRate = rate ?? TaxRates.None, Barcode = Barcode ?? string.Empty, CategoryId = Guid.TryParse(Category, out var c) ? c : null,
            Icon = Icon, Color = Color, IsActive = Active,
            SortOrder = Known?.SortOrder ?? List.Products.Select(p => p.SortOrder).DefaultIfEmpty(0).Max() + 10,
        };
        if (Known is { } known && known.Version().IsSameAs(product.Name, product.PriceCents, product.Kind, rate))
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
            return Refused(saved.Problem!, ("name", nameof(Name)), ("priceCents", nameof(Price)), ("kind", nameof(Kind)), ("taxRate", nameof(Tax)), ("barcode", nameof(Barcode)), ("icon", nameof(Icon)), ("color", nameof(Color)));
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
