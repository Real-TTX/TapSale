using TapSale.Localization;

namespace TapSale.Services;

/// <summary>The time a history or a report looks at: the days of the address, and the ways to choose others (<c>_TapSalePeriod</c>).</summary>
public sealed record Period(string Page, DateOnly? From, DateOnly? To, DateOnly Today, IReadOnlyDictionary<string, string?> Keep)
{
    /// <summary>The usual choices; the one in effect is marked.</summary>
    public IEnumerable<(string Label, DateOnly? From, DateOnly? To, bool Active)> Choices()
    {
        (string, DateOnly?, DateOnly?)[] all =
        [
            ("Reports.Today", Today, Today), ("Reports.Yesterday", Today.AddDays(-1), Today.AddDays(-1)), ("Reports.Week", Today.AddDays(-6), Today), ("Reports.Month", Today.AddDays(-29), Today),
            ("Reports.All", null, null),
        ];
        return all.Select(c => (Text.T(c.Item1), c.Item2, c.Item3, From == c.Item2 && To == c.Item3));
    }

    /// <summary>The query of the page with other days; everything else it shows stays.</summary>
    public Dictionary<string, string?> Query(DateOnly? from, DateOnly? to)
    {
        var query = Keep.Where(k => !string.IsNullOrEmpty(k.Value)).ToDictionary(k => k.Key, k => k.Value);
        if (from is { } f)
        {
            query["from"] = Dates.Iso(f);
        }

        if (to is { } t)
        {
            query["to"] = Dates.Iso(t);
        }

        return query;
    }
}
