namespace TapSale.Domain.Selling;

/// <summary>An icon of a product or category: its key in the records, its symbol, its name.</summary>
public sealed record ProductIcon(string Key, string Symbol, string German, string English)
{
    public string Name(string? language) => Texts.DomainTexts.IsGerman(language) ? German : English;
}

/// <summary>The icons of products and categories. An unknown one (of a newer app) is shown as <see cref="Default"/>.</summary>
public static class ProductIcons
{
    public const string Default = "tag";

    public static IReadOnlyList<ProductIcon> All { get; } =
    [
        new("tag", "🏷️", "Allgemein", "General"),
        new("drink", "🥤", "Getränk", "Drink"),
        new("beer", "🍺", "Bier", "Beer"),
        new("food", "🍽️", "Essen", "Food"),
        new("sausage", "🌭", "Wurst", "Sausage"),
        new("dessert", "🍰", "Nachtisch", "Dessert"),
        new("coffee", "☕", "Kaffee", "Coffee"),
        new("wine", "🍷", "Wein", "Wine"),
        new("snack", "🥨", "Snack", "Snack"),
        new("icecream", "🍦", "Eis", "Ice cream"),
        new("ticket", "🎟️", "Ticket", "Ticket"),
        new("deposit", "↩️", "Pfand", "Deposit"),
    ];

    public static bool Contains(string? key) => All.Any(i => i.Key == key);

    public static ProductIcon Of(string? key) => All.FirstOrDefault(i => i.Key == key) ?? All[0];

    public static string SymbolOf(string? key) => Of(key).Symbol;
}
