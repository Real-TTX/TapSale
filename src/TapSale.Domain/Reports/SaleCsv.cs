using System.Globalization;
using System.Text;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;
using TapSale.Domain.Texts;

namespace TapSale.Domain.Reports;

/// <summary>
/// The sales as a table for a spreadsheet: a row per line of a sale, <c>;</c> between the columns, the time in the zone of the person, amounts with a decimal comma in
/// German (Excel reads them as numbers) and their currency and tax rate (percent, empty without one) in columns of their own, and no text that a spreadsheet would run as a formula.
/// </summary>
public static class SaleCsv
{
    /// <summary>The columns in their order, German and English.</summary>
    public static IReadOnlyList<(string German, string English)> Columns { get; } =
    [
        ("Zeit", "Time"), ("Beleg", "Receipt"), ("Verkäufer", "Seller"), ("Verkaufsliste", "SaleList"), ("Schicht", "Shift"), ("Gerät", "Device"), ("Vorgang", "Entry"),
        ("Produkt", "Product"), ("Art", "Kind"), ("Menge", "Quantity"), ("Einzelpreis", "UnitPrice"), ("Summe", "Total"), ("Währung", "Currency"), ("Steuersatz", "TaxRate"),
    ];

    /// <summary>
    /// The table of these sales in the order they were sold. <paramref name="listName"/> names a list, <paramref name="listCurrency"/> its currency (ISO 4217),
    /// <paramref name="shiftName"/> a shift (null: none).
    /// A cancelled quantity is negative, so the columns add up.
    /// </summary>
    public static string Write(IEnumerable<Sale> sales, Func<Guid, string?> listName, Func<Guid, string?> listCurrency, Func<Guid, string?> shiftName, TimeZoneInfo zone, string? language)
    {
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(listName);
        ArgumentNullException.ThrowIfNull(listCurrency);
        ArgumentNullException.ThrowIfNull(shiftName);
        var csv = new StringBuilder();
        csv.AppendJoin(';', Columns.Select(c => DomainTexts.Pick(language, c))).Append("\r\n");
        foreach (var sale in sales.OrderBy(s => s.SoldAt).ThenBy(s => s.Id.ToString(), StringComparer.Ordinal))
        {
            var currency = Currencies.Of(listCurrency(sale.ListId));
            foreach (var line in sale.Lines)
            {
                csv.AppendJoin(';',
                    Days.Local(sale.SoldAt, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    sale.Id.ToString(),
                    Text(sale.Seller.Name),
                    Text(listName(sale.ListId)),
                    Text(sale.ShiftId is { } shift ? shiftName(shift) : null),
                    Text(sale.Device),
                    Text(DomainTexts.Kind(sale.Kind, language)),
                    Text(line.Name),
                    Text(DomainTexts.Kind(line.Kind, language)),
                    (sale.Kind == SaleKind.Cancellation ? -line.Quantity : line.Quantity).ToString(CultureInfo.InvariantCulture),
                    Money.Plain(line.PriceCents, currency, language),
                    Money.Plain(line.TotalCents, currency, language),
                    currency.Code,
                    line.TaxRate is { } rate ? TaxRates.Plain(rate, language) : string.Empty).Append("\r\n");
            }
        }

        return csv.ToString();
    }

    /// <summary>The bytes of a file: UTF-8 with its mark, so Excel reads the umlauts.</summary>
    public static byte[] Bytes(string csv)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return [.. utf8.GetPreamble(), .. utf8.GetBytes(csv)];
    }

    /// <summary>
    /// A text as a cell: always in quotes, and with an apostrophe in front when it begins like a formula (<c>= + - @</c>, a tab or a line break), because a spreadsheet
    /// runs one also inside quotes.
    /// </summary>
    public static string Text(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            text = "'" + text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
