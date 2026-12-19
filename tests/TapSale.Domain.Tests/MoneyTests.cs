using System.Text.Json.Nodes;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>REVIEW 6: with the English UI "3,50" was read as 350 €. One parser, comma and point alike, and no guessing.</summary>
public sealed class MoneyTests
{
    [Theory]
    [InlineData("3,50", 350)]
    [InlineData("3.50", 350)]
    [InlineData("3", 300)]
    [InlineData("3,5", 350)]
    [InlineData("3,", 300)]
    [InlineData(",5", 50)]
    [InlineData("0,05", 5)]
    [InlineData("3,50 €", 350)]
    [InlineData("€3.50", 350)]
    [InlineData("EUR 3.50", 350)]
    [InlineData("1.234,56", 123456)]
    [InlineData("1,234.56", 123456)]
    [InlineData("1 234,56", 123456)]
    [InlineData("1'234.56", 123456)]
    [InlineData("1.234.567", 123456700)]
    [InlineData("12.345.678,9", 1234567890)]
    [InlineData("-2,00", -200)]
    [InlineData("007,10", 710)]
    public void An_amount_is_read_with_comma_and_point(string text, long cents)
    {
        Assert.True(Money.TryParse(text, out var read));
        Assert.Equal(cents, read);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("abc")]
    [InlineData("€")]
    [InlineData(",")]
    [InlineData("1.234")] // a thousand, or 1.23 and a bit? nobody knows
    [InlineData("1,234")]
    [InlineData("3,505")]
    [InlineData("1.23.45")]
    [InlineData("1.2345,00")]
    [InlineData("1,234,5")]
    [InlineData("3,50,10")]
    [InlineData("--3")]
    [InlineData("3-")]
    [InlineData("1e3")]
    [InlineData("99999999999999999")]
    public void What_is_no_amount_is_refused(string? text) => Assert.False(Money.TryParse(text, out _));

    [Fact]
    public void A_price_stays_in_its_range()
    {
        Assert.True(Money.TryParse("0", Limits.MaxPriceCents, out _));
        Assert.False(Money.TryParse("-0,01", Limits.MaxPriceCents, out _));
        Assert.True(Money.TryParse("999999,99", Limits.MaxPriceCents, out _));
        Assert.False(Money.TryParse("1000000,00", Limits.MaxPriceCents, out _));
    }

    [Theory]
    [InlineData(350, "3,50\u00a0€", "€3.50", "3,50", "3.50")]
    [InlineData(0, "0,00\u00a0€", "€0.00", "0,00", "0.00")]
    [InlineData(-200, "-2,00\u00a0€", "-€2.00", "-2,00", "-2.00")]
    [InlineData(123456789, "1.234.567,89\u00a0€", "€1,234,567.89", "1234567,89", "1234567.89")]
    [InlineData(5, "0,05\u00a0€", "€0.05", "0,05", "0.05")]
    public void An_amount_is_written_for_people(long cents, string german, string english, string plainGerman, string plainEnglish)
    {
        Assert.Equal(german, Money.Format(cents, "de"));
        Assert.Equal(english, Money.Format(cents, "en"));
        Assert.Equal(plainGerman, Money.Plain(cents, "de"));
        Assert.Equal(plainEnglish, Money.Plain(cents, "en"));
        Assert.True(Money.TryParse(Money.Format(cents, "de"), out var back));
        Assert.Equal(cents, back);
    }

    [Fact]
    public void The_smallest_number_is_written_too() => Assert.Equal("-92233720368547758.08", Money.Plain(long.MinValue, "en"));

    private static readonly string[] Texts =
    [
        "3", "3,50", "3.50", "3,5", "3.5", "3,", "3.", ",5", ".5", "0,05", "0", "00", "007,10", "3,50 €", "€3.50", "€ 3,50", "EUR 3.50", "3.50 eur", "1.234,56", "1,234.56",
        "1 234,56", "1\u00a0234,56", "1'234.56", "1’234.56", "1.234.567", "1,234,567", "12.345.678,9", "-2,00", "−2.00", "+2", "- 2", "1.234", "1,234", "3,505", "0.001",
        "1.23.45", "1.2345,00", "1,234,5", "3,50,10", "1.234.56", "--3", "3-", "1e3", "abc", "", " ", "€", ",", "-", "12a", "9999999999999", "99999999999999", "0001234,5",
    ];

    private static readonly long[] Amounts = [0, 5, 50, 99, 100, 350, 1000, 99999, 100000, 123456, 100000000, 123456789, -1, -200, -123456];

    [Fact]
    public void Fixture_money() => Fixture.Check("money", new JsonObject
    {
        ["about"] = "Amounts of TapSale (TapSale.Domain Money), whole cents. \"parse\": a text as a person types it and its cents, null when it is no amount. \"format\": cents for " +
                    "people (\"de\", \"en\": the space before the sign is U+00A0) and as they are typed (\"plainDe\", \"plainEn\"). Written by TapSale's tests; every port must give " +
                    "the same answers.",
        ["parse"] = Fixture.Array(Texts, t => new JsonObject { ["text"] = t, ["cents"] = Money.TryParse(t, out var cents) ? cents : null }),
        ["format"] = Fixture.Array(Amounts, c => new JsonObject
        {
            ["cents"] = c, ["de"] = Money.Format(c, "de"), ["en"] = Money.Format(c, "en"), ["plainDe"] = Money.Plain(c, "de"), ["plainEn"] = Money.Plain(c, "en"),
        }),
    });
}
