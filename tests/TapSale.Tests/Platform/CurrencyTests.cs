using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>Every list has one currency: in the API, on the pages and in the CSV, and amounts of two currencies are never added.</summary>
public sealed class CurrencyTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private async Task<(AppClient App, HttpClient Browser)> NewAsync(string name, string language = "en")
    {
        var app = await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);
        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == app.PersonId).ExecuteUpdateAsync(x => x.SetProperty(u => u.Language, language)));
        return (app, await factory.SignedInAsync(app.Email));
    }

    private static async Task<SaleList> MakeAsync(AppClient app, string name, string currency, string product, long cents)
    {
        var id = Guid.NewGuid();
        await (await app.PutAsync($"lists/{id}", new ListInput { Name = name, Currency = currency })).AsAsync<SaleList>(HttpStatusCode.Created);
        await app.ProductAsync(id, product, cents);
        return (await app.ReadAsync<ListsAnswer>("lists")).Lists.Single(l => l.Id == id);
    }

    private static string Plain(string html) => Regex.Replace(WebUtility.HtmlDecode(html).Replace('\u00a0', ' '), @"\s+", " ");

    /// <summary>The currency a form shows.</summary>
    private static string Chosen(string html) => PageForm.Read(html, "<form class=\"mat-form\"")["Currency"];

    [DbFact]
    public async Task The_api_takes_a_currency_and_keeps_it_when_a_client_says_nothing()
    {
        var (anna, _) = await NewAsync("Anna");
        Assert.Contains("currency", (await anna.ReadAsync<MeAnswer>("me")).Features);
        var id = Guid.NewGuid();
        Assert.Equal("CHF", (await (await anna.PutAsync($"lists/{id}", new ListInput { Name = "Fest", Currency = "CHF" })).AsAsync<SaleList>(HttpStatusCode.Created)).Currency);

        // an app from before knows no currency: it renames the list and changes nothing else
        Assert.Equal("CHF", (await (await anna.PutAsync($"lists/{id}", new ListInput { Name = "Fest 2" })).AsAsync<SaleList>()).Currency);
        foreach (var wrong in (string[])["chf", "QQQ", "", "Franken"])
        {
            await (await anna.PutAsync($"lists/{id}", new ListInput { Currency = wrong })).IsAsync(422, "invalid", "currency");
        }
    }

    [DbFact]
    public async Task The_currency_stays_once_something_was_sold_or_counted()
    {
        var (anna, _) = await NewAsync("Anna");
        var list = await MakeAsync(anna, "Fair", "EUR", "Cola", 250);

        // prices keep their number between currencies with the same decimals; with others they would mean something else
        Assert.Equal("CHF", (await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Currency = "CHF" })).AsAsync<SaleList>()).Currency);
        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Currency = "JPY" })).IsAsync(409, "currency_fixed");

        var counted = Guid.NewGuid();
        await (await anna.PutAsync($"lists/{counted}", new ListInput { Name = "Counted" })).AsAsync<SaleList>(HttpStatusCode.Created);
        Assert.Equal("JPY", (await (await anna.PutAsync($"lists/{counted}", new ListInput { Currency = "JPY" })).AsAsync<SaleList>()).Currency);
        await anna.OpenShiftAsync(counted, 5000);
        await (await anna.PutAsync($"lists/{counted}", new ListInput { Currency = "EUR" })).IsAsync(409, "currency_fixed");

        Assert.Equal("accepted", (await anna.SellAsync(AppClient.Sale(list)))[0].State.ToString().ToLowerInvariant());
        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Name = "Another name", Currency = "EUR" })).IsAsync(409, "currency_fixed");
        var after = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single(l => l.Id == list.Id);
        Assert.Equal(("Fair", "CHF"), (after.Name, after.Currency)); // a refused change changes nothing at all

        // the same currency again is no change
        await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Currency = "CHF" })).AsAsync<SaleList>();
    }

    /// <summary>The prices of deleted products stay for the sales that come late, but never into a currency where 250 is another amount.</summary>
    [DbFact]
    public async Task A_late_sale_keeps_its_amount_or_is_refused()
    {
        var (anna, _) = await NewAsync("Anna");
        async Task<SaleResult> SellLateAsync(string currency)
        {
            var list = await MakeAsync(anna, "Fair", "EUR", "Cola", 250);
            Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}/products/{list.Products.Single().Id}")).StatusCode);
            Assert.Equal(currency, (await (await anna.PutAsync($"lists/{list.Id}", new ListInput { Currency = currency })).AsAsync<SaleList>()).Currency);
            return (await anna.SellAsync(AppClient.Sale(list))).Single();
        }

        Assert.Equal(SaleState.Accepted, (await SellLateAsync("CHF")).State); // 2.50 as everywhere between currencies with the same decimals
        Assert.Equal((SaleState.Refused, SaleErrors.ProductUnknown), (await SellLateAsync("JPY")) is { } yen ? (yen.State, yen.Error) : default);
    }

    [DbFact]
    public async Task Pages_ask_and_show_in_the_currency_of_the_list()
    {
        var (anna, browser) = await NewAsync("Anna", "de");
        using var swiss = new HttpRequestMessage(HttpMethod.Get, "/Lists/New");
        swiss.Headers.TryAddWithoutValidation("Accept-Language", "de-CH,de;q=0.9");
        Assert.Equal("CHF", Chosen(await (await browser.SendAsync(swiss)).Content.ReadAsStringAsync()));

        var made = await browser.SubmitAsync("/Lists/New", new() { ["Name"] = "Matsuri", ["Display"] = "Filter", ["Currency"] = "JPY" });
        var page = made.Headers.Location!.ToString();
        Assert.Contains("Endpreis (¥)", Plain(await browser.GetStringAsync(page + "/Product")), StringComparison.Ordinal);
        Assert.Contains("Betrag wie 350 ", Plain(await (await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Tee", ["Price"] = "3,50" })).Content.ReadAsStringAsync()), StringComparison.Ordinal);
        await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Tee", ["Price"] = "1.350" });
        var list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Equal(("JPY", 1350L), (list.Currency, list.Products.Single().PriceCents));
        Assert.Contains("1.350 ¥", Plain(await browser.GetStringAsync(page)), StringComparison.Ordinal);

        // the next list begins with the currency of the last one
        Assert.Equal("JPY", Chosen(await browser.GetStringAsync("/Lists/New")));

        // with a product only currencies without decimals are offered; once something was sold none
        var settings = await browser.GetStringAsync(page + "/Settings");
        Assert.Contains("value=\"KRW\"", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"EUR\"", settings, StringComparison.Ordinal);
        var sale = AppClient.Sale(list, product: "Tee");
        await anna.SellAsync(sale);
        settings = await browser.GetStringAsync(page + "/Settings");
        Assert.DoesNotContain("value=\"KRW\"", settings, StringComparison.Ordinal);
        Assert.Contains("eine eigene Liste", settings, StringComparison.Ordinal);

        // the other fields of the page still save
        Assert.Equal(HttpStatusCode.Redirect, (await browser.SubmitAsync(page + "/Settings", new() { ["Name"] = "Sommerfest", ["Currency"] = null })).StatusCode);
        Assert.Equal(("Sommerfest", "JPY"), ((await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Name, (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Currency));

        Assert.Contains("1.350 ¥", Plain(await browser.GetStringAsync("/History")), StringComparison.Ordinal);
        Assert.Contains("1.350 ¥", Plain(await browser.GetStringAsync("/History/" + sale.Id)), StringComparison.Ordinal);
        var till = await browser.GetStringAsync("/Sale");
        Assert.Contains("\"currencies\":{\"JPY\":{\"code\":\"JPY\",\"digits\":0", till, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Amounts_of_two_currencies_are_never_added()
    {
        var (anna, browser) = await NewAsync("Anna");
        var fair = await MakeAsync(anna, "Fair", "EUR", "Cola", 250);
        var alps = await MakeAsync(anna, "Alps", "CHF", "Cola", 400);
        await anna.SellAsync(AppClient.Sale(fair, 2), AppClient.Sale(alps, 3));
        await anna.OpenShiftAsync(fair.Id, 1111);
        await anna.OpenShiftAsync(alps.Id, 2222);
        await MakeAsync(anna, "Nothing sold yet", "HUF", "Lángos", 2500);

        var euro = Plain(await browser.GetStringAsync("/Reports?all=1&currency=EUR"));
        Assert.Contains("€5.00", euro, StringComparison.Ordinal);
        Assert.Contains("€11.11", euro, StringComparison.Ordinal);
        Assert.DoesNotContain("CHF 1", euro, StringComparison.Ordinal);
        Assert.DoesNotContain("22.22", euro, StringComparison.Ordinal);

        var franc = Plain(await browser.GetStringAsync("/Reports?all=1&currency=CHF"));
        Assert.Contains("CHF 12.00", franc, StringComparison.Ordinal);
        Assert.Contains("CHF 22.22", franc, StringComparison.Ordinal);
        Assert.DoesNotContain("€", franc, StringComparison.Ordinal);

        // without a choice it is one of them, never 17.00; a list has its own, whatever the address says
        var one = Plain(await browser.GetStringAsync("/Reports?all=1"));
        Assert.DoesNotContain("17.00", one, StringComparison.Ordinal);
        Assert.DoesNotContain("Ft", one, StringComparison.Ordinal); // nothing was sold there
        Assert.True(one.Contains("€5.00", StringComparison.Ordinal) ^ one.Contains("CHF 12.00", StringComparison.Ordinal));
        Assert.Contains("CHF 12.00", Plain(await browser.GetStringAsync($"/Reports?all=1&list={alps.Id}&currency=EUR")), StringComparison.Ordinal);

        // every row of the history and of the table says its own
        var history = Plain(await browser.GetStringAsync("/History"));
        Assert.Contains("€5.00", history, StringComparison.Ordinal);
        Assert.Contains("CHF 12.00", history, StringComparison.Ordinal);
        var csv = await browser.GetStringAsync("/History?handler=Export");
        Assert.Contains(";2;2.50;5.00;EUR", csv, StringComparison.Ordinal);
        Assert.Contains(";3;4.00;12.00;CHF", csv, StringComparison.Ordinal);
    }
}
