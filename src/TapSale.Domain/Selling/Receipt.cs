using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using TapSale.Domain.Records;
using TapSale.Domain.Reports;
using TapSale.Domain.Texts;

namespace TapSale.Domain.Selling;

/// <summary>How a row of a receipt stands on the paper.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReceiptRowKind>))]
public enum ReceiptRowKind
{
    /// <summary>A text in the middle.</summary>
    [JsonStringEnumMemberName("center")] Center = 0,

    /// <summary>A text at the left.</summary>
    [JsonStringEnumMemberName("text")] Text = 1,

    /// <summary>A text at the left and an amount at the right.</summary>
    [JsonStringEnumMemberName("pair")] Pair = 2,

    /// <summary>A line across the paper.</summary>
    [JsonStringEnumMemberName("line")] Line = 3,
}

/// <summary>One row of a receipt.</summary>
/// <param name="Kind">How it stands there.</param>
/// <param name="Left">The text; empty for a line.</param>
/// <param name="Right">The text at the right of a pair.</param>
/// <param name="Strong">Bold and larger: the name at the top, the total, "cancelled".</param>
public sealed record ReceiptRow(ReceiptRowKind Kind, string Left = "", string? Right = null, bool Strong = false);

/// <summary>
/// The receipt of a sale, row by row: the same on every printer and in every app, which only draw the rows. It says what was sold, by whom, when and for how much, and the tax
/// inside it when the products have a rate. It is no fiscal receipt: TapSale has no certified security device, and the last row says so (docs/REVIEW.md). What such a device
/// would sign belongs before that row.
/// </summary>
public static class Receipt
{
    /// <summary>The columns of paper of 80 mm, and of 58 mm.</summary>
    public const int WideColumns = 42, NarrowColumns = 32;

    /// <summary>The number a person reads: the beginning of the id of the sale, as the history finds it.</summary>
    public static string Number(Guid sale) => sale.ToString("N")[..8].ToUpperInvariant();

    public static List<ReceiptRow> Rows(Sale sale, SaleList list, TimeZoneInfo zone, string? language)
    {
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(list);
        var currency = Currencies.Of(list.Currency);
        string Amount(long cents) => Money.Format(cents, currency, language);
        string Say(string german, string english) => DomainTexts.IsGerman(language) ? german : english;
        var rows = new List<ReceiptRow>();

        var head = Limits.Lines(list.ReceiptHeader);
        rows.Add(new(ReceiptRowKind.Center, head.Count > 0 ? head[0] : list.Name, Strong: true));
        rows.AddRange(head.Skip(1).Select(l => new ReceiptRow(ReceiptRowKind.Center, l)));
        if (head.Count > 0 && head[0] != list.Name)
        {
            rows.Add(new(ReceiptRowKind.Center, list.Name));
        }

        rows.Add(new(ReceiptRowKind.Line));
        if (sale.Kind == SaleKind.Cancellation)
        {
            rows.Add(new(ReceiptRowKind.Center, Say("STORNO", "CANCELLATION"), Strong: true));
            if (sale.OriginalId is { } original)
            {
                rows.Add(new(ReceiptRowKind.Text, Say("Storniert Beleg ", "Cancels receipt ") + Number(original)));
            }
        }

        var sold = Days.Local(sale.SoldAt, zone);
        rows.Add(new(ReceiptRowKind.Pair, Say("Beleg ", "Receipt ") + Number(sale.Id), sold.ToString(Say("dd.MM.yyyy HH:mm", "dd/MM/yyyy HH:mm"), CultureInfo.InvariantCulture)));
        rows.Add(sale.Device.Length > 0 ? new(ReceiptRowKind.Pair, sale.Seller.Name, sale.Device) : new(ReceiptRowKind.Text, sale.Seller.Name));
        rows.Add(new(ReceiptRowKind.Line));

        // a letter behind an amount names its rate in the table below
        var taxes = TaxRates.Sums(sale.Lines.Select(l => (l.TaxRate, l.TotalCents))).Where(t => t.TaxRate is not null).ToList();
        string Letter(int? rate) => taxes.FindIndex(t => t.TaxRate == rate) is >= 0 and < 26 and var i && rate is not null ? " " + (char)('A' + i) : string.Empty;
        foreach (var line in sale.Lines)
        {
            var total = Amount(line.TotalCents) + Letter(line.TaxRate);
            if (line.Quantity == 1)
            {
                rows.Add(new(ReceiptRowKind.Pair, line.Name, total));
                continue;
            }

            rows.Add(new(ReceiptRowKind.Text, line.Name));
            rows.Add(new(ReceiptRowKind.Pair, $"  {line.Quantity.ToString(CultureInfo.InvariantCulture)} × {Amount(line.PriceCents)}", total));
        }

        rows.Add(new(ReceiptRowKind.Line));
        rows.Add(new(ReceiptRowKind.Pair, Say("Summe", "Total"), Amount(sale.TotalCents), Strong: true));
        if (sale.TenderedCents is { } given)
        {
            rows.Add(new(ReceiptRowKind.Pair, Say("Bar gegeben", "Cash given"), Amount(given)));
            rows.Add(new(ReceiptRowKind.Pair, Say("Rückgeld", "Change"), Amount(sale.ChangeCents ?? 0)));
        }

        if (taxes.Count > 0)
        {
            rows.Add(new(ReceiptRowKind.Line));
            foreach (var tax in taxes)
            {
                var rate = TaxRates.Format(tax.TaxRate!.Value, language);
                rows.Add(new(ReceiptRowKind.Pair, $"{Letter(tax.TaxRate).Trim()} {Say("Netto", "Net")}", Amount(tax.NetCents)));
                rows.Add(new(ReceiptRowKind.Pair, $"   {rate} {Say("MwSt.", "VAT")}", Amount(tax.TaxCents)));
            }
        }

        rows.Add(new(ReceiptRowKind.Line));
        rows.AddRange(Limits.Lines(list.ReceiptFooter).Select(l => new ReceiptRow(ReceiptRowKind.Center, l)));
        rows.Add(new(ReceiptRowKind.Center, Say("Ohne TSE, kein Kassenbeleg nach § 146a AO.", "Not a fiscal receipt.")));
        return rows;
    }

    /// <summary>The rows on paper with so many columns of one width, for a receipt printer: words go on in the next line, an amount stands at the right.</summary>
    public static string Print(IEnumerable<ReceiptRow> rows, int columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 16);
        var text = new StringBuilder();
        foreach (var line in rows.SelectMany(r => Wrap(r, columns)))
        {
            text.Append(line).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>One row as lines of paper.</summary>
    public static List<string> Wrap(ReceiptRow row, int columns)
    {
        ArgumentNullException.ThrowIfNull(row);
        switch (row.Kind)
        {
            case ReceiptRowKind.Line:
                return [new string('-', columns)];
            case ReceiptRowKind.Center:
                return [.. Words(row.Left, columns).Select(l => new string(' ', (columns - Length(l)) / 2) + l)];
            case ReceiptRowKind.Text:
                return Words(row.Left, columns);
        }

        var right = Space(row.Right ?? string.Empty);
        var lines = Words(row.Left, columns);
        if (Length(lines[^1]) + 1 + Length(right) > columns)
        {
            // the name is long: it breaks so that the amount still stands beside its end, or below it
            lines = Words(row.Left, Math.Max(columns - Length(right) - 1, columns / 2));
            if (Length(lines[^1]) + 1 + Length(right) > columns)
            {
                lines.Add(string.Empty);
            }
        }

        lines[^1] += new string(' ', Math.Max(0, columns - Length(lines[^1]) - Length(right))) + right;
        return lines;
    }

    /// <summary>The rows as a text to pass on (a message, an e-mail): no columns, because its letters have different widths.</summary>
    public static string Share(IEnumerable<ReceiptRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return string.Join('\n', rows.Select(r => r.Kind switch
        {
            ReceiptRowKind.Line => string.Empty,
            ReceiptRowKind.Pair => $"{r.Left.Trim()}: {r.Right}",
            _ => r.Left,
        })) + "\n";
    }

    /// <summary>The words of a text in lines of at most this length; a longer word is cut. The spaces at the beginning stay.</summary>
    private static List<string> Words(string text, int columns)
    {
        var clean = Space(text);
        var indent = clean.Length - clean.TrimStart(' ').Length;
        var lines = new List<string>();
        var line = new string(' ', indent);
        var isEmpty = true;
        foreach (var word in clean.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = word;
            if (!isEmpty && Length(line) + 1 + Length(rest) > columns)
            {
                lines.Add(line);
                line = new string(' ', indent);
                isEmpty = true;
            }

            while (Length(line) + Length(rest) > columns && isEmpty)
            {
                var room = Math.Max(1, columns - Length(line));
                var runes = rest.EnumerateRunes().ToList();
                lines.Add(line + string.Concat(runes.Take(room)));
                rest = string.Concat(runes.Skip(room));
                line = new string(' ', indent);
            }

            if (rest.Length > 0)
            {
                line += (isEmpty ? string.Empty : " ") + rest;
                isEmpty = false;
            }
        }

        if (!isEmpty || lines.Count == 0)
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>A space that does not break is one column too, and a printer may not know it.</summary>
    private static string Space(string text) => text.Replace('\u00a0', ' ');

    /// <summary>How many columns a text takes: its characters (Unicode scalars), counted alike in every port.</summary>
    private static int Length(string text) => text.EnumerateRunes().Count();
}
