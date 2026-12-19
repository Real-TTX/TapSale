using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>A new sale list. Its id is made with the form, so the button pressed twice makes one list.</summary>
public sealed class ListNewModel(ListService lists) : SalePageModel
{
    [BindProperty] public Guid Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public CategoryDisplayMode Display { get; set; }

    public IEnumerable<Choice> Displays { get; } = ListSettingsModel.DisplayChoices();

    public void OnGet() => Id = Guid.NewGuid();

    public async Task<IActionResult> OnPostAsync()
    {
        var made = await lists.SaveAsync(Me, Id, new ListInput { Name = Name ?? string.Empty, CategoryDisplayMode = Display }, Ct);
        if (!made.Ok)
        {
            return Refused(made.Problem!, ("name", nameof(Name)), ("categoryDisplayMode", nameof(Display)));
        }

        Flash(Text.T("Common.SavedNamed", made.Value!.Name));
        return RedirectToPage("/Till/List", new { id = Id });
    }
}
