namespace TapSale.Domain.Reports;

/// <summary>Days as a person counts them: a day begins at midnight in their time zone, not in that of a server.</summary>
public static class Days
{
    /// <summary>The time zone of an IANA name (<c>Europe/Berlin</c>); UTC when nobody knows it.</summary>
    public static TimeZoneInfo Zone(string? id)
        => !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>The day of a moment.</summary>
    public static DateOnly Of(DateTimeOffset moment, TimeZoneInfo zone) => DateOnly.FromDateTime(Local(moment, zone));

    /// <summary>The date and time of a moment there.</summary>
    public static DateTime Local(DateTimeOffset moment, TimeZoneInfo zone) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(moment, zone).DateTime, DateTimeKind.Unspecified);

    /// <summary>The first moment of a day, in UTC (a zone that skips midnight when its clocks change begins the day with the first time there is).</summary>
    public static DateTimeOffset Start(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(15);
        }

        // a midnight there are two of (the clocks go back over it) begins with the first one: the larger offset
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>The first moment after a day, in UTC.</summary>
    public static DateTimeOffset End(DateOnly day, TimeZoneInfo zone) => Start(day.AddDays(1), zone);
}
