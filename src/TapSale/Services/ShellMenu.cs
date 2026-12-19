using TapSale.Localization;

namespace TapSale.Services;

/// <summary>One menu of the switcher at the foot of the menu.</summary>
public sealed record MenuArea(string Id, string Title, string Icon, string Url);

/// <summary>The menus of the standalone TapSale's switcher (selling, the settings of the person, the administration) and which one a page belongs to.</summary>
public static class ShellMenu
{
    public static IReadOnlyList<MenuArea> Areas(bool admin)
    {
        var list = new List<MenuArea>
        {
            new("sale", Text.T("Menu.Till"), "tapsale", "/Sale"),
            new("settings", Text.T("Settings.Title"), "settings", "/Account"),
        };
        if (admin)
        {
            list.Add(new MenuArea("admin", Text.T("Admin.Title"), "shield", "/Admin/Users"));
        }

        return list;
    }

    /// <summary>The menu a page belongs to, by its address.</summary>
    public static string AreaOf(PathString path)
        => path.StartsWithSegments("/Admin", StringComparison.OrdinalIgnoreCase) ? "admin" : path.StartsWithSegments("/Account", StringComparison.OrdinalIgnoreCase) ? "settings" : "sale";
}
