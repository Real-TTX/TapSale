using System.Text.Json.Nodes;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>REVIEW 6: with the English UI "3,50" was read as 350 €. One parser, comma and point alike, and no guessing.</summary>
public sealed class MoneyTests
{
    private static readonly Currency Euro = Currencies.Of("EUR");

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
        Assert.True(Money.TryParse(text, Euro, out var read));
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
    public void What_is_no_amount_is_refused(string? text) => Assert.False(Money.TryParse(text, Euro, out _));

    [Fact]
    public void A_price_stays_in_its_range()
    {
        Assert.True(Money.TryParse("0", Euro, Limits.MaxPriceCents, out _));
        Assert.False(Money.TryParse("-0,01", Euro, Limits.MaxPriceCents, out _));
        Assert.True(Money.TryParse("999999,99", Euro, Limits.MaxPriceCents, out _));
        Assert.False(Money.TryParse("1000000,00", Euro, Limits.MaxPriceCents, out _));
    }

    [Theory]
    [InlineData(350, "3,50\u00a0€", "€3.50", "3,50", "3.50")]
    [InlineData(0, "0,00\u00a0€", "€0.00", "0,00", "0.00")]
    [InlineData(-200, "-2,00\u00a0€", "-€2.00", "-2,00", "-2.00")]
    [InlineData(123456789, "1.234.567,89\u00a0€", "€1,234,567.89", "1234567,89", "1234567.89")]
    [InlineData(5, "0,05\u00a0€", "€0.05", "0,05", "0.05")]
    public void An_amount_is_written_for_people(long cents, string german, string english, string plainGerman, string plainEnglish)
    {
        Assert.Equal(german, Money.Format(cents, Euro, "de"));
        Assert.Equal(english, Money.Format(cents, Euro, "en"));
        Assert.Equal(plainGerman, Money.Plain(cents, Euro, "de"));
        Assert.Equal(plainEnglish, Money.Plain(cents, Euro, "en"));
        Assert.True(Money.TryParse(Money.Format(cents, Euro, "de"), Euro, out var back));
        Assert.Equal(cents, back);
    }

    [Fact]
    public void The_smallest_number_is_written_too() => Assert.Equal("-92233720368547758.08", Money.Plain(long.MinValue, Euro, "en"));

    [Theory]
    [InlineData("CHF", "3,50", 350)]
    [InlineData("CHF", "CHF 3.50", 350)]
    [InlineData("USD", "$3.50", 350)]
    [InlineData("SEK", "1 234,50 kr", 123450)]
    [InlineData("JPY", "350", 350)]
    [InlineData("JPY", "¥1,234", 1234)] // no decimals: it can only be a thousand
    [InlineData("HUF", "1.234 Ft", 1234)]
    [InlineData("IDR", "Rp 1.250.000", 1250000)]
    [InlineData("KWD", "1.250", 1250)] // three decimals: it can only be a dinar and a quarter
    [InlineData("KWD", "1,5", 1500)]
    [InlineData("KWD", "1,234.567", 1234567)]
    public void An_amount_has_the_decimals_of_its_currency(string code, string text, long cents)
    {
        Assert.True(Money.TryParse(text, Currencies.Of(code), out var read));
        Assert.Equal(cents, read);
    }

    [Theory]
    [InlineData("CHF", "3,50 €")] // another currency is not this one
    [InlineData("EUR", "$3.50")]
    [InlineData("JPY", "3,50")]
    [InlineData("JPY", "1.234,00")]
    [InlineData("KWD", "1.2345")]
    public void What_the_currency_does_not_have_is_refused(string code, string text) => Assert.False(Money.TryParse(text, Currencies.Of(code), out _));

    [Theory]
    [InlineData("CHF", 123450, "1.234,50\u00a0CHF", "CHF\u00a01,234.50")]
    [InlineData("USD", 350, "3,50\u00a0$", "$3.50")]
    [InlineData("JPY", 1234567, "1.234.567\u00a0¥", "¥1,234,567")]
    [InlineData("KWD", 1250, "1,250\u00a0KWD", "KWD\u00a01.250")]
    [InlineData("KWD", -5, "-0,005\u00a0KWD", "-KWD\u00a00.005")]
    [InlineData("HUF", 0, "0\u00a0Ft", "Ft\u00a00")]
    public void An_amount_is_written_in_its_currency(string code, long cents, string german, string english)
    {
        Assert.Equal(german, Money.Format(cents, Currencies.Of(code), "de"));
        Assert.Equal(english, Money.Format(cents, Currencies.Of(code), "en"));
    }

    [Fact]
    public void What_is_written_is_read_again_in_every_currency()
    {
        foreach (var currency in Currencies.All)
        {
            foreach (var cents in (long[])[0, 1, 350, 1000, 123456, Limits.MaxPriceCents, -200])
            {
                foreach (var text in (string[])[Money.Format(cents, currency, "de"), Money.Format(cents, currency, "en"), Money.Plain(cents, currency, "de"), Money.Plain(cents, currency, "en")])
                {
                    Assert.True(Money.TryParse(text, currency, out var back), $"{currency.Code}: {text}");
                    Assert.Equal(cents, back);
                }
            }
        }
    }

    [Fact]
    public void A_note_is_written_without_decimals()
    {
        Assert.Equal("50\u00a0€", Money.FormatWhole(50, Euro, "de"));
        Assert.Equal("€50", Money.FormatWhole(50, Euro, "en"));
        Assert.Equal("10.000\u00a0Ft", Money.FormatWhole(10000, Currencies.Of("HUF"), "de"));
        Assert.Equal("CHF\u00a0100", Money.FormatWhole(100, Currencies.Of("CHF"), "en"));
    }

    private static readonly string[] Texts =
    [
        "3", "3,50", "3.50", "3,5", "3.5", "3,", "3.", ",5", ".5", "0,05", "0", "00", "007,10", "3,50 €", "€3.50", "€ 3,50", "EUR 3.50", "3.50 eur", "1.234,56", "1,234.56",
        "1 234,56", "1\u00a0234,56", "1'234.56", "1’234.56", "1.234.567", "1,234,567", "12.345.678,9", "-2,00", "−2.00", "+2", "- 2", "1.234", "1,234", "3,505", "0.001",
        "1.23.45", "1.2345,00", "1,234,5", "3,50,10", "1.234.56", "--3", "3-", "1e3", "abc", "", " ", "€", ",", "-", "12a", "9999999999999", "99999999999999", "0001234,5",
    ];

    private static readonly long[] Amounts = [0, 5, 50, 99, 100, 350, 1000, 99999, 100000, 123456, 100000000, 123456789, -1, -200, -123456];

    /// <summary>The currencies of the fixture beside the euro: a sign of letters, one that stands for several, no decimals, three of them, and a code nobody knows.</summary>
    private static readonly string[] Others = ["CHF", "USD", "SEK", "JPY", "HUF", "KWD", "QQQ"];

    private static readonly string[] OtherTexts =
    [
        "3", "3,50", "3.50", "3,5", "3,", ",5", "0,05", "1.234", "1,234", "3,505", "0.001", "1.234,56", "1,234.56", "1.234.567", "1,234.567", "1 234", "-2", "1.2345", "0,500",
        "3,50 CHF", "chf 3.50", "$3.50", "3,50 kr", "¥350", "1.234 Ft", "KWD 1.250", "QQQ 3.50", "3,50 €", "999999999999", "9999999999999", "99999999999999", "999999999999999",
        "9999999999999999",
    ];

    private static readonly long[] OtherAmounts = [0, 5, 350, 1000, 123456, 123456789, -1, -123456];

    private static readonly long[] Units = [5, 50, 1000, 10000, 100000];

    [Fact]
    public void Fixture_money() => Fixture.Check("money", new JsonObject
    {
        ["about"] = "Amounts of TapSale (TapSale.Domain Money) in the smallest unit of their currency (currencies.json). \"parse\": a text as a person types it and its cents, null when it is " +
                    "no amount. \"format\": cents for people (\"de\", \"en\": the space beside the sign is U+00A0) and as they are typed (\"plainDe\", \"plainEn\"). \"whole\": a round amount in " +
                    "whole units, as on a note. Written by TapSale's tests; every port must give the same answers.",
        ["parse"] = Fixture.Array(Cases(Texts, OtherTexts), x => new JsonObject { ["currency"] = x.Currency.Code, ["text"] = x.Value, ["cents"] = Money.TryParse(x.Value, x.Currency, out var cents) ? cents : null }),
        ["format"] = Fixture.Array(Cases(Amounts, OtherAmounts), x => new JsonObject
        {
            ["currency"] = x.Currency.Code, ["cents"] = x.Value, ["de"] = Money.Format(x.Value, x.Currency, "de"), ["en"] = Money.Format(x.Value, x.Currency, "en"),
            ["plainDe"] = Money.Plain(x.Value, x.Currency, "de"), ["plainEn"] = Money.Plain(x.Value, x.Currency, "en"),
        }),
        ["whole"] = Fixture.Array(Cases(Units, Units), x => new JsonObject
        {
            ["currency"] = x.Currency.Code, ["units"] = x.Value, ["de"] = Money.FormatWhole(x.Value, x.Currency, "de"), ["en"] = Money.FormatWhole(x.Value, x.Currency, "en"),
        }),
    });

    private static IEnumerable<(Currency Currency, T Value)> Cases<T>(T[] euro, T[] others)
        => euro.Select(v => (Euro, v)).Concat(Others.SelectMany(code => others.Select(v => (Currencies.Of(code), v))));
}
