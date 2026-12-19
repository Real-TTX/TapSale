using TapSale.Domain.Records;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Texts;

/// <summary>The few texts the domain itself writes, German and English: why a sale is refused, the kinds, the columns of the CSV. Everything that is not <c>de</c> is English.</summary>
public static class DomainTexts
{
    public static bool IsGerman(string? language) => language is not null && language.StartsWith("de", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why a sale is refused (<see cref="SaleErrors"/>), in a sentence.</summary>
    public static string Refusal(string? error, string? language) => Pick(language, error switch
    {
        SaleErrors.ListUnknown => ("Diese Verkaufsliste gibt es für dich nicht mehr.", "This sale list is no longer there for you."),
        SaleErrors.ProductUnknown => ("Ein Produkt dieses Verkaufs gehört nicht zur Verkaufsliste.", "A product of this sale does not belong to the sale list."),
        SaleErrors.TotalMismatch => ("Die Summe stimmt nicht mit den Preisen der Produkte überein.", "The total does not match the prices of the products."),
        SaleErrors.InsufficientCash => ("Es wurde weniger gegeben, als der Verkauf kostet.", "Less cash was given than the sale costs."),
        SaleErrors.ShiftUnknown => ("Die Schicht dieses Verkaufs gibt es nicht, oder sie war da nicht offen.", "The shift of this sale does not exist or was not open then."),
        SaleErrors.IdTaken => ("Die Nummer dieses Verkaufs ist schon vergeben.", "The id of this sale is taken already."),
        _ => ("Dieser Verkauf ist nicht vollständig.", "This sale is not complete."),
    });

    public static string Kind(ProductKind kind, string? language) => Pick(language, kind switch
    {
        ProductKind.DepositCharge => ("Pfand", "Deposit"),
        ProductKind.DepositReturn => ("Pfandrückgabe", "Deposit returned"),
        _ => ("Produkt", "Product"),
    });

    public static string Kind(SaleKind kind, string? language) => Pick(language, kind == SaleKind.Cancellation ? ("Storno", "Cancellation") : ("Verkauf", "Sale"));

    public static string Role(ListRole role, string? language) => Pick(language, role switch
    {
        ListRole.Owner => ("Eigentümer", "Owner"),
        ListRole.Manager => ("Verwalter", "Manager"),
        _ => ("Verkäufer", "Seller"),
    });

    internal static string Pick(string? language, (string German, string English) text) => IsGerman(language) ? text.German : text.English;
}
