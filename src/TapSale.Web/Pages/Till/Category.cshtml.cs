using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>A category: new, or changed.</summary>
public sealed class CategoryModel(ListService lists) : ListPageModel(lists)
{
    /// <summary>The id of a new category, made with the form: the button pressed twice makes one.</summary>
    [BindProperty] public Guid CategoryId { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Icon { get; set; } = ProductIcons.Default;

    [BindProperty] public string Color { get; set; } = Limits.DefaultColor;

    [BindProperty] public bool Active { get; set; } = true;

    public Category? Known { get; private set; }

    public bool IsNew => Known is null;

    public async Task<IActionResult> OnGetAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        (CategoryId, Name, Icon, Color, Active) = Known is { } c ? (c.Id, c.Name, c.Icon, c.Color, c.IsActive) : (Guid.NewGuid(), Name, Icon, Color, Active);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        var category = new Category
        {
            Id = id ?? CategoryId, Name = Name ?? string.Empty, Icon = Icon, Color = Color, IsActive = Active,
            SortOrder = Known?.SortOrder ?? List.Categories.Select(c => c.SortOrder).DefaultIfEmpty(0).Max() + 10,
        };
        var saved = await Lists.SaveCategoryAsync(Me, listId, category.Id, category, Ct);
        if (!saved.Ok)
        {
            return Refused(saved.Problem!, ("name", nameof(Name)), ("icon", nameof(Icon)), ("color", nameof(Color)));
        }

        Flash(Text.T("Common.SavedNamed", saved.Value!.Name));
        return RedirectToPage("/Till/ListCategories", new { id = listId });
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid listId, Guid id)
    {
        if (await LoadAsync(listId, id) is { } out_)
        {
            return out_;
        }

        var gone = await Lists.DeleteCategoryAsync(Me, listId, id, Ct);
        if (!gone.Ok)
        {
            return Refused(gone.Problem!);
        }

        Flash(Text.T("Common.DeletedNamed", Known!.Name));
        return RedirectToPage("/Till/ListCategories", new { id = listId });
    }

    private async Task<IActionResult?> LoadAsync(Guid listId, Guid? id)
    {
        if (await LoadAsync(listId, toChange: true) is { } out_)
        {
            return out_;
        }

        Known = id is null ? null : List.Categories.FirstOrDefault(c => c.Id == id);
        return id is not null && Known is null ? NotFound() : null;
    }
}
