using System.Text.Json.Nodes;
using TapSale.Domain.Records;
using TapSale.Domain.Reports;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>The tax inside an end price. Without a rate nothing is said about tax, anywhere: a receipt that states one makes whoever charges none owe it.</summary>
public sealed class TaxTests
{
    [Theory]
    [InlineData("19", 1900)]
    [InlineData("19 %", 1900)]
    [InlineData(" 8,1 ", 810)]
    [InlineData("5.5%", 550)]
    [InlineData("7,00", 700)]
    [InlineData("0", 0)]
    [InlineData("100", 10000)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void A_rate_is_read_as_people_type_it(string? text, int? rate)
    {
        Assert.True(TaxRates.TryParse(text, out var read));
        Assert.Equal(rate, read);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("-7")]
    [InlineData("101")]
    [InlineData("8,125")]
    [InlineData("7,")]
    [InlineData(",5")]
    [InlineData("1.900,0")]
    [InlineData("sieben")]
    public void What_is_no_rate_is_refused(string text) => Assert.False(TaxRates.TryParse(text, out _));

    [Theory]
    [InlineData(700, 1900, 112)] // 1.1176…
    [InlineData(350, 700, 23)]
    [InlineData(-350, 700, -23)]
    [InlineData(107, 700, 7)]
    [InlineData(1000, 0, 0)]
    [InlineData(0, 1900, 0)]
    [InlineData(5000, 810, 375)]
    [InlineData(99_999_999_999, 10_000, 50_000_000_000)] // a half goes away from zero
    public void The_tax_inside_a_price(long gross, int rate, long tax) => Assert.Equal(tax, TaxRates.Included(gross, rate));

    [Fact]
    public void Sums_say_nothing_when_nobody_gave_a_rate()
    {
        Assert.Empty(TaxRates.Sums([(null, 500), (null, 200)]));
        var sums = TaxRates.Sums([(700, 350), (null, 200), (1900, 250), (1900, 250), (0, 100)]);
        Assert.Equal([(1900, 500L, 80L, 420L), (700, 350, 23, 327), (0, 100, 0, 100), (null, 200, 0, 200)],
            sums.Select(s => (s.TaxRate, s.GrossCents, s.TaxCents, s.NetCents)));
    }

    [Fact]
    public void Another_rate_is_another_version_and_a_sale_keeps_the_one_it_was_sold_with()
    {
        var version = new ProductVersion { Id = Sample.Id(901), ProductId = Sample.Id(900), Name = "Kaffee", PriceCents = 250, TaxRate = 1900 };
        Assert.True(version.IsSameAs("Kaffee", 250, ProductKind.Product, 1900));
        Assert.False(version.IsSameAs("Kaffee", 250, ProductKind.Product, 700));
        Assert.False(version.IsSameAs("Kaffee", 250, ProductKind.Product, null));
        var computed = SaleRules.Compute(Sample.Input(910, "2026-06-20T10:00:00Z", 500, 500, null, (version, 2)), id => id == version.Id ? version : null, Sample.At("2026-06-20T10:00:00Z"));
        Assert.Equal(1900, computed.Lines[0].TaxRate);
    }

    [Fact]
    public void A_report_takes_cancellations_off_the_tax_too()
    {
        var sales = ReceiptTests.Sales.Values.Where(s => s.ListId == ReceiptTests.Club.Id).ToList();
        var report = Report.Build(sales, [], Days.Zone("Europe/Berlin"));
        Assert.Equal(report.RevenueCents, report.ByTax.Sum(t => t.GrossCents));
        Assert.Empty(Report.Build(Sample.Sales, Sample.Shifts, Days.Zone("Europe/Berlin")).ByTax);
    }

    private static readonly string[] Texts = ["19", "19 %", "8,1", "8.1", "5.5%", "7,00", "0", "0,5", "100", "100,01", "101", "", " ", "%", "-7", "8,125", "7,", ",5", "1.900,0", "sieben", "0019", "019"];

    private static readonly int[] Rates = [0, 50, 260, 550, 700, 810, 1005, 1900, 10000];

    private static readonly (long Cents, int Rate)[] Prices =
        [(0, 1900), (1, 1900), (3, 1900), (350, 700), (-350, 700), (700, 1900), (107, 700), (119, 1900), (5000, 810), (1234, 550), (99999, 260), (1, 10000), (-1, 10000), (99999999999, 1900)];

    [Fact]
    public void Fixture_tax() => Fixture.Check("tax", new JsonObject
    {
        ["about"] = "Tax rates of TapSale (TapSale.Domain TaxRates), hundredths of a percent. \"parse\": a text as a person types it, its rate (null: none) and whether it is one at all. " +
                    "\"format\": a rate for people and as it is typed. \"included\": the tax inside an amount. \"sums\": lines (rate, cents) by rate, the highest first. Written by TapSale's " +
                    "tests; every port must give the same answers.",
        ["parse"] = Fixture.Array(Texts, t => new JsonObject { ["text"] = t, ["ok"] = TaxRates.TryParse(t, out var rate), ["rate"] = rate }),
        ["format"] = Fixture.Array(Rates, r => new JsonObject
        {
            ["rate"] = r, ["de"] = TaxRates.Format(r, "de"), ["en"] = TaxRates.Format(r, "en"), ["plainDe"] = TaxRates.Plain(r, "de"), ["plainEn"] = TaxRates.Plain(r, "en"),
        }),
        ["included"] = Fixture.Array(Prices, p => new JsonObject { ["cents"] = p.Cents, ["rate"] = p.Rate, ["tax"] = TaxRates.Included(p.Cents, p.Rate) }),
        ["sums"] = Fixture.Array<(int? Rate, long Cents)[]>([[(null, 500), (null, 200)], [(700, 350), (null, 200), (1900, 250), (1900, 250), (0, 100)], [(700, 350), (700, -350)]], lines => new JsonObject
        {
            ["lines"] = Fixture.Array(lines, l => new JsonObject { ["rate"] = l.Rate, ["cents"] = l.Cents }),
            ["expect"] = Fixture.Array(TaxRates.Sums(lines), Fixture.Json),
        }),
    });
}
