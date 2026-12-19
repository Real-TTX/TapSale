using System.Globalization;
using TapSale.Domain.Texts;

namespace TapSale.Domain.Selling;

/// <summary>
/// The tax inside an end price, in hundredths of a percent: <c>1900</c> is 19 %, <c>810</c> is 8.1 %, <c>0</c> is "0 %". No rate at all (null) is something else: then nothing
/// is said about tax, on no receipt and in no report. That is how every product begins – whoever does not charge tax (in Germany § 19 UStG) owes it as soon as a receipt
/// states a rate (§ 14c UStG, BFH XI R 41/12).
/// </summary>
public static class TaxRates
{
    /// <summary>What a client sends for "no rate": a field that is left out says nothing (an app from before) and changes nothing.</summary>
    public const int None = -1;

    /// <summary>100 %.</summary>
    public const int Max = 10_000;

    /// <summary>Whether a rate can be kept, or is <see cref="None"/>.</summary>
    public static bool IsValid(int rate) => rate is >= None and <= Max;

    /// <summary>The rate as it is kept: null for <see cref="None"/>.</summary>
    public static int? Clean(int rate) => rate == None ? null : rate;

    /// <summary>
    /// Reads a rate as a person types it: <c>19</c>, <c>19 %</c>, <c>8,1</c>, <c>5.5%</c>, with at most two decimals; nothing typed is no rate. False when it is none.
    /// </summary>
    public static bool TryParse(string? text, out int? rate)
    {
        rate = null;
        var value = new string([.. (text ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '%')]);
        if (value.Length == 0)
        {
            return string.IsNullOrWhiteSpace(text);
        }

        var at = value.IndexOfAny(['.', ',']);
        var whole = at < 0 ? value : value[..at];
        var part = at < 0 ? string.Empty : value[(at + 1)..];
        if (whole.Length is 0 or > 3 || part.Length > 2 || (at >= 0 && part.Length == 0) || !whole.All(char.IsAsciiDigit) || !part.All(char.IsAsciiDigit))
        {
            return false;
        }

        var read = (int.Parse(whole, CultureInfo.InvariantCulture) * 100) + (part.Length == 0 ? 0 : int.Parse(part.PadRight(2, '0'), CultureInfo.InvariantCulture));
        if (read > Max)
        {
            return false;
        }

        rate = read;
        return true;
    }

    /// <summary>The rate as a person types it: <c>19</c>, <c>8,1</c> in German, <c>8.1</c> in English.</summary>
    public static string Plain(int rate, string? language)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        var part = (rate % 100).ToString("00", CultureInfo.InvariantCulture).TrimEnd('0');
        return (rate / 100).ToString(CultureInfo.InvariantCulture) + (part.Length == 0 ? string.Empty : (DomainTexts.IsGerman(language) ? "," : ".") + part);
    }

    /// <summary>The rate for people: <c>19 %</c> in German (the space does not break), <c>19%</c> in English.</summary>
    public static string Format(int rate, string? language) => Plain(rate, language) + (DomainTexts.IsGerman(language) ? "\u00a0%" : "%");

    /// <summary>The tax inside an amount with tax, rounded half away from zero: 19 % inside 7.00 is 1.12.</summary>
    public static long Included(long cents, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        var divisor = 10_000L + rate;
        var twice = checked(Math.Abs(cents) * rate * 2);
        var tax = (twice + divisor) / (divisor * 2);
        return cents < 0 ? -tax : tax;
    }

    /// <summary>
    /// What these lines come to by rate, the highest first and what has none at the end. Empty when no line has a rate: then nobody asked about tax. The tax is computed from
    /// the sum of a rate, not added up from rounded lines.
    /// </summary>
    public static List<TaxSum> Sums(IEnumerable<(int? Rate, long Cents)> lines)
    {
        var sums = lines.GroupBy(l => l.Rate).Select(g => TaxSum.Of(g.Key, g.Sum(l => l.Cents))).OrderByDescending(s => s.TaxRate ?? -1).ToList();
        return sums.Exists(s => s.TaxRate is not null) ? sums : [];
    }
}

/// <summary>What was sold at one rate: with tax, the tax inside it, and without.</summary>
public sealed record TaxSum
{
    /// <summary>Null: products without a rate; nothing is said about their tax.</summary>
    public int? TaxRate { get; set; }

    public long GrossCents { get; set; }

    public long TaxCents { get; set; }

    public long NetCents { get; set; }

    internal static TaxSum Of(int? rate, long gross)
    {
        var tax = rate is { } r ? TaxRates.Included(gross, r) : 0;
        return new TaxSum { TaxRate = rate, GrossCents = gross, TaxCents = tax, NetCents = gross - tax };
    }
}
