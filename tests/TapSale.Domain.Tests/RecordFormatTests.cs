using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;
using TapSale.Domain.Texts;

namespace TapSale.Domain.Tests;

/// <summary>The JSON of the records (docs/APP-API.md): the source-generated contracts write what reflection would, in the shape of the contract.</summary>
public sealed class RecordFormatTests
{
    private static readonly JsonSerializerOptions Reflection = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new MomentConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    private static SaleList List() => new()
    {
        Id = Sample.List, Name = "Sommerfest", CategoryDisplayMode = CategoryDisplayMode.Drilldown, Role = ListRole.Manager, Owner = Sample.Anna, MemberCount = 2, Scope = SaleScope.All, Revision = 41,
        UpdatedAt = Sample.At("2026-06-20T12:00:00Z"),
        Categories = [new Category { Id = Sample.Id(20), Name = "Getränke", Icon = "drink", SortOrder = 10 }],
        Products = [new Product { Id = Sample.Id(13), VersionId = Sample.Id(140), Name = "Becher zurück", PriceCents = 200, Kind = ProductKind.DepositReturn, SortOrder = 20 }],
    };

    [Fact]
    public void The_records_are_written_as_with_reflection()
    {
        Assert.Equal(JsonSerializer.Serialize(List(), Reflection), JsonSerializer.Serialize(List(), RecordFormat.Options));
        Assert.Equal(JsonSerializer.Serialize(Sample.Sales[0], Reflection), JsonSerializer.Serialize(Sample.Sales[0], RecordFormat.Options));
        Assert.Equal(JsonSerializer.Serialize(Sample.Evening, Reflection), JsonSerializer.Serialize(Sample.Evening, RecordFormat.Options));
    }

    [Fact]
    public void A_list_looks_as_the_contract_says()
        => Assert.Equal(
            """{"id":"00000000-0000-4000-8000-000000000001","name":"Sommerfest","currency":"EUR","categoryDisplayMode":"drilldown","isActive":true,"role":"manager","owner":{"id":"7","name":"Anna"},"memberCount":2,"scope":"all","categories":[{"id":"00000000-0000-4000-8000-000000000020","name":"Getränke","color":"#167D6D","icon":"drink","sortOrder":10,"isActive":true}],"products":[{"id":"00000000-0000-4000-8000-000000000013","versionId":"00000000-0000-4000-8000-000000000140","name":"Becher zurück","priceCents":200,"kind":"depositReturn","color":"#167D6D","icon":"tag","sortOrder":20,"isActive":true}],"revision":41,"updatedAt":"2026-06-20T12:00:00.000Z"}""",
            JsonSerializer.Serialize(List(), RecordFormat.Options));

    [Fact]
    public void Tax_barcode_and_receipt_are_only_there_when_they_are_set()
    {
        var list = List() with { ReceiptHeader = "TSV\nMusterstadt" };
        list.Products[0].TaxRate = 0;
        list.Products[0].Barcode = "4006381333931";
        var json = JsonSerializer.Serialize(list, RecordFormat.Options);
        Assert.Contains("\"kind\":\"depositReturn\",\"taxRate\":0,\"barcode\":\"4006381333931\"", json, StringComparison.Ordinal);
        Assert.Contains("\"receiptHeader\":\"TSV\\nMusterstadt\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("receiptFooter", json, StringComparison.Ordinal);
        Assert.Equal(JsonSerializer.Serialize(list, Reflection), json);
    }

    [Fact]
    public void Unknown_fields_are_ignored_and_missing_ones_keep_their_default()
    {
        var product = JsonSerializer.Deserialize<Product>("""{"id":"00000000-0000-4000-8000-000000000013","name":"Cola","priceCents":250,"somethingNew":{"a":1}}""", RecordFormat.Options)!;
        Assert.True(product.IsActive);
        Assert.Equal(ProductIcons.Default, product.Icon);
        Assert.Equal(Limits.DefaultColor, product.Color);
        Assert.Null(product.CategoryId);
        Assert.Equal(ProductKind.Product, product.Kind);
    }

    [Fact]
    public void Moments_are_kept_in_whole_milliseconds_of_utc()
    {
        var sale = JsonSerializer.Deserialize<SaleInput>("""{"soldAt":"2026-12-19T18:30:00.1239999+01:00"}""", RecordFormat.Options)!;
        Assert.Equal(TimeSpan.Zero, sale.SoldAt.Offset);
        Assert.Contains("\"soldAt\":\"2026-12-19T17:30:00.123Z\"", JsonSerializer.Serialize(sale, RecordFormat.Options));
    }

    [Fact]
    public void Every_refusal_has_a_text_in_both_languages()
    {
        Assert.Equal(7, SaleErrors.All.Count);
        Assert.Equal(7, SaleErrors.All.Select(e => DomainTexts.Refusal(e, "de")).Distinct().Count());
        Assert.Equal(7, SaleErrors.All.Select(e => DomainTexts.Refusal(e, "en")).Distinct().Count());
        Assert.All(SaleErrors.All, e => Assert.NotEqual(DomainTexts.Refusal(e, "de"), DomainTexts.Refusal(e, "en")));
    }

    [Fact]
    public void The_icons_and_colours_of_the_format()
    {
        Assert.Equal("tag drink beer food sausage dessert coffee wine snack icecream ticket deposit", string.Join(' ', ProductIcons.All.Select(i => i.Key)));
        Assert.Equal("🏷️", ProductIcons.SymbolOf("rocket"));
        Assert.True(Limits.IsColor("#167D6D"));
        Assert.False(Limits.IsColor("167D6D"));
        Assert.False(Limits.IsColor("#167D6G"));
        Assert.Equal("Cola 0,5", Limits.CleanName("  Cola\n 0,5 "));
    }
}
