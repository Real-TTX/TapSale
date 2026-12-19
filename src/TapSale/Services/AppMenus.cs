using System.Text.Json;
using System.Text.Json.Serialization;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>One menu of the menus a shell shows for the page (MatDesign docs/PLATFORM.md "The menus of the window in front").</summary>
public sealed record AppMenu(string Label, IReadOnlyList<AppMenuItem> Items);

/// <summary>An entry: a link (<see cref="Href"/>, a path of TapSale) or a line.</summary>
public sealed record AppMenuItem(string? Label = null, string? Href = null, bool Separator = false)
{
    public static AppMenuItem Line { get; } = new(Separator: true);
}

/// <summary>
/// The menus of TapSale in a shell's bar (MatOS shows them in its status bar while TapSale's window is in front, like the menu bar of a Mac). <c>_Layout</c> writes them into
/// <c>&lt;template data-app-menu&gt;</c>; matui.js gives them to the shell, and MatPlatform's <c>MatAppMenuTagHelper</c> names the shells (<c>MAT_FRAME_ANCESTORS</c>).
/// </summary>
public static class AppMenus
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public static IReadOnlyList<AppMenu> For(bool admin)
    {
        var app = new List<AppMenuItem> { new(Text.T("Help.Title"), "/Help"), AppMenuItem.Line, new(Text.T("Settings.Title"), "/Account") };
        if (admin)
        {
            app.Add(new AppMenuItem(Text.T("Admin.Title"), "/Admin/Users"));
        }

        return
        [
            new AppMenu(Ui.AppName, app),
            new AppMenu(Text.T("AppMenu.File"), [new(Text.T("Lists.New"), "/Lists/Edit")]),
            new AppMenu(Text.T("AppMenu.Go"),
            [
                new(Text.T("Menu.Sell"), "/Sale"), new(Text.T("Shifts.One"), "/Sale/Shift"), new(Text.T("History.Title"), "/History"), new(Text.T("Reports.Title"), "/Reports"),
                new(Text.T("Lists.Title"), "/Lists"),
            ]),
        ];
    }

    /// <summary>The JSON of the template. The default encoder escapes <c>&lt;</c>, so nothing can close the template.</summary>
    public static string ToJson(IReadOnlyList<AppMenu> menus) => JsonSerializer.Serialize(new { menus }, Json);
}
