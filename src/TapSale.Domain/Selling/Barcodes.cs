using TapSale.Domain.Records;

namespace TapSale.Domain.Selling;

/// <summary>The barcode of a product: what a scanner reads, to find the product at the till. Any text of printable characters; it belongs to no version, nothing sold names it.</summary>
public static class Barcodes
{
    public const int MaxLength = 64;

    /// <summary>
    /// The code as it is kept and compared: without spaces and control characters (a scanner ends with one). A UPC-A of twelve digits becomes the EAN-13 it is (a nought in
    /// front): the camera of an iPhone reads it that way, a scanner with a cable does not.
    /// </summary>
    public static string Clean(string? text)
    {
        var code = new string([.. (text ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c))]);
        return code.Length == 12 && HasCheckDigit(code) ? "0" + code : code;
    }

    /// <summary>Whether a cleaned code can be kept.</summary>
    public static bool IsValid(string code) => code.Length is > 0 and <= MaxLength && code.AsSpan().IndexOfAnyExceptInRange('!', '~') < 0;

    /// <summary>The products on sale with this code, in their order; more than one when somebody gave it twice.</summary>
    public static List<Product> Find(IEnumerable<Product> products, string? scanned)
    {
        ArgumentNullException.ThrowIfNull(products);
        var code = Clean(scanned);
        return code.Length == 0 ? [] : [.. products.Where(p => p.IsActive && p.Barcode == code)];
    }

    /// <summary>Another product on sale that has this code already; a form says so before the till has two answers to one scan.</summary>
    public static Product? Other(IEnumerable<Product> products, string? code, Guid product) => Find(products, code).Find(p => p.Id != product);

    /// <summary>The check digit of EAN and UPC: from the right, the digits count three times and once in turn.</summary>
    private static bool HasCheckDigit(string code)
    {
        var sum = 0;
        for (var i = 0; i < code.Length; i++)
        {
            if (!char.IsAsciiDigit(code[i]))
            {
                return false;
            }

            sum += (code[i] - '0') * ((code.Length - i) % 2 == 0 ? 3 : 1);
        }

        return sum % 10 == 0;
    }
}
