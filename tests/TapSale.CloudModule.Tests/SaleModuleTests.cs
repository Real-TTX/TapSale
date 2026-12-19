using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;
using TapSale.Hosting;

namespace TapSale.CloudModule.Tests;

/// <summary>
/// TapSale as a module of MatCloud, against a fake of MatCloud's host services and a throwaway PostgreSQL: what MatCloud checks at its start, the pages under /TapSale in its
/// layout, the API for apps behind its device guard, sharing through its accounts, its plans, usage and the deletion of an account.
/// </summary>
public sealed class SaleModuleTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private readonly string _data = Directory.CreateTempSubdirectory("tapsale-module-").FullName;
    private string? _connection;
    private WebApplication _app = null!;
    private FakeCloud _cloud = null!;

    public async Task InitializeAsync()
    {
        if (TestDb.Admin is null)
        {
            return;
        }

        _connection = await TestDb.CreateAsync();
        (_app, _cloud) = await FakeCloud.StartAsync(_connection, _data);
        _cloud.Add(7, "Anna");
        _cloud.Add(8, "Ben");
        _cloud.Add(9, "Cleo");
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _app.DisposeAsync();
            await TestDb.DropAsync(_connection);
        }

        Directory.Delete(_data, recursive: true);
    }

    /// <summary>What MatCloud refuses at its start (CloudModules.Problems, ModuleHost.SchemaProblem), said here so that it fails in this repository.</summary>
    [Fact]
    public void MatCloud_takes_the_module()
    {
        ICloudModule module = new SaleModule();
        var references = typeof(SaleModule).Assembly.GetReferencedAssemblies();
        Assert.Equal(["MatCloud.Modules"], references.Select(r => r.Name!).Where(n => n.StartsWith("MatCloud", StringComparison.Ordinal)));
        Assert.Equal(ModuleSdk.Major, references.Single(r => r.Name == "MatCloud.Modules").Version!.Major);
        Assert.Equal(("tapsale", "/TapSale", "Kasse", "_TapSaleCloudMenu"), (module.AppId, module.Home, module.MenuTitle, module.MenuPartial));
        Assert.All(module.Stylesheets.Concat(module.Scripts), s => Assert.Matches("^/_content/TapSale\\.Web/[a-z]+/[a-z-]+\\.(css|js)$", s));
        Assert.Empty(module.EditorPages);
        Assert.False(module.UsesGeneralSync);
        Assert.Empty(module.GuestApps);
        var context = Assert.Single(module.DbContexts);
        Assert.True(typeof(DbContext).IsAssignableFrom(context));

        var options = new DbContextOptionsBuilder<TapSaleDb>();
        TapSaleDb.Use(options, "Host=nowhere");
        using var db = new TapSaleDb(options.Options);
        Assert.Equal("tapsale", db.Model.GetDefaultSchema());
        Assert.Equal("tapsale", options.Options.Extensions.OfType<RelationalOptionsExtension>().Single().MigrationsHistoryTableSchema);
        Assert.All(db.Model.GetEntityTypes(), t => Assert.Equal("tapsale", t.GetSchema()));
    }

    [DbFact]
    public async Task The_pages_live_under_TapSale_in_the_layout_of_the_host()
    {
        var anna = Browser(7);
        var start = await anna.GetAsync("/TapSale");
        Assert.Equal("/TapSale/Sale", start.Headers.Location!.ToString());

        foreach (var page in TapSaleWeb.PageNames.Where(p => p is not ("/Till/Receipt" or "/Till/Category" or "/Till/Product") && !Regex.IsMatch(p, "/Till/List(Categories|Settings|Sharing)?$")))
        {
            var path = page switch { "/Till/Sale" => "Sale", "/Till/Shift" => "Sale/Shift", "/Till/ListNew" => "Lists/New", "/Till/Fiscal" => "Tse", _ => page["/Till/".Length..] };
            var answer = await anna.GetAsync("/TapSale/" + path);
            var html = await answer.Content.ReadAsStringAsync();
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{path}: {(int)answer.StatusCode}");
            Assert.Contains("data-host=\"cloud\"", html, StringComparison.Ordinal);
            Assert.Contains("data-base=\"/TapSale\" data-api=\"/live/tapsale\" data-person=\"7\"", html, StringComparison.Ordinal);
            Assert.Contains("id=\"mat-i-tapsale\"", html, StringComparison.Ordinal);

            // no link leaves the module, none leads to a page of the standalone TapSale
            Assert.All(Regex.Matches(html, "(?:href|action)=\"(/[^\"]*)\"").Select(m => m.Groups[1].Value).Where(h => !h.StartsWith("/_content/", StringComparison.Ordinal)),
                href => Assert.StartsWith("/TapSale", href, StringComparison.Ordinal));
        }

        var till = await anna.GetStringAsync("/TapSale/Sale");
        Assert.Contains("Verkaufen", till, StringComparison.Ordinal); // MatCloud speaks German
        var worker = await anna.GetStringAsync("/TapSale/sw.js");
        Assert.Contains("'/TapSale/Sale'", worker, StringComparison.Ordinal);
        Assert.Contains("'/live/tapsale/images/'", worker, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.GetAsync("/Sale")).StatusCode);
    }

    [DbFact]
    public async Task Without_a_sign_in_or_while_the_app_is_off_there_is_nothing()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser(null).GetAsync("/TapSale/Sale")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser(null).GetAsync("/live/tapsale/till")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser(7).GetAsync("/api/v1/tapsale/lists")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Device(7, app: "do").GetAsync("/api/v1/tapsale/lists")).StatusCode);

        // a device has the API for apps, not the pages
        Assert.NotEqual(HttpStatusCode.OK, (await Device(7).GetAsync("/TapSale/Sale")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await Device(7).GetAsync("/live/tapsale/till")).StatusCode);

        _cloud.Enabled = false;
        Assert.Equal(HttpStatusCode.NotFound, (await Browser(7).GetAsync("/TapSale/Sale")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser(7).GetAsync("/live/tapsale/till")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Device(7).GetAsync("/api/v1/tapsale/lists")).StatusCode);
    }

    [DbFact]
    public async Task The_app_API_answers_as_in_the_standalone_TapSale()
    {
        var anna = Device(7);
        var me = await ReadAsync<MeAnswer>(await anna.GetAsync("/api/v1/tapsale/me"));
        Assert.Equal(("7", "Anna", "anna@example.com", "matcloud", "Europe/Berlin"), (me.Id, me.Name, me.Email, me.Server, me.TimeZone));
        Assert.Matches(@"^\d+\.\d+\.\d+$", me.Version);

        var list = await ListAsync(anna, "Sommerfest");
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(anna, HttpMethod.Post, $"lists/{list.Id}/members", new MemberInput { Person = "ben@example.com", Role = ListRole.Seller })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(anna, HttpMethod.Post, $"lists/{list.Id}/members", new MemberInput { Person = "nobody@example.com", Role = ListRole.Seller })).StatusCode);

        var ben = Device(8, "BEN-PHONE");
        var answer = await ReadAsync<SalesAnswer>(await SendAsync(ben, HttpMethod.Post, "sales", new SalesInput { Sales = [Sale(list), Sale(list)] }));
        Assert.All(answer.Results, r => Assert.Equal(SaleState.Accepted, r.State));
        var feed = await ReadAsync<FeedAnswer>(await anna.GetAsync($"/api/v1/tapsale/lists/{list.Id}/feed"));
        Assert.All(feed.Sales, s => Assert.Equal(("Ben", "BEN-PHONE"), (s.Seller.Name, s.Device)));
        Assert.Equal(HttpStatusCode.NotFound, (await Device(9).GetAsync($"/api/v1/tapsale/lists/{list.Id}/feed")).StatusCode);

        // the browser of the same account sees the same
        Assert.Contains("Sommerfest", await Browser(7).GetStringAsync("/TapSale/Lists"), StringComparison.Ordinal);
        var till = await Browser(8).GetFromJsonAsync<JsonElement>("/live/tapsale/till");
        Assert.Equal(list.Id.ToString(), till.GetProperty("lists")[0].GetProperty("id").GetString());
    }

    [DbFact]
    public async Task Pictures_lie_in_the_folder_of_the_module_and_need_room_in_the_plan()
    {
        var anna = Device(7);
        var list = await ListAsync(anna, "Sommerfest");
        var path = $"/api/v1/tapsale/lists/{list.Id}/products/{list.Products[0].Id}/image";
        _cloud.Left = 4;
        Assert.Equal(HttpStatusCode.InsufficientStorage, (await anna.PutAsync(path, new ByteArrayContent(Png))).StatusCode);
        _cloud.Left = null;
        Assert.Equal(HttpStatusCode.OK, (await anna.PutAsync(path, new ByteArrayContent(Png))).StatusCode);
        Assert.Single(Directory.GetFiles(Path.Combine(_data, "tapsale"), "*", SearchOption.AllDirectories));

        var module = new SaleModule();
        using var scope = _app.Services.CreateScope();
        var usage = await module.UsageAsync(scope.ServiceProvider, 7, CancellationToken.None);
        Assert.Equal(2, usage.Items);
        Assert.True(usage.Bytes >= Png.Length);
        Assert.Equal(0, (await module.UsageAsync(scope.ServiceProvider, 8, CancellationToken.None)).Items);
        Assert.Equal(usage.Items, (await module.TotalUsageAsync(scope.ServiceProvider, CancellationToken.None)).Items);
        Assert.Equal(0, await module.MaintainAsync(scope.ServiceProvider, CancellationToken.None));
    }

    /// <summary>The lists a person owns go with their sales; as a member only the membership goes, and their name on the sales of other people's lists.</summary>
    [DbFact]
    public async Task A_deleted_account_takes_its_lists_and_leaves_the_sales_of_others_without_its_name()
    {
        var (anna, ben) = (Device(7), Device(8, "BEN-PHONE"));
        var annas = await ListAsync(anna, "Annas");
        var bens = await ListAsync(ben, "Bens");
        await SendAsync(anna, HttpMethod.Post, $"lists/{annas.Id}/members", new MemberInput { Person = "ben@example.com", Role = ListRole.Seller });
        await SendAsync(ben, HttpMethod.Post, $"lists/{bens.Id}/members", new MemberInput { Person = "anna@example.com", Role = ListRole.Manager });
        await SendAsync(ben, HttpMethod.Post, "sales", new SalesInput { Sales = [Sale(annas), Sale(bens)] });
        var before = await ReadAsync<FeedAnswer>(await anna.GetAsync($"/api/v1/tapsale/lists/{annas.Id}/feed"));

        using (var scope = _app.Services.CreateScope())
        {
            await new SaleModule().DeleteDataAsync(scope.ServiceProvider, 8, CancellationToken.None);
        }

        Assert.Equal("Annas", Assert.Single((await ReadAsync<ListsAnswer>(await anna.GetAsync("/api/v1/tapsale/lists"))).Lists).Name);
        var feed = await ReadAsync<FeedAnswer>(await anna.GetAsync($"/api/v1/tapsale/lists/{annas.Id}/feed?after={before.Next}"));
        var sale = Assert.Single(feed.Sales);
        Assert.Equal(("Gelöschtes Konto", string.Empty, 250L), (sale.Seller.Name, sale.Device, sale.TotalCents));
        Assert.NotEqual("8", sale.Seller.Id);
        Assert.DoesNotContain(await ReadAsync<List<ListMember>>(await anna.GetAsync($"/api/v1/tapsale/lists/{annas.Id}/members")), m => m.Id == "8");

        using var after = _app.Services.CreateScope();
        Assert.False(await after.ServiceProvider.GetRequiredService<TapSaleDb>().People.AnyAsync(p => p.Email == "ben@example.com" || p.DisplayName == "Ben"));
    }

    // ---- ways ---------------------------------------------------------------------------------------------------------------------------------------------------

    private HttpClient Browser(long? person)
    {
        var client = _app.GetTestServer().CreateClient();
        if (person is { } id)
        {
            client.DefaultRequestHeaders.Add("X-User", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return client;
    }

    private HttpClient Device(long person, string name = "ANNA-PC", string app = "tapsale")
    {
        var client = Browser(person);
        client.DefaultRequestHeaders.Add("X-Device", name);
        client.DefaultRequestHeaders.Add("X-App", app);
        return client;
    }

    private static Task<HttpResponseMessage> SendAsync<T>(HttpClient client, HttpMethod method, string path, T body)
        => client.SendAsync(new HttpRequestMessage(method, "/api/v1/tapsale/" + path) { Content = JsonContent.Create(body, options: RecordFormat.Options) });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text[..Math.Min(400, text.Length)]}");
        return JsonSerializer.Deserialize<T>(text, RecordFormat.Options)!;
    }

    private static async Task<SaleList> ListAsync(HttpClient client, string name)
    {
        var id = Guid.NewGuid();
        await SendAsync(client, HttpMethod.Put, $"lists/{id}", new ListInput { Name = name });
        await SendAsync(client, HttpMethod.Put, $"lists/{id}/products/{Guid.NewGuid()}", new Product { VersionId = Guid.NewGuid(), Name = "Cola", PriceCents = 250 });
        return (await ReadAsync<ListsAnswer>(await client.GetAsync("/api/v1/tapsale/lists"))).Lists.Single(l => l.Id == id);
    }

    private static SaleInput Sale(SaleList list) => new()
    {
        Id = Guid.NewGuid(), ListId = list.Id, SoldAt = DateTimeOffset.UtcNow, TotalCents = 250, TenderedCents = 500,
        Lines = [new SaleLineInput { ProductId = list.Products[0].Id, VersionId = list.Products[0].VersionId, Quantity = 1 }],
    };
}
