using System.Text.Json.Nodes;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>The currencies a list can have: what every app and the server must agree on, because the amounts kept mean nothing without it.</summary>
public sealed class CurrencyTests
{
    [Fact]
    public void Every_currency_is_whole()
    {
        Assert.Equal(Currencies.All.OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => c.Code), Currencies.All.Select(c => c.Code));
        Assert.Distinct(Currencies.All.Select(c => c.Code));
        foreach (var c in Currencies.All)
        {
            Assert.Matches("^[A-Z]{3}$", c.Code);
            Assert.Contains(c.Digits, (int[])[0, 2, 3]);
            Assert.DoesNotMatch(@"[0-9.,'’\s+-]", c.Sign); // what is read as part of a number is no sign
            Assert.InRange(c.Sign.Length, 1, 4);
            Assert.False(string.IsNullOrWhiteSpace(c.German) || string.IsNullOrWhiteSpace(c.English), c.Code);
            Assert.Equal(4, c.Notes.Count);
            Assert.Equal(c.Notes.Distinct().Order(), c.Notes);
            Assert.All(c.Notes, n => Assert.InRange(n * c.Unit, 1, Limits.MaxPriceCents));
            Assert.Matches("^[A-Z]{2}( [A-Z]{2})*$", c.Regions);
        }
    }

    /// <summary>The decimals of a code never change: every amount kept would be another one. Whoever changes this test changes what people have taken.</summary>
    [Fact]
    public void The_decimals_stay_as_they_are()
    {
        Assert.Equal("AFN ALL AMD BIF CDF CLP COP CRC DJF GNF GYD HUF IDR IQD ISK JPY KHR KMF KRW KZT LAK LBP MGA MMK MNT PKR PYG RSD RWF SOS TWD TZS UGX UZS VND VUV XAF XOF XPF YER",
            string.Join(' ', Currencies.All.Where(c => c.Digits == 0).Select(c => c.Code)));
        Assert.Equal("BHD JOD KWD LYD OMR TND", string.Join(' ', Currencies.All.Where(c => c.Digits == 3).Select(c => c.Code)));
    }

    [Theory]
    [InlineData("DE", "EUR")]
    [InlineData("BG", "EUR")]
    [InlineData("ch", "CHF")]
    [InlineData("LI", "CHF")]
    [InlineData("US", "USD")]
    [InlineData("GB", "GBP")]
    [InlineData("JP", "JPY")]
    [InlineData("GL", "DKK")]
    public void A_region_has_a_currency(string region, string code) => Assert.Equal(code, Currencies.OfRegion(region)?.Code);

    [Fact]
    public void What_nobody_knows_is_said()
    {
        Assert.Null(Currencies.OfRegion("ZZ"));
        Assert.Null(Currencies.OfRegion(null));
        Assert.Null(Currencies.Find("eur"));
        Assert.Null(Currencies.Find("QQQ"));
        Assert.Equal("EUR", Currencies.Of(null).Code);
        Assert.Equal("EUR", Currencies.Of(" ").Code);
        Assert.Equal(("QQQ", 2, "QQQ"), (Currencies.Of("QQQ").Code, Currencies.Of("QQQ").Digits, Currencies.Of("QQQ").Sign));
    }

    [Fact]
    public void A_list_changes_its_currency_only_before_anything_was_sold()
    {
        Currency euro = Currencies.Of("EUR"), franc = Currencies.Of("CHF"), yen = Currencies.Of("JPY");
        Assert.True(Currencies.CanChange(euro, franc, hasSalesOrShifts: false, hasProducts: true));
        Assert.True(Currencies.CanChange(euro, yen, hasSalesOrShifts: false, hasProducts: false));
        Assert.False(Currencies.CanChange(euro, yen, hasSalesOrShifts: false, hasProducts: true));
        Assert.False(Currencies.CanChange(euro, franc, hasSalesOrShifts: true, hasProducts: true));
        Assert.True(Currencies.CanChange(euro, euro, hasSalesOrShifts: true, hasProducts: true));
    }

    [Fact]
    public void Fixture_currencies() => Fixture.Check("currencies", new JsonObject
    {
        ["about"] = "The currencies of TapSale (TapSale.Domain Currencies): ISO 4217, the decimals of an amount (they never change for a code), the sign, the names, four amounts " +
                    "in whole units to take cash with one tap, the regions (ISO 3166). Written by TapSale's tests; a port carries the same table.",
        ["currencies"] = Fixture.Array(Currencies.All, c => new JsonObject
        {
            ["code"] = c.Code, ["digits"] = c.Digits, ["sign"] = c.Sign, ["de"] = c.German, ["en"] = c.English, ["notes"] = new JsonArray([.. c.Notes.Select(n => (JsonNode)n)]),
            ["regions"] = c.Regions,
        }),
    });
}
