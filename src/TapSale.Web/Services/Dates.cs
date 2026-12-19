using System.Globalization;
using TapSale.Domain.Reports;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>Dates as a person reads them, in the language of the interface and in their time zone.</summary>
public static class Dates
{
    private static readonly string[] WeekdaysDe = ["So.", "Mo.", "Di.", "Mi.", "Do.", "Fr.", "Sa."];
    private static readonly string[] WeekdaysEn = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static bool IsZone(string? id) => !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public static DateOnly Today(string? zone) => Days.Of(DateTimeOffset.UtcNow, Days.Zone(zone));

    private static DateTime Local(DateTimeOffset moment, string? zone) => Days.Local(moment, Days.Zone(zone));

    /// <summary>A moment in the zone of the person: "19.10.2026 14:05" / "19/10/2026 14:05".</summary>
    public static string Stamp(DateTimeOffset? moment, string? zone)
        => moment is null ? string.Empty : Local(moment.Value, zone).ToString(Languages.IsGerman ? "dd.MM.yyyy HH:mm" : "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string Stamp(DateTime? utc, string? zone) => utc is null ? string.Empty : Stamp(Mapping.Moment(utc.Value), zone);

    public static string Time(DateTimeOffset moment, string? zone) => Local(moment, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Sa. 20.06.2026" / "Sat 20/06/2026".</summary>
    public static string Day(DateOnly date) => Languages.IsGerman
        ? $"{WeekdaysDe[(int)date.DayOfWeek]} {date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}"
        : $"{WeekdaysEn[(int)date.DayOfWeek]} {date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? ParseIso(string? text) => DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>The time zones a person can choose (the IANA ids of the system).</summary>
    public static IReadOnlyList<string> ZoneIds { get; } = [.. TimeZoneInfo.GetSystemTimeZones()
        .Select(z => z.Id).Where(id => id.Contains('/', StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
}
