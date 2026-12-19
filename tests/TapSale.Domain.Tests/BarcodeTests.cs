using System.Text.Json.Nodes;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>What a scanner reads finds the product, whichever scanner it was.</summary>
public sealed class BarcodeTests
{
    private static readonly Product[] Products =
    [
        new() { Id = Sample.Id(801), Name = "Cola", Barcode = "4006381333931" },
        new() { Id = Sample.Id(802), Name = "Chips", Barcode = "0036000291452" },
        new() { Id = Sample.Id(803), Name = "Altes Bier", Barcode = "4006381333931", IsActive = false },
        new() { Id = Sample.Id(804), Name = "Los", Barcode = "LOS-7" },
        new() { Id = Sample.Id(805), Name = "Los, rot", Barcode = "LOS-7" },
        new() { Id = Sample.Id(806), Name = "Ohne" },
    ];

    [Fact]
    public void A_code_finds_the_products_on_sale()
    {
        Assert.Equal(["Cola"], Barcodes.Find(Products, " 4006381333931\r").Select(p => p.Name));
        Assert.Equal(["Chips"], Barcodes.Find(Products, "036000291452").Select(p => p.Name)); // UPC-A, as a scanner with a cable reads it
        Assert.Equal(2, Barcodes.Find(Products, "LOS-7").Count);
        Assert.Empty(Barcodes.Find(Products, "los-7"));
        Assert.Empty(Barcodes.Find(Products, "  "));
        Assert.Equal("Los", Barcodes.Other(Products, "LOS-7", Sample.Id(805))?.Name);
        Assert.Null(Barcodes.Other(Products, "4006381333931", Sample.Id(801)));
    }

    [Theory]
    [InlineData("4006381333931", true)]
    [InlineData("LOS-7", true)]
    [InlineData("", false)]
    [InlineData("Käse", false)]
    public void What_can_be_kept(string code, bool ok) => Assert.Equal(ok, Barcodes.IsValid(code));

    private static readonly string[] Codes = ["4006381333931", " 4006381333931\r\n", "036000291452", "036000291453", "0036000291452", "96385074", "LOS-7", "a b c", "", " ", "Käse", new('1', 64), new('1', 65)];

    [Fact]
    public void Fixture_barcodes() => Fixture.Check("barcodes", new JsonObject
    {
        ["about"] = "Barcodes of TapSale (TapSale.Domain Barcodes). \"clean\": what a scanner or a person gives, as it is kept and compared, and whether it can be kept. \"find\": the products on " +
                    "sale a scan finds, by their ids. Written by TapSale's tests; every port must give the same answers.",
        ["clean"] = Fixture.Array(Codes, c => new JsonObject { ["text"] = c, ["code"] = Barcodes.Clean(c), ["valid"] = Barcodes.IsValid(Barcodes.Clean(c)) }),
        ["products"] = Fixture.Array(Products, Fixture.Json),
        ["find"] = Fixture.Array(["4006381333931", "036000291452", "LOS-7", "los-7", "", "999"], c => new JsonObject
        {
            ["scanned"] = c, ["found"] = Fixture.Array(Barcodes.Find(Products, c), p => JsonValue.Create(p.Id.ToString())),
        }),
    });
}
