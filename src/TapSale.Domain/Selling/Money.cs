using System.Globalization;
using System.Text;

namespace TapSale.Domain.Selling;

/// <summary>
/// Amounts in whole cents: reading what a person typed and writing it for people. One parser for every place and language, so that <c>3,50</c> and <c>3.50</c> are
/// the same amount everywhere; what could mean two amounts (<c>1.234</c>) is not guessed but refused.
/// </summary>
public static class Money
{
    /// <summary>The space between an amount and its currency sign does not break.</summary>
    private const char Nbsp = '\u00a0';

    /// <summary>
    /// Reads an amount: <c>3</c>, <c>3,5</c>, <c>3.50</c>, <c>3,50 €</c>, <c>€ 3.50</c>, <c>1.234,56</c>, <c>1,234.56</c>, <c>1 234,56</c>, <c>-2,00</c>. The last of two
    /// different separators is the decimal one; the same separator more than once groups thousands; a single one with one or two digits behind it is the decimal one.
    /// A single separator with three digits behind it could mean a thousand or a part of a cent: false, as for everything else that is no amount.
    /// </summary>
    public static bool TryParse(string? text, out long cents)
    {
        cents = 0;
        var value = Strip(text);
        var negative = false;
        if (value.Length > 0 && value[0] is '-' or '−' or '+')
        {
            negative = value[0] != '+';
            value = value[1..];
        }

        if (value.Length == 0 || value.AsSpan().IndexOfAnyExcept("0123456789.,") >= 0 || value.AsSpan().IndexOfAny("0123456789") < 0)
        {
            return false;
        }

        var points = value.Count(c => c == '.');
        var commas = value.Count(c => c == ',');
        char? mark = null;
        char? group = null;
        if (points > 0 && commas > 0)
        {
            mark = value.LastIndexOf('.') > value.LastIndexOf(',') ? '.' : ',';
            group = mark == '.' ? ',' : '.';
            if (value.Count(c => c == mark) > 1)
            {
                return false;
            }
        }
        else if (points + commas == 1)
        {
            mark = points == 1 ? '.' : ',';
        }
        else if (points + commas > 1)
        {
            group = points > 0 ? '.' : ',';
        }

        var whole = value;
        var part = string.Empty;
        if (mark is { } m)
        {
            var at = value.LastIndexOf(m);
            whole = value[..at];
            part = value[(at + 1)..];
            if (part.Length > 2)
            {
                return false;
            }
        }

        if (group is { } g)
        {
            var groups = whole.Split(g);
            if (groups[0].Length is 0 or > 3 || groups.Skip(1).Any(x => x.Length != 3))
            {
                return false;
            }

            whole = string.Concat(groups);
        }

        whole = whole.TrimStart('0');
        if (whole.Length > 13)
        {
            return false;
        }

        cents = (whole.Length == 0 ? 0 : long.Parse(whole, NumberStyles.None, CultureInfo.InvariantCulture)) * 100;
        cents += part.Length == 0 ? 0 : int.Parse(part.PadRight(2, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
        cents = negative ? -cents : cents;
        return true;
    }

    /// <summary>Reads an amount that is not negative and at most <paramref name="max"/>.</summary>
    public static bool TryParse(string? text, long max, out long cents) => TryParse(text, out cents) && cents >= 0 && cents <= max;

    /// <summary>The amount for people: <c>1.234,50 €</c> in German, <c>€1,234.50</c> in English (a space that does not break before the sign).</summary>
    public static string Format(long cents, string? language, string currency = "EUR")
    {
        var sign = currency == "EUR" ? "€" : currency;
        var digits = Digits(cents, language, grouped: true);
        var minus = cents < 0 ? "-" : string.Empty;
        return Texts.DomainTexts.IsGerman(language)
            ? $"{minus}{digits}{Nbsp}{sign}"
            : sign.Length > 1 ? $"{minus}{sign}{Nbsp}{digits}" : $"{minus}{sign}{digits}";
    }

    /// <summary>The amount as a person types it, without sign and groups: <c>1234,50</c> in German, <c>1234.50</c> in English.</summary>
    public static string Plain(long cents, string? language) => (cents < 0 ? "-" : string.Empty) + Digits(cents, language, grouped: false);

    private static string Digits(long cents, string? language, bool grouped)
    {
        var german = Texts.DomainTexts.IsGerman(language);
        var value = cents < 0 ? (ulong)(-(cents + 1)) + 1 : (ulong)cents;
        var whole = (value / 100).ToString(CultureInfo.InvariantCulture);
        if (grouped)
        {
            var text = new StringBuilder();
            for (var i = 0; i < whole.Length; i++)
            {
                if (i > 0 && (whole.Length - i) % 3 == 0)
                {
                    text.Append(german ? '.' : ',');
                }

                text.Append(whole[i]);
            }

            whole = text.ToString();
        }

        return whole + (german ? ',' : '.') + (value % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>The text without the sign of the currency, spaces and the grouping marks nobody reads as a decimal one.</summary>
    private static string Strip(string? text)
    {
        var value = (text ?? string.Empty).Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase);
        return new string([.. value.Where(c => !char.IsWhiteSpace(c) && c is not ('€' or '\'' or '’'))]);
    }
}
