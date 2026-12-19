using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>Tax rates, barcodes and the texts of a receipt: in the API (also with an app that knows none of them) and on the pages.</summary>
public sealed class TaxReceiptTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private const string Header = "TSV Musterstadt e. V.\nAm Sportplatz 1";

    private async Task<(AppClient App, HttpClient Browser)> NewAsync(string name, string language = "de")
    {
        var app = await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);
        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == app.PersonId).ExecuteUpdateAsync(x => x.SetProperty(u => u.Language, language)));
        return (app, await factory.SignedInAsync(app.Email));
    }

    private static async Task<Product> PutAsync(AppClient app, Guid list, Product product) => await (await app.PutAsync($"lists/{list}/products/{product.Id}", product)).AsAsync<Product>();

    private static Product New(string name, long cents, int? tax = null, string? code = null) => new() { Id = Guid.NewGuid(), VersionId = Guid.NewGuid(), Name = name, PriceCents = cents, TaxRate = tax, Barcode = code };

    private static string Plain(string html) => Regex.Replace(WebUtility.HtmlDecode(html).Replace('\u00a0', ' '), @"\s+", " ");

    [DbFact]
    public async Task The_rate_belongs_to_the_version_and_a_sale_keeps_it()
    {
        var (anna, _) = await NewAsync("Anna");
        var features = (await anna.ReadAsync<MeAnswer>("me")).Features;
        Assert.All((string[])["tax", "barcode", "receipt"], f => Assert.Contains(f, features));
        var list = await anna.ListAsync();
        var coffee = await PutAsync(anna, list.Id, New("Coffee", 250, 1900, " 036000291452 "));
        Assert.Equal((1900, "0036000291452"), (coffee.TaxRate, coffee.Barcode)); // the UPC-A a scanner reads is the EAN-13 a camera reads

        // the version names the rate: another one needs another version
        await (await anna.PutAsync($"lists/{list.Id}/products/{coffee.Id}", coffee with { TaxRate = 700 })).IsAsync(409, "version_conflict");
        await (await anna.PutAsync($"lists/{list.Id}/products/{coffee.Id}", coffee with { TaxRate = TaxRates.None })).IsAsync(409, "version_conflict");
        list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        var before = AppClient.Sale(list, 2, product: "Coffee");
        var cheaper = await PutAsync(anna, list.Id, coffee with { VersionId = Guid.NewGuid(), TaxRate = 700 });
        Assert.Equal(700, cheaper.TaxRate);
        list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        await anna.SellAsync(before, AppClient.Sale(list, product: "Coffee"), AppClient.Sale(list)); // the first one was sold before the change
        Assert.Equal([1900, 700, null], (await anna.FeedAsync(list.Id)).Sales.Select(s => s.Lines[0].TaxRate));

        var none = await PutAsync(anna, list.Id, cheaper with { VersionId = Guid.NewGuid(), TaxRate = TaxRates.None, Barcode = "" });
        Assert.Equal((null, null), (none.TaxRate, none.Barcode));
    }

    [DbFact]
    public async Task An_app_from_before_changes_neither_rate_nor_code()
    {
        var (anna, _) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var coffee = await PutAsync(anna, list.Id, New("Coffee", 250, 1900, "LOS-7"));

        // it knows neither field: the same version with another colour, then a new price
        var painted = await PutAsync(anna, list.Id, coffee with { TaxRate = null, Barcode = null, Color = "#FF0000" });
        Assert.Equal((1900, "LOS-7", "#FF0000", coffee.VersionId), (painted.TaxRate, painted.Barcode, painted.Color, painted.VersionId));
        var dearer = await PutAsync(anna, list.Id, coffee with { VersionId = Guid.NewGuid(), PriceCents = 300, TaxRate = null, Barcode = null });
        Assert.Equal((1900, "LOS-7", 300L), (dearer.TaxRate, dearer.Barcode, dearer.PriceCents));

        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { ReceiptHeader = "  " + Header + " \n\n" })).AsAsync<SaleList>();
        var renamed = await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Name = "Fair 2" })).AsAsync<SaleList>();
        Assert.Equal((Header, null), (renamed.ReceiptHeader, renamed.ReceiptFooter));
        Assert.Null((await (await anna.PutAsync($"lists/{list.Id}", new ListInput { ReceiptHeader = "" })).AsAsync<SaleList>()).ReceiptHeader);
    }

    [DbFact]
    public async Task What_does_not_fit_names_its_field()
    {
        var (anna, _) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        async Task Refused(Product product, string field) => await (await anna.PutAsync($"lists/{list.Id}/products/{product.Id}", product)).IsAsync(422, "invalid", field);
        await Refused(New("x", 100, 10_001), "taxRate");
        await Refused(New("x", 100, -2), "taxRate");
        await Refused(New("x", 100, null, "Käse"), "barcode");
        await Refused(New("x", 100, null, new string('1', 65)), "barcode");
        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { ReceiptHeader = new string('x', Limits.ReceiptText + 1) })).IsAsync(422, "invalid", "receiptHeader");
        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { ReceiptFooter = "1\n2\n3\n4\n5\n6\n7\n8\n9" })).IsAsync(422, "invalid", "receiptFooter");
    }

    [DbFact]
    public async Task Pages_ask_for_rate_and_code_and_say_nothing_about_tax_without_one()
    {
        var (anna, browser) = await NewAsync("Anna");
        var list = await anna.ListAsync("Sommerfest");
        var page = $"/Lists/{list.Id}";
        var silent = AppClient.Sale(list);
        await anna.SellAsync(silent);
        foreach (var path in (string[])["/Reports?all=1", "/History/" + silent.Id])
        {
            Assert.DoesNotMatch("MwSt|Steuersatz|Netto", Plain(await browser.GetStringAsync(path)));
        }

        Assert.Empty(PageForm.Read(await browser.GetStringAsync(page + "/Product"), "<form class=\"mat-form\"")["Tax"]); // nobody gets a rate they did not type
        Assert.Contains("Bitte Prozent eingeben", Plain(await (await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Kaffee", ["Price"] = "2,50", ["Tax"] = "viel" })).Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Kaffee", ["Price"] = "2,50", ["Tax"] = "8,1 %", ["Barcode"] = "4006381333931" })).StatusCode);
        Assert.Contains("hat schon „Kaffee“", Plain(await (await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Tee", ["Price"] = "2", ["Barcode"] = "4006381333931" })).Content.ReadAsStringAsync()), StringComparison.Ordinal);
        var next = PageForm.Read(await browser.GetStringAsync(page + "/Product?barcode=123"), "<form class=\"mat-form\"");
        Assert.Equal(("8,1", "123"), (next["Tax"], next["Barcode"]));

        var coffee = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products.Single(p => p.Name == "Kaffee");
        Assert.Equal((810, "4006381333931"), (coffee.TaxRate, coffee.Barcode));
        await browser.SubmitAsync($"{page}/Product/{coffee.Id}", new() { ["Color"] = "#FF0000" });
        var same = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products.Single(p => p.Name == "Kaffee");
        Assert.Equal((coffee.VersionId, 810, "4006381333931"), (same.VersionId, same.TaxRate, same.Barcode));

        await browser.SubmitAsync(page + "/Settings", new() { ["Header"] = Header, ["Footer"] = "Danke!" });
        list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Equal((Header, "Danke!"), (list.ReceiptHeader, list.ReceiptFooter));
        var sale = AppClient.Sale(list, 2, product: "Kaffee");
        await anna.SellAsync(sale);
        var receipt = Plain(await browser.GetStringAsync("/History/" + sale.Id));
        Assert.Matches("TSV Musterstadt e\\. V\\..*Am Sportplatz 1.*Sommerfest.*A Netto.*4,63 €.*8,1 % MwSt\\..*0,37 €.*Danke!.*Ohne TSE", receipt);
        Assert.Contains("data-print", receipt, StringComparison.Ordinal);
        Assert.Matches("Nach Steuersatz.*8,1 %.*5,00 €.*4,63 €.*0,37 €.*Ohne Satz", Plain(await browser.GetStringAsync("/Reports?all=1")));
        Assert.Contains(";EUR;8,1\r\n", await browser.GetStringAsync("/History?handler=Export"), StringComparison.Ordinal);

        // what the till prints without a network is in its data
        var till = WebUtility.HtmlDecode(await browser.GetStringAsync("/Sale"));
        Assert.Contains("\"till\":{\"seller\":", till, StringComparison.Ordinal);
        Assert.Contains("\"taxRate\":810", till, StringComparison.Ordinal);
    }
}
