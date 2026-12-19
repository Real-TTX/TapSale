using System.Globalization;
using System.Text.Json.Nodes;
using TapSale.Domain.Records;
using TapSale.Domain.Reports;

namespace TapSale.Domain.Tests;

/// <summary>REVIEW 10: the container ran in UTC, so sales after midnight fell into the wrong day. A report is made in the time zone of the person.</summary>
public sealed class ReportTests
{
    private static readonly TimeZoneInfo Berlin = Days.Zone("Europe/Berlin");

    private static readonly ReportFilter Saturday = new() { From = Day("2026-06-20"), To = Day("2026-06-20") };

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public void A_day_begins_at_midnight_of_the_person()
    {
        var saturday = Report.Build(Sample.Sales, Sample.Shifts, Berlin, Saturday);
        Assert.Equal(850 + 450 - 450 + 300 - 200, saturday.RevenueCents); // the sausages of 00:00 are Sunday's
        Assert.Equal(4, saturday.SaleCount);
        Assert.Equal(1, saturday.CancellationCount);

        var inUtc = Report.Build(Sample.Sales, Sample.Shifts, TimeZoneInfo.Utc, Saturday);
        Assert.Equal(saturday.RevenueCents + 700, inUtc.RevenueCents);
    }

    [Fact]
    public void The_rows_add_up_to_the_whole()
    {
        var report = Report.Build(Sample.Sales, Sample.Shifts, Berlin);
        Assert.Equal(Sample.Sales.Sum(s => s.TotalCents), report.RevenueCents);
        Assert.Equal(report.RevenueCents, report.ByProduct.Sum(p => p.RevenueCents));
        Assert.Equal(report.RevenueCents, report.ByDay.Sum(d => d.RevenueCents));
        Assert.Equal(report.RevenueCents, report.BySeller.Sum(s => s.RevenueCents));
        Assert.Equal(report.SaleCount, report.ByDay.Sum(d => d.SaleCount));
        Assert.Equal(6, report.SaleCount);
        Assert.Equal(2, report.CancellationCount);

        var cola = report.ByProduct.Single(p => p.ProductId == Sample.Cola.ProductId);
        Assert.Equal(1, cola.Quantity); // three at the old price, all cancelled, and one at the new
        Assert.Equal(300, cola.RevenueCents);
    }

    [Fact]
    public void A_shift_counts_with_all_of_its_sales()
    {
        // the shift began on Saturday; its sales after midnight belong to its drawer
        var saturday = Report.Build(Sample.Sales, Sample.Shifts, Berlin, Saturday);
        var evening = saturday.ByShift.Single(s => s.ShiftId == Sample.Evening.Id);
        Assert.Equal(11650, evening.ExpectedCents);
        Assert.Equal(-450, evening.DifferenceCents);
        Assert.Equal([Sample.BensShift.Id, Sample.Evening.Id], saturday.ByShift.Select(s => s.ShiftId));
        Assert.Equal(0, saturday.ByShift[0].RevenueCents);
        Assert.Null(saturday.ByShift[0].DifferenceCents);
    }

    [Theory]
    [InlineData("2026-03-29", "2026-03-28T23:00:00.000Z", "2026-03-29T22:00:00.000Z")] // 23 hours
    [InlineData("2026-10-25", "2026-10-24T22:00:00.000Z", "2026-10-25T23:00:00.000Z")] // 25 hours
    [InlineData("2026-12-19", "2026-12-18T23:00:00.000Z", "2026-12-19T23:00:00.000Z")]
    public void The_days_the_clocks_change_have_23_and_25_hours(string day, string start, string end)
    {
        Assert.Equal(start, Moments.Write(Days.Start(Day(day), Berlin)));
        Assert.Equal(end, Moments.Write(Days.End(Day(day), Berlin)));
    }

    private static readonly (string Name, string Zone, ReportFilter Filter)[] Cases =
    [
        ("everything in Berlin", "Europe/Berlin", new ReportFilter()),
        ("Saturday in Berlin: the sale of 00:00 is Sunday's", "Europe/Berlin", Saturday),
        ("Saturday in UTC", "UTC", Saturday),
        ("from Sunday on", "Europe/Berlin", new ReportFilter { From = Day("2026-06-21") }),
        ("until Saturday", "Europe/Berlin", new ReportFilter { To = Day("2026-06-20") }),
        ("only Ben", "Europe/Berlin", new ReportFilter { SellerId = "12" }),
        ("one shift", "Europe/Berlin", new ReportFilter { ShiftId = Sample.Evening.Id }),
        ("another list: nothing", "Europe/Berlin", new ReportFilter { ListId = Sample.Id(2) }),
        ("in New York the evening is the afternoon", "America/New_York", Saturday),
    ];

    private static readonly (string Zone, string Day)[] DayCases =
    [
        ("Europe/Berlin", "2026-03-29"), ("Europe/Berlin", "2026-03-30"), ("Europe/Berlin", "2026-10-25"), ("Europe/Berlin", "2026-10-26"), ("Europe/Berlin", "2026-12-19"),
        ("UTC", "2026-12-19"), ("America/New_York", "2026-03-08"), ("Asia/Kolkata", "2026-12-19"), ("Nobody/Knows", "2026-12-19"),
    ];

    [Fact]
    public void Fixture_reports() => Fixture.Check("reports", new JsonObject
    {
        ["about"] = "The reports of TapSale (TapSale.Domain Report): the same sales and shifts through several filters and time zones. A cancellation counts where it happened; a shift is " +
                    "listed by the day it was opened and counts with all of its sales; the products and sellers are ordered by revenue, then name (by code unit), then id. \"days\": the " +
                    "first moment of a day and of the next one in a zone (a zone nobody knows is UTC). Written by TapSale's tests; every port must give the same answers.",
        ["sales"] = Fixture.Array(Sample.Sales, Fixture.Json),
        ["shifts"] = Fixture.Array(Sample.Shifts, Fixture.Json),
        ["cases"] = Fixture.Array(Cases, c => new JsonObject
        {
            ["name"] = c.Name, ["timeZone"] = c.Zone, ["filter"] = FilterOf(c.Filter), ["expect"] = Fixture.Json(Report.Build(Sample.Sales, Sample.Shifts, Days.Zone(c.Zone), c.Filter)),
        }),
        ["days"] = Fixture.Array(DayCases, c => new JsonObject
        {
            ["timeZone"] = c.Zone, ["day"] = c.Day, ["start"] = Moments.Write(Days.Start(Day(c.Day), Days.Zone(c.Zone))), ["end"] = Moments.Write(Days.End(Day(c.Day), Days.Zone(c.Zone))),
        }),
    });

    private static JsonObject FilterOf(ReportFilter filter)
    {
        var json = new JsonObject();
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                json[name] = value;
            }
        }

        Add("from", filter.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("to", filter.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("listId", filter.ListId?.ToString());
        Add("shiftId", filter.ShiftId?.ToString());
        Add("sellerId", filter.SellerId);
        return json;
    }
}
