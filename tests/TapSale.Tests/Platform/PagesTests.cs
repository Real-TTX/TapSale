using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>The pages as a browser gets them: REVIEW 6, 8, 10, 13, 14 and 15.</summary>
public sealed partial class PagesTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private async Task<(AppClient App, HttpClient Browser)> NewAsync(string name, string language = "en", string zone = "Europe/Berlin")
    {
        var app = await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);
        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == app.PersonId)
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.Language, language).SetProperty(u => u.TimeZone, zone)));
        return (app, await factory.SignedInAsync(app.Email));
    }

    /// <summary>REVIEW 6: with the English interface "3,50" was read as 350 €.</summary>
    [DbTheory]
    [InlineData("en", "3,50", 350)]
    [InlineData("en", "3.50", 350)]
    [InlineData("de", "3,50", 350)]
    [InlineData("de", "3.50", 350)]
    [InlineData("de", "1.234,50", 123450)]
    [InlineData("en", "1,234.50", 123450)]
    [InlineData("en", "1,234", null)] // could be two amounts: asked again instead of guessed
    [InlineData("de", "1.234", null)]
    [InlineData("en", "-1", null)]
    [InlineData("en", "free", null)]
    public async Task A_price_means_the_same_in_every_language(string language, string typed, int? cents)
    {
        var (anna, browser) = await NewAsync("Anna", language);
        var list = await anna.ListAsync();
        var answer = await browser.SubmitAsync($"/Lists/{list.Id}/Product", new() { ["Name"] = "Tea", ["Price"] = typed });
        Assert.Equal(cents is null ? HttpStatusCode.OK : HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal(cents, (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products.SingleOrDefault(p => p.Name == "Tea")?.PriceCents);
    }

    [DbFact]
    public async Task A_list_is_made_filled_changed_and_deleted_on_the_pages()
    {
        var (anna, browser) = await NewAsync("Anna");
        Assert.Contains("/Lists/New", await browser.GetStringAsync("/Sale"), StringComparison.Ordinal);
        var made = await browser.SubmitAsync("/Lists/New", new() { ["Name"] = "Fair", ["Display"] = "Sections" });
        var page = made.Headers.Location!.ToString();
        await browser.SubmitAsync(page + "/Category", new() { ["Name"] = "Drinks", ["Icon"] = "drink", ["Color"] = "#2D769B" });
        var category = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Categories.Single();
        await browser.SubmitAsync(page + "/Product", new() { ["Name"] = "Cola", ["Price"] = "2.50", ["Category"] = category.Id.ToString() });
        var list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        var cola = list.Products.Single();
        Assert.Equal((CategoryDisplayMode.Sections, "Cola", 250L, category.Id), (list.CategoryDisplayMode, cola.Name, cola.PriceCents, cola.CategoryId!.Value));

        // the same price keeps the version, another one makes a new one
        await browser.SubmitAsync($"{page}/Product/{cola.Id}", new() { ["Color"] = "#FF0000" });
        Assert.Equal(cola.VersionId, (await ProductAsync(anna)).VersionId);
        await browser.SubmitAsync($"{page}/Product/{cola.Id}", new() { ["Price"] = "3" });
        var dearer = await ProductAsync(anna);
        Assert.Equal((300L, "#FF0000"), (dearer.PriceCents, dearer.Color));
        Assert.NotEqual(cola.VersionId, dearer.VersionId);

        // a wrong value stands at its field and nothing is saved
        var html = await (await browser.SubmitAsync($"{page}/Product/{cola.Id}", new() { ["Name"] = " ", ["Price"] = "x" })).Content.ReadAsStringAsync();
        Assert.Contains("3.50", html, StringComparison.Ordinal);
        Assert.Equal("Cola", (await ProductAsync(anna)).Name);

        // with sales in it, the list goes only with its name
        await anna.SellAsync(AppClient.Sale((await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single()));
        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitAsync(page + "/Settings", new() { ["TypedName"] = "fare" }, "Delete", "data-delete-list")).StatusCode);
        Assert.Single((await anna.ReadAsync<ListsAnswer>("lists")).Lists);
        Assert.Equal("/Lists", (await browser.SubmitAsync(page + "/Settings", new() { ["TypedName"] = "fair" }, "Delete", "data-delete-list")).Headers.Location!.ToString());
        Assert.Empty((await anna.ReadAsync<ListsAnswer>("lists")).Lists);
    }

    private static async Task<Product> ProductAsync(AppClient app) => (await app.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products.Single();

    [DbFact]
    public async Task A_shift_is_opened_and_counted_on_its_page()
    {
        var (anna, browser) = await NewAsync("Anna", "de");
        var list = await anna.ListAsync();
        var path = $"/Sale/Shift?list={list.Id}";
        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitAsync(path, new() { ["Opening"] = "viel" }, "Open")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.SubmitAsync(path, new() { ["Opening"] = "100" }, "Open")).StatusCode);
        var shift = (await anna.FeedAsync(list.Id)).Shifts.Single();
        await anna.SellAsync(AppClient.Sale(list, shift: shift.Id));
        Assert.Contains("102,50", await browser.GetStringAsync(path), StringComparison.Ordinal);
        var closed = await browser.SubmitAsync(path, new() { ["Counted"] = "102,00", ["Name"] = "Samstag" }, "Close");
        var report = WebUtility.HtmlDecode(await browser.GetStringAsync(closed.Headers.Location));
        Assert.Contains("-0,50", report, StringComparison.Ordinal);
        Assert.Contains("Samstag", report, StringComparison.Ordinal);
    }

    /// <summary>REVIEW 8: the page answered 500 for good when two shifts of one person were open.</summary>
    [DbFact]
    public async Task The_shift_page_survives_what_must_not_be()
    {
        var (anna, browser) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        await anna.OpenShiftAsync(list.Id);
        Assert.False((await anna.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list.Id })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/Sale/Shift?list={list.Id}")).StatusCode);
    }

    /// <summary>REVIEW 10: the days of the history were those of the server (UTC), so a sale after midnight stood under the day before.</summary>
    [DbFact]
    public async Task A_day_is_a_day_where_the_person_is()
    {
        var (anna, berlin) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var night = AppClient.Sale(list, at: new DateTimeOffset(2026, 7, 18, 22, 30, 0, TimeSpan.Zero)); // 00:30 on the 19th in Berlin, 18:30 on the 18th in New York
        await anna.SellAsync(night);
        static bool Has(string html, Guid sale) => html.Contains($"/History/{sale}", StringComparison.Ordinal);

        Assert.True(Has(await berlin.GetStringAsync("/History?from=2026-07-19&to=2026-07-19"), night.Id));
        Assert.False(Has(await berlin.GetStringAsync("/History?from=2026-07-18&to=2026-07-18"), night.Id));
        Assert.Contains("19/07/2026 00:30", await berlin.GetStringAsync("/History"), StringComparison.Ordinal);

        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == anna.PersonId).ExecuteUpdateAsync(x => x.SetProperty(u => u.TimeZone, "America/New_York")));
        Services.SessionService.Invalidate();
        Assert.True(Has(await berlin.GetStringAsync("/History?from=2026-07-18&to=2026-07-18"), night.Id));
        Assert.False(Has(await berlin.GetStringAsync("/History?from=2026-07-19&to=2026-07-19"), night.Id));
    }

    [DbFact]
    public async Task The_history_finds_shows_and_cancels_a_sale_once()
    {
        var (anna, browser) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var (cola, cup) = (AppClient.Sale(list), AppClient.Sale(list, product: "Cup back"));
        await anna.SellAsync(cola, cup);
        var found = await browser.GetStringAsync("/History?q=cola");
        Assert.Contains($"/History/{cola.Id}", found, StringComparison.Ordinal);
        Assert.DoesNotContain($"/History/{cup.Id}", found, StringComparison.Ordinal);

        // the button pressed twice: the same form, the same id
        var page = await browser.GetStringAsync($"/History/{cola.Id}");
        var form = PageForm.Read(page, "name=\"CancellationId\"");
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Redirect, (await browser.PostAsync($"/History/{cola.Id}?handler=Cancel", new FormUrlEncodedContent(form))).StatusCode);
        }

        Assert.Equal(1, (await anna.FeedAsync(list.Id)).Sales.Count(s => s.Kind == SaleKind.Cancellation));
        Assert.DoesNotContain("handler=Cancel", await browser.GetStringAsync($"/History/{cola.Id}"), StringComparison.Ordinal);
    }

    /// <summary>REVIEW 15: a name could be a formula, and German Excel read 3.50 as text.</summary>
    [DbFact]
    public async Task The_CSV_is_one_for_the_spreadsheet_of_the_person()
    {
        var (anna, german) = await NewAsync("Anna", "de");
        var list = await anna.ListAsync("=cmd|' /C calc'!A0");
        await anna.SellAsync(AppClient.Sale(list));
        var answer = await german.GetAsync("/History?handler=Export");
        Assert.Equal("text/csv", answer.Content.Headers.ContentType!.MediaType);
        var bytes = await answer.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("2,50", text, StringComparison.Ordinal);
        Assert.Contains("'=cmd", text, StringComparison.Ordinal);
        Assert.DoesNotMatch("(^|;|\\n)\"?=cmd", text);
    }

    /// <summary>REVIEW 13: no security headers, no CSP, and behind a proxy a cookie that was not Secure.</summary>
    [DbFact]
    public async Task Every_answer_carries_the_headers_and_the_cookie_is_secure_behind_the_proxy()
    {
        var browser = factory.Browser();
        browser.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        browser.DefaultRequestHeaders.Add("X-Forwarded-Host", "kasse.example.com");
        foreach (var path in new[] { "/", "/Account/Login?local=1", "/api/apps/v1/lists", "/nothing", "/sw.js" })
        {
            var answer = await browser.GetAsync(path);
            var policy = string.Join(' ', answer.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("script-src 'self';", policy, StringComparison.Ordinal);
            Assert.Contains("object-src 'none'", policy, StringComparison.Ordinal);
            Assert.DoesNotContain("unsafe", policy, StringComparison.Ordinal);
            Assert.Equal("nosniff", answer.Headers.GetValues("X-Content-Type-Options").Single());
        }

        // the session of a browser behind the proxy is sent back over https only
        using var plain = factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        plain.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var page = await plain.GetAsync("/Account/Login?local=1");
        var antiforgery = page.Headers.GetValues("Set-Cookie").Single(c => c.Contains("Antiforgery", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("secure", antiforgery, StringComparison.OrdinalIgnoreCase);
        var form = PageForm.Read(await page.Content.ReadAsStringAsync(), "<form class=\"mat-form\"");
        (form["Email"], form["Password"]) = (TapSaleFactory.AdminEmail, TapSaleFactory.Password);
        plain.DefaultRequestHeaders.Add("Cookie", antiforgery.Split(';')[0]);
        var session = (await plain.PostAsync("/Account/Login?local=1", new FormUrlEncodedContent(form))).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("tapsale.session=", StringComparison.Ordinal));
        Assert.Contains("secure", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);

        // and the address the apps are told is the one of the proxy
        var start = await factory.PersonAsync("Proxy" + Guid.NewGuid().ToString("N")[..6]);
        start.Http.DefaultRequestHeaders.Authorization = null;
        start.Http.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        start.Http.DefaultRequestHeaders.Add("X-Forwarded-Host", "kasse.example.com");
        var answered = await start.Http.PostAsync("/api/apps/v1/device/start", new StringContent("""{"client":"tapsale","deviceName":"PC"}""", Encoding.UTF8, "application/json"));
        Assert.Contains("https://kasse.example.com/Account/Apps/Link", await answered.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>REVIEW 14: pages of a signed-in person stayed in the cache, and a new version needed a bump by hand.</summary>
    [DbFact]
    public async Task The_service_worker_keeps_the_till_only_and_is_named_after_the_build()
    {
        var browser = factory.Browser();
        var worker = await browser.GetAsync("/sw.js");
        Assert.Equal("text/javascript", worker.Content.Headers.ContentType!.MediaType);
        Assert.Contains("no-cache", worker.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        var script = await worker.Content.ReadAsStringAsync();
        Assert.DoesNotContain("__", script, StringComparison.Ordinal);
        Assert.Matches("const CACHE = 'tapsale-till-[0-9a-f]{12}';", script);
        Assert.Contains("const TILL = '/Sale';", script, StringComparison.Ordinal);
        Assert.Single(PutRegex().Matches(script), m => m.Value.Contains("TILL", StringComparison.Ordinal));

        // the worker of before is replaced by the same script at its address
        Assert.Equal(script, await browser.GetStringAsync("/service-worker.js"));

        // and the browser itself keeps no page of a signed-in person
        using var signedIn = await factory.SignedInAsync();
        foreach (var path in new[] { "/History", "/Admin/Users", "/Sale" })
        {
            Assert.Contains("no-store", (await signedIn.GetAsync(path)).Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>The data of the till stand in a script block: nothing a person types can end it.</summary>
    [DbFact]
    public async Task A_name_cannot_leave_the_data_of_the_till()
    {
        var (anna, browser) = await NewAsync("Anna");
        await anna.ListAsync("</script><script>alert(1)</script>");
        var html = await browser.GetStringAsync("/Sale");
        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        Assert.Contains("\\u003C/script\\u003E", html, StringComparison.Ordinal);
    }

    /// <summary>The till of the browser sends with the token of its page; another site cannot.</summary>
    [DbFact]
    public async Task The_till_sends_only_with_its_token()
    {
        var (anna, browser) = await NewAsync("Anna");
        var list = await anna.ListAsync();
        HttpRequestMessage Send(string? header = null, string? token = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/app/sales") { Content = System.Net.Http.Json.JsonContent.Create(new SalesInput { Sales = [AppClient.Sale(list)] }, options: RecordFormat.Options) };
            if (header is not null)
            {
                request.Headers.Add(header, token);
            }

            return request;
        }

        await (await browser.SendAsync(Send())).IsAsync(400, "bad_token");
        var till = await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<System.Text.Json.JsonElement>((await browser.GetAsync("/api/app/till")).Content);
        Assert.Equal(anna.Id, till.GetProperty("person").GetString());
        var sent = await (await browser.SendAsync(Send(till.GetProperty("header").GetString(), till.GetProperty("token").GetString()))).AsAsync<SalesAnswer>();
        Assert.Equal(SaleState.Accepted, sent.Results[0].State);
        Assert.Equal("Web", (await anna.FeedAsync(list.Id)).Sales.Single().Device);
        await (await factory.Browser().GetAsync("/api/app/till")).IsAsync(401, "unauthorized");
    }

    [DbTheory]
    [InlineData("en", "TapSale must not be used for such takings")]
    [InlineData("de", "darf TapSale für solche Einnahmen nicht benutzt werden")]
    public async Task The_help_says_who_needs_a_security_device(string language, string notice)
    {
        var (_, browser) = await NewAsync("Anna", language);
        var help = WebUtility.HtmlDecode(await browser.GetStringAsync("/Help"));
        Assert.Contains(notice, help, StringComparison.Ordinal);
        Assert.Contains("href=\"/Tse\"", help, StringComparison.Ordinal);
        Assert.Contains("§ 146a", help, StringComparison.Ordinal);
        Assert.Contains("§ 146a AO", await File.ReadAllTextAsync(Path.Combine(Repo.Root, "README.md")), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_pages_of_the_administration_are_for_administrators()
    {
        var (_, browser) = await NewAsync("Anna");
        using var admin = await factory.SignedInAsync();
        foreach (var path in new[] { "/Admin/Users", "/Admin/Users/Edit", "/Admin/System", "/Admin/Connections", "/Admin/Appearance" })
        {
            Assert.NotEqual(HttpStatusCode.OK, (await browser.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await factory.Browser().GetAsync(path)).StatusCode);
        }
    }

    [GeneratedRegex(@"cache\.put\([^)]*\)")]
    private static partial Regex PutRegex();
}
