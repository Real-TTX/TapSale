using System.Text;
using System.Text.Json.Nodes;
using TapSale.Domain.Records;
using TapSale.Domain.Reports;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>The receipt: the same rows in every app, on paper of any width.</summary>
public sealed class ReceiptTests
{
    internal static readonly SaleList Club = new()
    {
        Id = Sample.Id(701), Name = "Sommerfest", Currency = "EUR", ReceiptHeader = "TSV Musterstadt e. V.\nAm Sportplatz 1\n12345 Musterstadt\nSt.-Nr. 12/345/67890", ReceiptFooter = "Danke für deinen Besuch!",
    };

    /// <summary>A list with a security device (TSE).</summary>
    internal static readonly SaleList Shop = new()
    {
        Id = Sample.Id(703), Name = "Vereinsheim", Currency = "EUR", ReceiptHeader = "Musikverein Harmonie e. V.\nBar am Sportplatz", ReceiptFooter = "Bis bald!",
        Fiscal = new FiscalSeller { Name = "Musikverein Harmonie e. V.", Street = "Am Festplatz 1", PostalCode = "12345", City = "Musterstadt", TaxNumber = "12/345/67890", ExemptNote = "Steuerfrei nach § 19 UStG" },
    };

    internal static readonly SaleList Plain = new() { Id = Sample.Id(702), Name = "Flohmarkt der Grundschule am Rosengarten", Currency = "JPY" };

    private static SaleLine Line(string name, long price, int quantity, int? rate = null, ProductKind kind = ProductKind.Product) => new()
    {
        ProductId = Sample.Id(710), VersionId = Sample.Id(711), Name = name, Kind = kind, PriceCents = price, Quantity = quantity, TaxRate = rate, TotalCents = SaleRules.LineTotal(kind, price, quantity),
    };

    private static Sale Make(int id, SaleList list, long? given, params SaleLine[] lines)
    {
        var total = lines.Sum(l => l.TotalCents);
        return new Sale
        {
            Id = Guid.Parse($"1a2b3c4d-0000-4000-8000-{id:D12}"), ListId = list.Id, Seller = Sample.Anna, Device = "Kasse 1", SoldAt = Sample.At("2026-06-20T22:05:00Z"), TotalCents = total,
            TenderedCents = given, ChangeCents = given - total, Lines = [.. lines],
        };
    }

    private static readonly Sale Taxed = Make(1, Club, 5000, Line("Cola 0,5 l", 250, 2, 1900), Line("Bratwurst im Brötchen mit Senf und Röstzwiebeln", 350, 1, 700), Line("Becherpfand", 200, 2, 1900, ProductKind.DepositCharge));

    internal static readonly Dictionary<string, Sale> Sales = new()
    {
        ["two rates"] = Taxed,
        ["cancelled"] = SaleRules.Cancel(Taxed, Guid.Parse("5e6f7a8b-0000-4000-8000-000000000002"), Sample.Ben, string.Empty, null, Sample.At("2026-06-20T22:30:00Z")),
        ["one without a rate"] = Make(3, Club, 1000, Line("Kaffee", 250, 1, 700), Line("Los", 100, 3)),
        ["nothing about tax"] = Make(4, Plain, 1000, Line("Tee", 350, 1), Line("Superkalifragilistigexpialigetisches_Überraschungspaket", 100, 12)),
        ["paid out"] = Make(5, Club, null, Line("Becher zurück", 200, 4, 1900, ProductKind.DepositReturn)),
    };

    private static FiscalStamp Signed(string processData, bool isTest = false) => new()
    {
        Till = "TAPSALE-1A2B3C4D5E6F", Number = 42, Device = new string('a', 60) + "0123", Transaction = 13, Counter = 44131, Start = Sample.At("2026-06-20T22:04:10Z"), End = Sample.At("2026-06-20T22:05:01Z"),
        Signature = "K8zsZ6NjsBzo/Yd3Hba84aH3oT+c4Og5VcfJ7s6Dxz7UmAwtcKmzW16OkS/lm8pDE/37JHoRlYofUTLNF+9bYw==", IsTest = isTest,
        Code = FiscalRules.Code("TAPSALE-1A2B3C4D5E6F", processData, 13, 44131, Sample.At("2026-06-20T22:04:10Z"), Sample.At("2026-06-20T22:05:01Z"), "ecdsa-plain-SHA256", "unixTime",
            "K8zsZ6NjsBzo/Yd3Hba84aH3oT+c4Og5VcfJ7s6Dxz7UmAwtcKmzW16OkS/lm8pDE/37JHoRlYofUTLNF+9bYw==", "BBXNYQErM4d9sk9Iy+0T6A4sdTocijml5X78Gq/At2uXTcs/3bZNNpyuHd+dpmY59yLh0xZcr9osHhkDAxsQumg="),
    };

    static ReceiptTests()
    {
        Sales["signed"] = Make(6, Shop, 2000, Line("Cola 0,5 l", 250, 2, 1900), Line("Bratwurst", 350, 1, 700)) with { Fiscal = Signed("Beleg^5.00_3.50_0.00_0.00_0.00^8.50:Bar") };
        Sales["signed, free of tax, a test"] = Make(7, Shop, null, Line("Kaffee", 150, 2)) with { Fiscal = Signed("Beleg^0.00_0.00_0.00_0.00_3.00^3.00:Bar", isTest: true) };
        Sales["device not reached"] = Make(8, Shop, 500, Line("Kaffee", 150, 2)) with { Fiscal = new FiscalStamp { Till = "TAPSALE-1A2B3C4D5E6F", Error = "Keine Verbindung zur TSE" } };
    }

    private static SaleList ListOf(Sale sale) => sale.ListId == Club.Id ? Club : sale.ListId == Shop.Id ? Shop : Plain;

    private static List<ReceiptRow> Rows(string sale, string language = "de") => Receipt.Rows(Sales[sale], ListOf(Sales[sale]), Days.Zone("Europe/Berlin"), language);

    [Fact]
    public void It_says_who_what_when_and_the_tax_inside()
    {
        var rows = Rows("two rates");
        Assert.Equal(new ReceiptRow(ReceiptRowKind.Center, "TSV Musterstadt e. V.", Strong: true), rows[0]);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Beleg 1A2B3C4D", "21.06.2026 00:05"), rows); // in the zone of the person
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "  2 × 2,50\u00a0€", "5,00\u00a0€ A"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Summe", "12,50\u00a0€", Strong: true), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "   19\u00a0% MwSt.", "1,44\u00a0€"), rows); // inside 9.00
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "B Netto", "3,27\u00a0€"), rows);
        Assert.Equal("Ohne TSE, kein Kassenbeleg nach § 146a AO.", rows[^1].Left);
    }

    [Fact]
    public void With_a_security_device_it_says_what_the_law_asks_for()
    {
        var rows = Rows("signed");
        Assert.Equal(["Musikverein Harmonie e. V.", "Am Festplatz 1", "12345 Musterstadt", "St.-Nr. 12/345/67890", "Bar am Sportplatz", "Vereinsheim"], rows.TakeWhile(r => r.Kind == ReceiptRowKind.Center).Select(r => r.Left));
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Beginn", "2026-06-20T22:04:10Z"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Ende", "2026-06-20T22:05:01Z"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Kasse", "TAPSALE-1A2B3C4D5E6F"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Belegnummer", "42"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "TSE-Transaktion", "13"), rows);
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Signaturzähler", "44131"), rows);
        Assert.StartsWith("V0;TAPSALE-1A2B3C4D5E6F;Kassenbeleg-V1;Beleg^5.00_3.50_0.00_0.00_0.00^8.50:Bar;13;44131;2026-06-20T22:04:10.000Z;", Assert.Single(rows, r => r.Kind == ReceiptRowKind.Code).Left);
        Assert.DoesNotContain(rows, r => r.Left.Contains("Ohne TSE", StringComparison.Ordinal) || r.Left.Contains("§ 19", StringComparison.Ordinal));
        Assert.DoesNotContain("V0;", Receipt.Print(rows, 42) + Receipt.Share(rows), StringComparison.Ordinal);
        var test = Rows("signed, free of tax, a test");
        Assert.Contains(test, r => r.Left == "Steuerfrei nach § 19 UStG");
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Pair, "Bar", "3,00\u00a0€"), test);
        Assert.StartsWith("TESTBETRIEB", test[^1].Left);
    }

    [Fact]
    public void Without_an_answer_of_the_device_it_says_so()
    {
        var rows = Rows("device not reached");
        Assert.Contains(new ReceiptRow(ReceiptRowKind.Center, "TSE ausgefallen", Strong: true), rows);
        Assert.Contains(rows, r => r.Left == "Keine Verbindung zur TSE");
        Assert.Contains(rows, r => r.Right == "TAPSALE-1A2B3C4D5E6F");
        Assert.DoesNotContain(rows, r => r.Kind == ReceiptRowKind.Code || r.Left.StartsWith("TSE-Transaktion", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_rate_there_is_not_a_word_about_tax()
    {
        foreach (var language in (string[])["de", "en"])
        {
            Assert.DoesNotContain(Rows("nothing about tax", language), r => (r.Left + r.Right).Contains("MwSt", StringComparison.Ordinal) || (r.Left + r.Right).Contains("VAT", StringComparison.Ordinal)
                                                                           || (r.Left + r.Right).Contains("Net", StringComparison.Ordinal) || (r.Left + r.Right).Contains('%'));
        }
    }

    [Theory]
    [InlineData(Receipt.NarrowColumns)]
    [InlineData(Receipt.WideColumns)]
    [InlineData(48)]
    public void No_line_is_wider_than_the_paper_and_no_amount_is_lost(int columns)
    {
        foreach (var name in Sales.Keys)
        {
            var rows = Rows(name);
            var paper = Receipt.Print(rows, columns);
            Assert.All(paper.Split('\n'), l => Assert.True(l.EnumerateRunes().Count() <= columns, $"{columns}: {l}"));
            Assert.All(rows.Where(r => r.Right is not null), r => Assert.Contains(r.Right!.Replace('\u00a0', ' '), paper, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_text_of_a_receipt_has_no_empty_edges() => Assert.Equal(["a", "", "b"], Limits.Lines("\r\n  a \r\n\r\nb\t\n\n"));

    [Fact]
    public void Fixture_receipts() => Fixture.Check("receipts", new JsonObject
    {
        ["about"] = "Receipts of TapSale (TapSale.Domain Receipt): \"rows\" (kind, left, right, strong) of a sale of a list, in the time zone Europe/Berlin; \"print32\" and \"print42\" on paper of so " +
                    "many columns; \"share\" as a text to pass on. Written by TapSale's tests; every port must give the same answers.",
        ["timeZone"] = "Europe/Berlin",
        ["lists"] = new JsonArray(Fixture.Json(Club), Fixture.Json(Plain), Fixture.Json(Shop)),
        ["cases"] = Fixture.Array(Sales.Keys.SelectMany(name => (string[])["de", "en"], (name, language) => (name, language)), c => new JsonObject
        {
            ["name"] = c.name,
            ["language"] = c.language,
            ["sale"] = Fixture.Json(Sales[c.name]),
            ["rows"] = Fixture.Array(Rows(c.name, c.language), r => new JsonObject { ["kind"] = Kind(r.Kind), ["left"] = r.Left, ["right"] = r.Right, ["strong"] = r.Strong }),
            ["print32"] = Receipt.Print(Rows(c.name, c.language), Receipt.NarrowColumns),
            ["print42"] = Receipt.Print(Rows(c.name, c.language), Receipt.WideColumns),
            ["share"] = Receipt.Share(Rows(c.name, c.language)),
        }),
    });

    private static string Kind(ReceiptRowKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>To look at: <c>TAPSALE_SHOW=1 dotnet test --filter Show</c>.</summary>
    [Fact]
    public void Show()
    {
        if (Environment.GetEnvironmentVariable("TAPSALE_SHOW") is { Length: > 0 } file)
        {
            File.WriteAllText(file, string.Concat(Sales.Keys.Select(n => Receipt.Print(Rows(n), 32) + "\n\n" + Receipt.Print(Rows(n), 42) + "\n\n")), Encoding.UTF8);
        }
    }
}
