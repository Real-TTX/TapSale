using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>Small helpers for the markup of the toolkit: icons, the logo, initials, amounts.</summary>
public static partial class Ui
{
    public const string AppId = "tapsale";

    public const string AppName = "TapSale";

    /// <summary>TapSale's accent (white on it 5.1:1).</summary>
    public const string Accent = Limits.DefaultColor;

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex NameRegex();

    /// <summary>An icon from the page's inline sprite (the toolkit's and TapSale's own).</summary>
    public static IHtmlContent Icon(string name, string? extraClass = null)
        => NameRegex().IsMatch(name)
            ? new HtmlString($"<svg class=\"{(string.IsNullOrEmpty(extraClass) ? "mat-icon" : "mat-icon " + extraClass)}\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-{name}\"></use></svg>")
            : throw new ArgumentException($"'{name}' is not an icon name.", nameof(name));

    public static string Initials(string name) => UiHtml.Initials(name);

    /// <summary>An amount in the language of the page: <c>3,50 €</c> / <c>€3.50</c>.</summary>
    public static string Money(long cents, Currency currency) => Domain.Selling.Money.Format(cents, currency, Languages.Current);

    /// <summary>An amount as it is typed into a field: <c>3,50</c> / <c>3.50</c>.</summary>
    public static string Amount(long cents, Currency currency) => Domain.Selling.Money.Plain(cents, currency, Languages.Current);

    /// <summary>What a person should type, for a message: "120,50" of a currency with two decimals is "120,500" with three and "12050" without any.</summary>
    public static string Example(long cents, Currency currency) => Amount(currency.Digits == 3 ? cents * 10 : cents, currency);

    /// <summary>The currencies to choose from: <c>CHF – Schweizer Franken</c>, by their code.</summary>
    public static IEnumerable<Choice> Currencies(IEnumerable<Currency> all) => all.Select(c => new Choice(c.Code, $"{c.Code} – {c.Name(Languages.Current)}"));

    /// <summary>The dark modules of a QR code as the path of an SVG, with four light ones around it (js/qr.js does the same).</summary>
    public static string QrPath(QrCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var path = new StringBuilder();
        for (var y = 0; y < code.Size; y++)
        {
            for (var x = 0; x < code.Size; x++)
            {
                var from = x;
                while (code[x, y])
                {
                    x++;
                }

                if (x > from)
                {
                    path.Append(CultureInfo.InvariantCulture, $"M{from + 4} {y + 4}h{x - from}v1h-{x - from}z");
                }
            }
        }

        return path.ToString();
    }

    /// <summary>The short number of a receipt: the beginning of its id.</summary>
    public static string Receipt(Guid id) => Domain.Selling.Receipt.Number(id);
}
