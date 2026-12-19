namespace TapSale.Domain.Selling;

/// <summary>The limits of the format, the same for every app and the server.</summary>
public static class Limits
{
    /// <summary>The most sales of one <c>POST sales</c>; a till sends the rest with the next one.</summary>
    public const int SalesPerBatch = 100;

    /// <summary>The largest picture of a product: 5 MB.</summary>
    public const long ImageBytes = 5 * 1024 * 1024;

    public const int MinQuantity = 1;

    public const int MaxQuantity = 999;

    /// <summary>The most lines of one sale.</summary>
    public const int SaleLines = 500;

    /// <summary>The highest price in the smallest unit of its currency: 999,999.99 €, 99,999,999 ¥.</summary>
    public const long MaxPriceCents = 99_999_999;

    /// <summary>The highest amount of cash of a shift or a sale, likewise: 999,999,999.99 €.</summary>
    public const long MaxCashCents = 99_999_999_999;

    public const int ListName = 120;

    public const int CategoryName = 80;

    public const int ProductName = 120;

    public const int ShiftName = 120;

    /// <summary>The head and the foot of a receipt: so many characters in so many lines.</summary>
    public const int ReceiptText = 400, ReceiptLines = 8;

    /// <summary>How far the clock of a till may be ahead.</summary>
    public static readonly TimeSpan ClockAhead = TimeSpan.FromDays(1);

    /// <summary>The colour of a category or product that names none: TapSale's accent.</summary>
    public const string DefaultColor = "#167D6D";

    /// <summary>A colour is <c>#RRGGBB</c>.</summary>
    public static bool IsColor(string? color) => color is { Length: 7 } && color[0] == '#' && color.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    /// <summary>The lines of a text of a receipt, without spaces at their ends, control characters and empty lines around them.</summary>
    public static List<string> Lines(string? text)
    {
        var lines = (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n').Select(CleanName).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return [.. lines.SkipWhile(l => l.Length == 0)];
    }

    /// <summary>A name without spaces around it and without control characters; empty when nothing is left.</summary>
    public static string CleanName(string? name)
        => name is null ? string.Empty : new string([.. name.Where(c => !char.IsControl(c))]).Trim();
}
