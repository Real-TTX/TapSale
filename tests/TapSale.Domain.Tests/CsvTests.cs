using System.Globalization;
using System.Text.Json.Nodes;
using TapSale.Domain.Reports;

namespace TapSale.Domain.Tests;

/// <summary>REVIEW 15: names ran as formulas in a spreadsheet, and German Excel read <c>3.50</c> as a text.</summary>
public sealed class CsvTests
{
    private static string? ListName(Guid id) => id == Sample.List ? "Sommerfest" : null;

    private static string? ShiftName(Guid id) => id == Sample.Evening.Id ? "Samstag, Abend" : null;

    private static string Write(string language, string zone = "Europe/Berlin", string currency = "EUR")
        => SaleCsv.Write(Sample.Sales, ListName, id => id == Sample.List ? currency : null, ShiftName, Days.Zone(zone), language);

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+49 123", "\"'+49 123\"")]
    [InlineData("-x", "\"'-x\"")]
    [InlineData("@cmd", "\"'@cmd\"")]
    [InlineData("\t=1", "\"'\t=1\"")]
    [InlineData("Bier; \"groß\"", "\"Bier; \"\"groß\"\"\"")]
    [InlineData("a=b", "\"a=b\"")]
    [InlineData(null, "\"\"")]
    public void A_text_never_runs_as_a_formula(string? value, string cell) => Assert.Equal(cell, SaleCsv.Text(value));

    [Fact]
    public void German_amounts_have_a_decimal_comma()
    {
        Assert.Contains(";2;2,50;5,00;EUR;\r\n", Write("de"));
        Assert.Contains(";2;2.50;5.00;EUR;\r\n", Write("en"));
        Assert.Contains("2026-06-21 00:00:00;", Write("de"));
    }

    [Fact]
    public void Every_row_says_its_currency_and_has_its_decimals()
    {
        Assert.Contains(";2;250;500;JPY;\r\n", Write("de", currency: "JPY"));
        Assert.Contains(";2;0.250;0.500;KWD;\r\n", Write("en", currency: "KWD"));
    }

    [Fact]
    public void A_rate_is_a_number_of_percent()
    {
        Assert.Contains(";2;2,50;5,00;EUR;19\r\n", Taxed("de"));
        Assert.Contains(";1;2.50;2.50;EUR;7\r\n", Taxed("en"));
    }

    private static string Taxed(string language) => SaleCsv.Write(ReceiptTests.Sales.Values.Where(s => s.ListId == ReceiptTests.Club.Id), _ => "Sommerfest", _ => "EUR", _ => null, Days.Zone("Europe/Berlin"), language);

    [Fact]
    public void Every_line_of_a_sale_is_a_row_and_the_totals_add_up()
    {
        var rows = Write("en").Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
        Assert.Equal(Sample.Sales.Sum(s => s.Lines.Count), rows.Count);
        Assert.Equal(Sample.Sales.Sum(s => s.TotalCents), rows.Sum(r => (long)(decimal.Parse(r.Split(';')[^3], CultureInfo.InvariantCulture) * 100)));
        Assert.Equal([0xEF, 0xBB, 0xBF], SaleCsv.Bytes("x")[..3]);
    }

    [Fact]
    public void Fixture_csv() => Fixture.Check("csv", new JsonObject
    {
        ["about"] = "The table of sales (TapSale.Domain SaleCsv): \"expect\" is the whole file without its byte order mark (EF BB BF), rows end with CR LF. Texts are in quotes and begin with " +
                    "an apostrophe when a spreadsheet would run them (\"texts\"). Written by TapSale's tests; every port must give the same answers.",
        ["sales"] = Fixture.Array(Sample.Sales, Fixture.Json),
        ["lists"] = new JsonObject { [Sample.List.ToString()] = "Sommerfest" },
        ["currency"] = "EUR, when a case names no other",
        ["shifts"] = new JsonObject { [Sample.Evening.Id.ToString()] = "Samstag, Abend" },
        ["cases"] = new JsonArray(
            new JsonObject { ["language"] = "de", ["timeZone"] = "Europe/Berlin", ["expect"] = Write("de") },
            new JsonObject { ["language"] = "en", ["timeZone"] = "UTC", ["expect"] = Write("en", "UTC") },
            new JsonObject { ["language"] = "de", ["timeZone"] = "Asia/Tokyo", ["currency"] = "JPY", ["expect"] = Write("de", "Asia/Tokyo", "JPY") },
            new JsonObject { ["language"] = "en", ["timeZone"] = "Asia/Kuwait", ["currency"] = "KWD", ["expect"] = Write("en", "Asia/Kuwait", "KWD") }),
        ["taxed"] = new JsonObject
        {
            ["sales"] = Fixture.Array(ReceiptTests.Sales.Values.Where(s => s.ListId == ReceiptTests.Club.Id), Fixture.Json), ["list"] = "Sommerfest", ["timeZone"] = "Europe/Berlin",
            ["de"] = Taxed("de"), ["en"] = Taxed("en"),
        },
        ["texts"] = Fixture.Array(["=1+1", "+49 123", "-x", "@cmd", "\t=1", "\r\n", "Bier; \"groß\"", "a=b", "", "'x"], t => new JsonObject { ["text"] = t, ["cell"] = SaleCsv.Text(t) }),
    });
}
