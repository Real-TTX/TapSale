using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>Name, look in the till and archive of a sale list; its owner deletes it here. With sales in it the person types its name: those go too.</summary>
public sealed class ListSettingsModel(ListService lists, HistoryService history) : ListPageModel(lists)
{
    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public CategoryDisplayMode Display { get; set; }

    [BindProperty] public bool Active { get; set; }

    [BindProperty] public string? TypedName { get; set; }

    public int Sales { get; private set; }

    public IEnumerable<Choice> Displays { get; } = DisplayChoices();

    public static IEnumerable<Choice> DisplayChoices() => Enum.GetValues<CategoryDisplayMode>().Select(m => new Choice(m.ToString(), Text.T("Lists.Display." + m)));

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        (Name, Display, Active) = (List.Name, List.CategoryDisplayMode, List.IsActive);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        var saved = await Lists.SaveAsync(Me, id, new ListInput { Name = Name ?? string.Empty, CategoryDisplayMode = Display, IsActive = Active }, Ct);
        if (!saved.Ok)
        {
            return Refused(saved.Problem!, ("name", nameof(Name)), ("categoryDisplayMode", nameof(Display)));
        }

        Flash(Text.T("Common.SavedNamed", saved.Value!.Name));
        return RedirectToPage("/Till/ListSettings", new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        if (Sales > 0 && !string.Equals(Limits.CleanName(TypedName), List.Name, StringComparison.OrdinalIgnoreCase))
        {
            (Name, Display, Active) = (List.Name, List.CategoryDisplayMode, List.IsActive);
            AddError(nameof(TypedName), Text.T("Lists.Delete.WrongName"));
            return Page();
        }

        var gone = await Lists.DeleteAsync(Me, id, Sales > 0, Ct);
        if (!gone.Ok)
        {
            return Refused(gone.Problem!);
        }

        Flash(Text.T("Common.DeletedNamed", List.Name));
        return RedirectToPage("/Till/Lists");
    }

    private async Task<IActionResult?> ReadyAsync(Guid id)
    {
        if (await LoadAsync(id, toChange: true) is { } out_)
        {
            return out_;
        }

        Sales = Owns ? await history.CountAsync(id, Ct) : 0;
        return null;
    }
}
