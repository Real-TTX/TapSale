using System.Globalization;
using System.Text;

namespace TapSale.Domain.Selling;

/// <summary>
/// Amounts in the smallest unit of their currency ("cents", <see cref="Currency"/>): reading what a person typed and writing it for people. One parser for every place and
/// language, so that <c>3,50</c> and <c>3.50</c> are the same amount everywhere; what could mean two amounts (<c>1.234</c> euros) is not guessed but refused. Nothing here
/// takes a currency for granted: every call names it.
/// </summary>
public static class Money
{
    /// <summary>The space between an amount and its currency sign does not break.</summary>
    private const char Nbsp = '\u00a0';

    /// <summary>
    /// Reads an amount: <c>3</c>, <c>3,5</c>, <c>3.50</c>, <c>3,50 €</c>, <c>€ 3.50</c>, <c>1.234,56</c>, <c>1,234.56</c>, <c>1 234,56</c>, <c>-2,00</c>. The last of two
    /// different separators is the decimal one; the same separator more than once groups thousands (which never begin with a nought); a single one is the decimal one when at most as many digits stand behind
    /// it as the currency has. A single separator with three digits behind it groups thousands in a currency without decimals (<c>1.234 ¥</c>), is the decimal one in a
    /// currency with three of them, and could mean both in one with two: false, as for everything else that is no amount, the sign of another currency too.
    /// </summary>
    public static bool TryParse(string? text, Currency currency, out long cents)
    {
        ArgumentNullException.ThrowIfNull(currency);
        cents = 0;
        var value = Strip(text, currency);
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
            var only = points == 1 ? '.' : ',';
            if (currency.Digits == 0 && value.Length - value.IndexOf(only) == 4)
            {
                group = only;
            }
            else
            {
                mark = only;
            }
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
            if (part.Length > currency.Digits)
            {
                return false;
            }
        }

        if (group is { } g)
        {
            var groups = whole.Split(g);
            if (groups[0].Length is 0 or > 3 || groups[0][0] == '0' || groups.Skip(1).Any(x => x.Length != 3))
            {
                return false;
            }

            whole = string.Concat(groups);
        }

        whole = whole.TrimStart('0');
        if (whole.Length > MostDigits - currency.Digits)
        {
            return false;
        }

        cents = (whole.Length == 0 ? 0 : long.Parse(whole, NumberStyles.None, CultureInfo.InvariantCulture)) * currency.Unit;
        cents += part.Length == 0 ? 0 : int.Parse(part.PadRight(currency.Digits, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
        cents = negative ? -cents : cents;
        return true;
    }

    /// <summary>An amount has at most this many digits with its decimals: a script in the browser still counts them exactly.</summary>
    private const int MostDigits = 15;

    /// <summary>Reads an amount that is not negative and at most <paramref name="max"/>.</summary>
    public static bool TryParse(string? text, Currency currency, long max, out long cents) => TryParse(text, currency, out cents) && cents >= 0 && cents <= max;

    /// <summary>
    /// The amount for people: <c>1.234,50 €</c> in German, <c>€1,234.50</c> in English, <c>CHF 1,234.50</c> there for a sign of several letters (the space does not break).
    /// </summary>
    public static string Format(long cents, Currency currency, string? language)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return Signed(cents < 0, Digits(cents, currency, language, grouped: true), currency, language);
    }

    /// <summary>A round amount in whole units, as on a note: <c>50 €</c>, <c>€50</c>, <c>10.000 Ft</c>.</summary>
    public static string FormatWhole(long units, Currency currency, string? language)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return Signed(units < 0, Grouped(Magnitude(units), language), currency, language);
    }

    /// <summary>The amount as a person types it, without sign and groups: <c>1234,50</c> in German, <c>1234.50</c> in English.</summary>
    public static string Plain(long cents, Currency currency, string? language)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return (cents < 0 ? "-" : string.Empty) + Digits(cents, currency, language, grouped: false);
    }

    private static string Signed(bool negative, string digits, Currency currency, string? language)
    {
        var minus = negative ? "-" : string.Empty;
        return Texts.DomainTexts.IsGerman(language)
            ? $"{minus}{digits}{Nbsp}{currency.Sign}"
            : currency.Sign.Length > 1 ? $"{minus}{currency.Sign}{Nbsp}{digits}" : $"{minus}{currency.Sign}{digits}";
    }

    private static ulong Magnitude(long value) => value < 0 ? (ulong)(-(value + 1)) + 1 : (ulong)value;

    private static string Digits(long cents, Currency currency, string? language, bool grouped)
    {
        var value = Magnitude(cents);
        var unit = (ulong)currency.Unit;
        var whole = grouped ? Grouped(value / unit, language) : (value / unit).ToString(CultureInfo.InvariantCulture);
        return currency.Digits == 0
            ? whole
            : whole + (Texts.DomainTexts.IsGerman(language) ? ',' : '.') + (value % unit).ToString(CultureInfo.InvariantCulture).PadLeft(currency.Digits, '0');
    }

    private static string Grouped(ulong value, string? language)
    {
        var whole = value.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder();
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0)
            {
                text.Append(Texts.DomainTexts.IsGerman(language) ? '.' : ',');
            }

            text.Append(whole[i]);
        }

        return text.ToString();
    }

    /// <summary>The text without the code and the sign of its currency, spaces and the grouping marks nobody reads as a decimal one.</summary>
    private static string Strip(string? text, Currency currency)
        => new string([.. (text ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c is not ('\'' or '’'))])
            .Replace(currency.Code, string.Empty, StringComparison.OrdinalIgnoreCase).Replace(currency.Sign, string.Empty, StringComparison.OrdinalIgnoreCase);
}
