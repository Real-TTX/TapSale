using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;
using TapSale.Fiscal;
using TapSale.Services;

namespace TapSale.Tests.Platform;

/// <summary>The app with a security device that is only an imitation of fiskaly's (<see cref="FakeTse"/>).</summary>
public sealed class FiscalFactory : TapSaleFactory
{
    public FakeTse Tse { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddHttpClient(FiskalyClient.HttpName).ConfigurePrimaryHttpMessageHandler(() => Tse));
    }
}

/// <summary>Lists with a certified security device (TSE): setting it up, signing, outages, closings, and what the tax office gets.</summary>
public sealed class FiscalTests(FiscalFactory factory) : IClassFixture<FiscalFactory>
{
    private static string Plain(string html) => Regex.Replace(Regex.Replace(WebUtility.HtmlDecode(html).Replace('\u00a0', ' '), "<[^>]+>", " "), @"\s+", " ");

    private Task<T> DbAsync<T>(Func<TapSaleDb, Task<T>> work) => factory.WithAsync(s => work(s.GetRequiredService<TapSaleDb>()));

    private Task<int> TidyAsync() => factory.WithAsync(s => s.GetRequiredService<FiscalService>().TidyAsync());

    private Task<List<FiscalRow>> RecordsAsync(Guid list) => DbAsync(db => db.FiscalRecords.AsNoTracking().Include(r => r.Till!.Device).Where(r => r.ListId == list).OrderBy(r => r.Till!.CreateDate).ThenBy(r => r.Number).ToListAsync());

    private static Dictionary<string, string?> Business => new()
    {
        ["Name"] = "TSV Musterstadt e. V.", ["Street"] = "Am Sportplatz 1", ["PostalCode"] = "12345", ["City"] = "Musterstadt", ["TaxNumber"] = "12/345/67890", ["ExemptNote"] = "Steuerfrei nach § 19 UStG",
    };

    /// <summary>A person with a device and a list with it: coffee 2.50 at 19 %, a roll 3.00 at 7 %, a cola and a cup without a rate.</summary>
    private async Task<(AppClient App, HttpClient Browser, SaleList List)> NewAsync(string name)
    {
        factory.Tse.IsDown = false;
        var app = await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);
        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == app.PersonId).ExecuteUpdateAsync(x => x.SetProperty(u => u.Language, "de")));
        var browser = await factory.SignedInAsync(app.Email);
        var list = await app.ListAsync("Sommerfest");
        await ProductAsync(app, list.Id, "Kaffee", 250, 1900);
        await ProductAsync(app, list.Id, "Brötchen", 300, 700);
        await DoneAsync(await browser.SubmitAsync("/Tse", Business, "Business"));
        await DoneAsync(await browser.SubmitAsync("/Tse", new() { ["ApiKey"] = FakeTse.Key, ["ApiSecret"] = FakeTse.Secret }, "Key"));
        await DoneAsync(await browser.SubmitAsync("/Tse", [], "Device"));
        await DoneAsync(await browser.SubmitAsync("/Tse", new() { ["ListId"] = list.Id.ToString(), ["On"] = "true" }, "Use"));
        return (app, browser, (await app.ReadAsync<ListsAnswer>("lists")).Lists.Single());
    }

    private static async Task DoneAsync(HttpResponseMessage answer)
        => Assert.True(answer.StatusCode == HttpStatusCode.Redirect, answer.StatusCode + " " + string.Join(" | ", Regex.Matches(await answer.Content.ReadAsStringAsync(), "mat-(?:error|alert__body)[^>]*>([^<]+)").Select(m => m.Groups[1].Value)));

    private static async Task<Product> ProductAsync(AppClient app, Guid list, string name, long cents, int? tax)
    {
        var product = new Product { Id = Guid.NewGuid(), VersionId = Guid.NewGuid(), Name = name, PriceCents = cents, TaxRate = tax };
        return await (await app.PutAsync($"lists/{list}/products/{product.Id}", product)).AsAsync<Product>();
    }

    private static SaleInput Sale(SaleList list, Guid till, params (string Product, int Quantity)[] lines)
    {
        var chosen = lines.Select(l => (Product: list.Products.First(p => p.Name == l.Product), l.Quantity)).ToList();
        var total = chosen.Sum(l => SaleRules.LineTotal(l.Product.Kind, l.Product.PriceCents, l.Quantity));
        var now = DateTimeOffset.UtcNow;
        return new SaleInput
        {
            Id = Guid.NewGuid(), ListId = list.Id, SoldAt = now, StartedAt = now.AddSeconds(-20), TillId = till, TotalCents = total, TenderedCents = total > 0 ? total : null,
            Lines = [.. chosen.Select(l => new SaleLineInput { ProductId = l.Product.Id, VersionId = l.Product.VersionId, Quantity = l.Quantity })],
        };
    }

    private static async Task<FiscalStamp> SellAsync(AppClient app, SaleInput sale)
    {
        var result = Assert.Single(await app.SellAsync(sale));
        Assert.Equal(SaleState.Accepted, result.State);
        return result.Fiscal!;
    }

    private static Task<HttpResponseMessage> StartAsync(AppClient app, SaleInput sale) => app.PostAsync($"tse/{sale.Id}/start", new FiscalStartInput { ListId = sale.ListId, TillId = sale.TillId!.Value, StartedAt = sale.StartedAt!.Value });

    // ---- setting up ----------------------------------------------------------------------------------------------------------------------------------------

    [DbFact]
    public async Task Setting_up_goes_step_by_step_and_takes_no_live_key_by_itself()
    {
        var app = await factory.PersonAsync("Setup" + Guid.NewGuid().ToString("N")[..6]);
        var browser = await factory.SignedInAsync(app.Email);
        var list = await app.ListAsync();
        Assert.Null(list.Fiscal);
        Assert.Contains("tse", (await app.ReadAsync<MeAnswer>("me")).Features);

        async Task<string> FailsAsync(string handler, Dictionary<string, string?> fields)
        {
            var answer = await browser.SubmitAsync("/Tse", fields, handler);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return Plain(await answer.Content.ReadAsStringAsync());
        }

        Assert.Contains("Please enter who sells first", Plain(await (await browser.SubmitAsync("/Tse", new() { ["ApiKey"] = FakeTse.Key, ["ApiSecret"] = FakeTse.Secret }, "Key")).Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Contains("Please fill this in", await FailsAsync("Business", new(Business) { ["City"] = " " }), StringComparison.Ordinal);
        Assert.Contains("tax number or the VAT ID", await FailsAsync("Business", new(Business) { ["TaxNumber"] = "" }), StringComparison.Ordinal);
        await DoneAsync(await browser.SubmitAsync("/Tse", new(Business) { ["ExemptNote"] = "" }, "Business"));
        Assert.Contains("does not know this key", await FailsAsync("Key", new() { ["ApiKey"] = FakeTse.Key, ["ApiSecret"] = "wrong" }), StringComparison.Ordinal);
        Assert.Contains("a key for real devices", await FailsAsync("Key", new() { ["ApiKey"] = FakeTse.LiveKey, ["ApiSecret"] = FakeTse.Secret }), StringComparison.Ordinal);
        await DoneAsync(await browser.SubmitAsync("/Tse", new() { ["ApiKey"] = FakeTse.Key, ["ApiSecret"] = FakeTse.Secret }, "Key"));

        // in the database there is nothing to be read of the key
        var row = await DbAsync(db => db.Businesses.AsNoTracking().FirstAsync(b => b.OwnerId == app.PersonId));
        Assert.DoesNotContain(FakeTse.Key, row.ApiKey, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeTse.Secret, row.ApiSecret, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeTse.Secret, await browser.GetStringAsync("/Tse"), StringComparison.Ordinal);

        // the provider is away in the middle: it goes on from there, with the same device
        factory.Tse.IsDown = true;
        Assert.Contains("did not answer", await FailsAsync("Device", []), StringComparison.Ordinal);
        factory.Tse.IsDown = false;
        Assert.Contains("interrupted", Plain(await browser.GetStringAsync("/Tse")), StringComparison.Ordinal);
        await DoneAsync(await browser.SubmitAsync("/Tse", [], "Device"));
        var device = await DbAsync(db => db.Devices.AsNoTracking().SingleAsync(d => d.OwnerId == app.PersonId));
        Assert.Equal((TseState.Ready, "INITIALIZED", "BSI-K-TR-0000-2026"), (device.State, factory.Tse.DeviceOf(device.Id).State, device.CertificationId));
        Assert.Equal(factory.Tse.DeviceOf(device.Id).Serial, device.Serial);

        // products without a rate need the reason that stands on the receipt
        var use = new Dictionary<string, string?> { ["ListId"] = list.Id.ToString(), ["On"] = "true" };
        Assert.Contains("“Cola” has no tax rate", await FailsAsync("Use", use), StringComparison.Ordinal);
        await DoneAsync(await browser.SubmitAsync("/Tse", Business, "Business"));
        await DoneAsync(await browser.SubmitAsync("/Tse", use, "Use"));
        var seller = (await app.ReadAsync<ListsAnswer>("lists")).Lists.Single().Fiscal!;
        Assert.Equal(("TSV Musterstadt e. V.", "12345", "12/345/67890", null, "Steuerfrei nach § 19 UStG", true), (seller.Name, seller.PostalCode, seller.TaxNumber, seller.VatId, seller.ExemptNote, seller.IsTest));

        // what the device cannot sign is not for sale there, and its currency stays
        var odd = new Product { Id = Guid.NewGuid(), VersionId = Guid.NewGuid(), Name = "Kaffee", PriceCents = 250, TaxRate = 810 };
        await (await app.PutAsync($"lists/{list.Id}/products/{odd.Id}", odd)).IsAsync(422, "invalid", "taxRate");
        Assert.Equal(HttpStatusCode.Conflict, (await app.PutAsync($"lists/{list.Id}", new ListInput { Currency = "CHF" })).StatusCode);

        // nobody else sees or uses it
        var other = await factory.PersonAsync("Other" + Guid.NewGuid().ToString("N")[..6]);
        var stranger = await factory.SignedInAsync(other.Email);
        Assert.DoesNotContain(device.Serial, await stranger.GetStringAsync("/Tse"), StringComparison.Ordinal);
        await app.ShareAsync(list.Id, other, ListRole.Manager);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.SubmitAsync("/Tse", new() { ["ListId"] = list.Id.ToString(), ["On"] = "false" }, "Use")).StatusCode);
        Assert.DoesNotContain("/Tse", await stranger.GetStringAsync($"/Lists/{list.Id}/Settings"), StringComparison.Ordinal);
    }

    // ---- signing -------------------------------------------------------------------------------------------------------------------------------------------

    [DbFact]
    public async Task A_sale_is_signed_and_its_receipt_says_everything()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var sale = Sale(list, till, ("Kaffee", 2), ("Brötchen", 1), ("Cola", 1), ("Cup back", 1));
        var begun = (await (await StartAsync(anna, sale)).AsAsync<FiscalAnswer>()).Fiscal!;
        Assert.Equal((1L, null, null, null), (begun.Transaction, begun.Signature, begun.Error, begun.Number));
        Assert.NotNull(begun.Start);
        Assert.Equal(1, (await (await StartAsync(anna, sale)).AsAsync<FiscalAnswer>()).Fiscal!.Transaction); // once more is the same order

        var stamp = await SellAsync(anna, sale);
        Assert.True(stamp.IsSigned());
        Assert.True(stamp.IsTest);
        Assert.Equal((1L, 1L, begun.Start), (stamp.Number, stamp.Transaction, stamp.Start));
        Assert.Matches("^TAPSALE-[0-9A-F]{12}$", stamp.Till);

        // the data are those the device signed: general, reduced, two that are never used, none – and the cash
        var device = factory.Tse.DeviceOf((await RecordsAsync(list.Id)).Single().Till!.DeviceId);
        var parts = stamp.Code!.Split(';');
        Assert.Equal(["V0", stamp.Till, "Kassenbeleg-V1", "Beleg^5.00_3.00_0.00_0.00_0.50^8.50:Bar", "1", stamp.Counter.ToString()!], parts[..6]);
        Assert.Equal((stamp.Signature, device.PublicKey), (parts[10], parts[11]));

        // the sale carries it: for the other tills, and when it is sent again
        var fed = (await anna.FeedAsync(list.Id)).Sales.Single();
        Assert.Equal(stamp, fed.Fiscal);
        var again = Assert.Single(await anna.SellAsync(sale));
        Assert.Equal((SaleState.Duplicate, stamp), (again.State, again.Fiscal));
        Assert.Single(device.Transactions);

        var page = Plain(await browser.GetStringAsync("/History/" + sale.Id));
        Assert.Matches("TSV Musterstadt e\\. V\\. .*Am Sportplatz 1 .*12345 Musterstadt .*Sommerfest.*Steuerfrei nach § 19 UStG.*" + stamp.Till + ".*" + Regex.Escape(stamp.Signature!), page);
        Assert.DoesNotContain("Ohne TSE", page, StringComparison.Ordinal);
        Assert.Contains("ts-receipt__code", await browser.GetStringAsync("/History/" + sale.Id), StringComparison.Ordinal);

        // the next one of the same till, the first one of another
        Assert.Equal((2, stamp.Till), ((await SellAsync(anna, Sale(list, till, ("Kaffee", 1)))).Number, (await SellAsync(anna, Sale(list, till, ("Kaffee", 1)))).Till));
        var second = await SellAsync(anna, Sale(list, Guid.NewGuid(), ("Kaffee", 1)));
        Assert.Equal(1, second.Number);
        Assert.NotEqual(stamp.Till, second.Till);
    }

    [DbFact]
    public async Task An_app_of_before_is_a_till_by_its_name()
    {
        var (anna, _, list) = await NewAsync("Anna");
        var first = (await anna.SellAsync(AppClient.Sale(list, product: "Kaffee"))).Single().Fiscal!;
        var second = (await anna.SellAsync(AppClient.Sale(list, product: "Brötchen"))).Single().Fiscal!;
        Assert.True(first.IsSigned() && second.IsSigned());
        Assert.Equal((first.Till, 2L), (second.Till, second.Number));
    }

    [DbFact]
    public async Task Who_sells_for_somebody_signs_with_the_device_of_the_owner()
    {
        var (anna, _, list) = await NewAsync("Anna");
        var ben = await factory.PersonAsync("Ben" + Guid.NewGuid().ToString("N")[..6]);
        await anna.ShareAsync(list.Id, ben, ListRole.Seller);
        Assert.NotNull((await ben.ReadAsync<ListsAnswer>("lists")).Lists.Single().Fiscal);
        Assert.True((await SellAsync(ben, Sale(list, Guid.NewGuid(), ("Kaffee", 1)))).IsSigned());
        var record = (await RecordsAsync(list.Id)).Single();
        Assert.Equal((ben.Id, ben.Name, ben.Name + "-PC"), (record.SellerId, record.SellerName, record.Till!.Name));

        // whoever is gone leaves the record without their name
        await factory.WithAsync(async s =>
        {
            await s.GetRequiredService<PeopleService>().EraseAsync(ben.PersonId);
            return 0;
        });
        record = (await RecordsAsync(list.Id)).Single();
        Assert.Equal((string.Empty, string.Empty, FiscalState.Signed), (record.SellerId, record.SellerName, record.State));
        Assert.Equal((null, null, null, null), (record.CreateUserId, record.UpdateUserId, record.Till!.CreateUserId, record.Till.UpdateUserId));
        Assert.Equal(anna.PersonId, record.Till.Device!.OwnerId);
    }

    [DbFact]
    public async Task An_order_given_up_and_a_cancellation_are_signed_too()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var order = Sale(list, till, ("Kaffee", 3));
        await (await StartAsync(anna, order)).AsAsync<FiscalAnswer>();
        var abort = new FiscalAbortInput { ListId = list.Id, TillId = till, StartedAt = order.StartedAt!.Value, EndedAt = order.SoldAt, Lines = order.Lines };
        var ended = (await (await anna.PostAsync($"tse/{order.Id}/abort", abort)).AsAsync<FiscalAnswer>()).Fiscal!;
        Assert.True(ended.IsSigned());
        Assert.Contains(";AVBelegabbruch^0.00_0.00_0.00_0.00_0.00^;", ended.Code, StringComparison.Ordinal);
        Assert.Equal(ended, (await (await anna.PostAsync($"tse/{order.Id}/abort", abort)).AsAsync<FiscalAnswer>()).Fiscal);

        // an order nobody told the device about is written down all the same
        var silent = (await (await anna.PostAsync($"tse/{Guid.NewGuid()}/abort", abort)).AsAsync<FiscalAnswer>()).Fiscal!;
        Assert.Equal((true, 2L), (silent.IsSigned(), silent.Number));

        var sale = Sale(list, till, ("Kaffee", 2), ("Brötchen", 1));
        await SellAsync(anna, sale);
        var cancelled = await (await anna.PostAsync($"sales/{sale.Id}/cancel", new CancelInput { Id = Guid.NewGuid(), TillId = till })).AsAsync<Sale>(HttpStatusCode.Created);
        Assert.True(cancelled.Fiscal!.IsSigned());
        Assert.Contains(";Beleg^-5.00_-3.00_0.00_0.00_0.00^-8.00:Bar;", cancelled.Fiscal.Code, StringComparison.Ordinal);
        Assert.Contains("-8,00", Plain(await browser.GetStringAsync("/History/" + cancelled.Id)).Replace('−', '-'), StringComparison.Ordinal);
        Assert.Equal([FiscalKind.Abort, FiscalKind.Abort, FiscalKind.Sale, FiscalKind.Cancellation], (await RecordsAsync(list.Id)).Select(r => r.Kind));

        // nobody signs for a list that is none of theirs, or one without a device
        var other = await factory.PersonAsync("Other" + Guid.NewGuid().ToString("N")[..6]);
        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(other, Sale(list, till, ("Kaffee", 1)))).StatusCode);
        var plain = await other.ListAsync();
        await (await StartAsync(other, Sale(plain, till, ("Cola", 1)))).IsAsync(409, "no_tse");
        Assert.Null((await other.SellAsync(AppClient.Sale(plain))).Single().Fiscal);
    }

    /// <summary>What a till sold or gave up before somebody deleted the product is written down with everything that stood in it.</summary>
    [DbFact]
    public async Task A_product_that_is_deleted_meanwhile_stays_in_the_records()
    {
        var (anna, _, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var (order, sale) = (Sale(list, till, ("Kaffee", 3), ("Brötchen", 1)), Sale(list, till, ("Kaffee", 2)));
        await (await StartAsync(anna, order)).AsAsync<FiscalAnswer>();
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}/products/{list.Products.Single(p => p.Name == "Kaffee").Id}")).StatusCode);

        var abort = new FiscalAbortInput { ListId = list.Id, TillId = till, StartedAt = order.StartedAt!.Value, EndedAt = order.SoldAt, Lines = order.Lines };
        Assert.True((await (await anna.PostAsync($"tse/{order.Id}/abort", abort)).AsAsync<FiscalAnswer>()).Fiscal!.IsSigned());
        Assert.True((await SellAsync(anna, sale)).IsSigned());
        Assert.Equal([[("Kaffee", 3, 750L), ("Brötchen", 1, 300L)], [("Kaffee", 2, 500L)]], (await RecordsAsync(list.Id)).Select(r => FiscalService.LinesOf(r).Select(l => (l.Name, l.Quantity, l.TotalCents)).ToArray()));
    }

    /// <summary>A device without a network names the version it knew: whether the security device takes the product is asked of the rate that counts now.</summary>
    [DbFact]
    public async Task An_old_version_is_not_asked_for_its_rate()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        async Task UseAsync(string on) => await DoneAsync(await browser.SubmitAsync("/Tse", new() { ["ListId"] = list.Id.ToString(), ["On"] = on }, "Use"));
        await UseAsync("false");
        var swiss = await ProductAsync(anna, list.Id, "Rösti", 900, 810);
        var path = $"lists/{list.Id}/products/{swiss.Id}";
        var german = await (await anna.PutAsync(path, swiss with { VersionId = Guid.NewGuid(), TaxRate = 700 })).AsAsync<Product>();
        await UseAsync("true");

        Assert.Equal(german with { Color = "#FF0000" }, await (await anna.PutAsync(path, swiss with { Color = "#FF0000" })).AsAsync<Product>());
        await (await anna.PutAsync(path, german with { VersionId = Guid.NewGuid(), TaxRate = 810 })).IsAsync(422, "invalid", "taxRate");
    }

    // ---- without the device --------------------------------------------------------------------------------------------------------------------------------

    [DbFact]
    public async Task Selling_goes_on_without_the_device_and_nothing_is_signed_afterwards()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var open = Sale(list, till, ("Kaffee", 1));
        await (await StartAsync(anna, open)).AsAsync<FiscalAnswer>();

        factory.Tse.IsDown = true;
        var stamp = await SellAsync(anna, open);
        Assert.Equal((FiscalService.NotReached, null, 1L), (stamp.Error, stamp.Signature, stamp.Number));
        var receipt = Plain(await browser.GetStringAsync("/History/" + open.Id));
        Assert.Contains("TSE ausgefallen", receipt, StringComparison.Ordinal);
        Assert.Contains("Nicht erreichbar seit", Plain(await browser.GetStringAsync("/Tse")), StringComparison.Ordinal);

        // the next one does not wait for a device that has just been away
        var calls = factory.Tse.Calls.Count;
        Assert.Equal(FiscalService.NotReached, (await SellAsync(anna, Sale(list, till, ("Kaffee", 1)))).Error);
        Assert.Equal(calls, factory.Tse.Calls.Count);

        // it is back: the next order finds that out, and only the new sale is signed
        factory.Tse.IsDown = false;
        var next = Sale(list, till, ("Kaffee", 1));
        await (await StartAsync(anna, next)).AsAsync<FiscalAnswer>();
        Assert.Equal((true, 3L), (await SellAsync(anna, next) is { } s ? (s.IsSigned(), s.Number) : default));
        Assert.Equal(FiscalService.NotReached, (await anna.SellAsync(open)).Single().Fiscal!.Error);
        var deviceId = (await RecordsAsync(list.Id))[0].Till!.DeviceId;
        var outage = await DbAsync(db => db.Outages.AsNoTracking().SingleAsync(o => o.DeviceId == deviceId));
        Assert.Equal((FiscalService.NotReached, true), (outage.Reason, outage.To >= outage.From));

        // the transaction the device still has open is ended there by the worker, the record stays without a signature
        Assert.Equal("ACTIVE", factory.Tse.DeviceOf(deviceId).Transactions[open.Id].State);
        await DbAsync(db => db.FiscalRecords.ExecuteUpdateAsync(r => r.SetProperty(x => x.UpdateDate, DateTime.UtcNow.AddMinutes(-5))));
        Assert.True(await TidyAsync() > 0);
        Assert.Equal("CANCELLED", factory.Tse.DeviceOf(deviceId).Transactions[open.Id].State);
        var record = (await RecordsAsync(list.Id)).First();
        Assert.Equal((FiscalState.Failed, null, false), (record.State, record.Signature, record.IsPending));
    }

    [DbFact]
    public async Task What_a_till_sold_without_a_connection_is_recorded_with_its_reason()
    {
        var (anna, _, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var alone = Sale(list, till, ("Kaffee", 1));
        alone.TseError = "Keine Verbindung zum Server";
        Assert.Equal("Keine Verbindung zum Server", (await SellAsync(anna, alone)).Error);

        // an old app says nothing: what it sends long after it was sold is not signed either
        var late = Sale(list, till, ("Kaffee", 1));
        (late.SoldAt, late.StartedAt) = (late.SoldAt.AddMinutes(-10), late.StartedAt!.Value.AddMinutes(-10));
        Assert.Equal(FiscalService.TooLate, (await SellAsync(anna, late)).Error);

        // a clock that is wrong is not late: the till says what time it thinks it is
        var slow = Sale(list, till, ("Kaffee", 1));
        (slow.SoldAt, slow.StartedAt) = (slow.SoldAt.AddMinutes(-30), slow.StartedAt!.Value.AddMinutes(-30));
        var answer = await (await anna.PostAsync("sales", new SalesInput { Sales = [slow], SentAt = DateTimeOffset.UtcNow.AddMinutes(-30) })).AsAsync<SalesAnswer>();
        Assert.True(answer.Results.Single().Fiscal!.IsSigned());
        Assert.Equal(3, (await RecordsAsync(list.Id)).Count);

        // the cash of a shift: one that was begun without a connection, and one at a till with a wrong clock
        var before = DateTimeOffset.UtcNow.AddMinutes(-30);
        var shift = await (await anna.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list.Id, OpeningCents = 5000, OpenedAt = before, TillId = till })).AsAsync<Shift>(HttpStatusCode.Created);
        await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 5000, ClosedAt = before, TillId = till, SentAt = before })).AsAsync<Shift>();
        Assert.Equal([(FiscalKind.CashIn, FiscalService.TooLate), (FiscalKind.CashOut, null)], (await RecordsAsync(list.Id)).Skip(3).Select(r => (r.Kind, r.Error)));
    }

    [DbFact]
    public async Task An_answer_that_got_lost_signs_nothing_twice()
    {
        var (anna, _, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        var deviceId = (await RecordsAsync(list.Id))[0].Till!.DeviceId;

        // the beginning was heard, its answer was not: the end finds it
        var sale = Sale(list, till, ("Kaffee", 1));
        factory.Tse.LosesNextAnswer = true;
        Assert.Null((await (await StartAsync(anna, sale)).AsAsync<FiscalAnswer>()).Fiscal!.Transaction);
        await (await StartAsync(anna, sale)).AsAsync<FiscalAnswer>();
        await factory.WithAsync(s => { s.GetRequiredService<TseGate>().Answered(deviceId); return Task.FromResult(0); });
        Assert.Equal((true, 2L), (await SellAsync(anna, sale) is { } s ? (s.IsSigned(), s.Transaction) : default));

        // the server went down between the end and the disk: the worker takes over what the device has
        await DbAsync(db => db.FiscalRecords.Where(r => r.Id == sale.Id).ExecuteUpdateAsync(r => r.SetProperty(x => x.State, FiscalState.Open).SetProperty(x => x.Signature, (string?)null).SetProperty(x => x.UpdateDate, DateTime.UtcNow.AddMinutes(-5))));
        await DbAsync(db => db.Sales.Where(x => x.Id == sale.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Stamp, "{\"error\":\"Signatur steht aus\"}")));
        await TidyAsync();
        Assert.True((await anna.FeedAsync(list.Id)).Sales.Single(x => x.Id == sale.Id).Fiscal!.IsSigned());

        // an order whose browser was closed is given up after some hours
        var left = Sale(list, till, ("Kaffee", 1));
        await (await StartAsync(anna, left)).AsAsync<FiscalAnswer>();
        Assert.Equal(0, await TidyAsync());
        await DbAsync(db => db.FiscalRecords.Where(r => r.Id == left.Id).ExecuteUpdateAsync(r => r.SetProperty(x => x.CreateDate, DateTime.UtcNow.AddHours(-7))));
        Assert.Equal(1, await TidyAsync());
        var record = (await RecordsAsync(list.Id)).Single(r => r.Id == left.Id);
        Assert.Equal((FiscalKind.Abort, FiscalState.Signed, 3L), (record.Kind, record.State, record.Number));
        Assert.Equal(3, factory.Tse.DeviceOf(deviceId).Transactions.Count);
    }

    [DbFact]
    public async Task Many_tills_at_once_get_numbers_without_a_gap()
    {
        var (anna, _, list) = await NewAsync("Anna");
        Guid[] tills = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        var stamps = await Task.WhenAll(Enumerable.Range(0, 24).Select(async i =>
        {
            var sale = Sale(list, tills[i % 3], ("Kaffee", 1 + (i % 4)));
            await StartAsync(anna, sale);
            return await SellAsync(anna, sale);
        }));
        Assert.All(stamps, s => Assert.True(s.IsSigned(), s.Error));
        Assert.Equal(3, stamps.GroupBy(s => s.Till).Count());
        Assert.All(stamps.GroupBy(s => s.Till), g => Assert.Equal(Enumerable.Range(1, 8).Select(n => (long?)n), g.Select(s => s.Number).Order()));
        Assert.Equal(24, stamps.Select(s => s.Transaction).Distinct().Count());
    }

    // ---- shifts, closings, the tax office --------------------------------------------------------------------------------------------------------------------

    [DbFact]
    public async Task A_shift_writes_its_cash_down_closes_the_till_and_the_export_holds_to_its_description()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var shift = await (await anna.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list.Id, OpeningCents = 5000, TillId = till })).AsAsync<Shift>(HttpStatusCode.Created);
        var order = Sale(list, till, ("Kaffee", 1));
        await (await anna.PostAsync($"tse/{order.Id}/abort", new FiscalAbortInput { ListId = list.Id, TillId = till, StartedAt = order.StartedAt!.Value, EndedAt = order.SoldAt, Lines = order.Lines })).AsAsync<FiscalAnswer>();
        var sale = Sale(list, till, ("Kaffee", 2), ("Brötchen", 1), ("Cola", 1), ("Cup back", 2));
        sale.ShiftId = shift.Id;
        await SellAsync(anna, sale); // 5.00 + 3.00 + 2.50 − 4.00 = 6.50
        await (await anna.PostAsync($"sales/{sale.Id}/cancel", new CancelInput { Id = Guid.NewGuid(), TillId = till })).AsAsync<Sale>(HttpStatusCode.Created);
        var other = Sale(list, till, ("Brötchen", 3));
        other.ShiftId = shift.Id;
        other.TseError = "Keine Verbindung zum Server; \"offline\"";
        await SellAsync(anna, other); // 9.00
        await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 5850, TillId = till })).AsAsync<Shift>(); // 50 + 9 expected

        var records = await RecordsAsync(list.Id);
        Assert.Equal([(FiscalKind.CashIn, 5000L), (FiscalKind.Abort, 0L), (FiscalKind.Sale, 650L), (FiscalKind.Cancellation, -650L), (FiscalKind.Sale, 900L), (FiscalKind.Difference, -50L), (FiscalKind.CashOut, -5850L)],
            records.Select(r => (r.Kind, r.TotalCents)));
        Assert.Single(records.Select(r => r.ClosingId).Distinct());
        Assert.Equal(1, await DbAsync(db => db.Closings.CountAsync(c => c.TillId == records[0].TillId)));

        var answer = await browser.SubmitAsync("/Tse", [], "Records");
        Assert.Equal("application/zip", answer.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(await answer.Content.ReadAsStreamAsync());
        var files = zip.Entries.ToDictionary(e => e.Name, e =>
        {
            using var reader = new StreamReader(e.Open(), new UTF8Encoding(false, throwOnInvalidBytes: true));
            return reader.ReadToEnd();
        });
        var index = XDocument.Parse(files["index.xml"].TrimStart('\uFEFF'));
        Assert.Contains("<!ELEMENT DataSet", files["gdpdu-01-09-2004.dtd"], StringComparison.Ordinal);
        var tables = index.Descendants("Table").ToList();
        Assert.Equal(20, tables.Count);
        Assert.Equal(tables.Select(t => (string)t.Element("URL")!).Order(), files.Keys.Where(k => k.EndsWith(".csv", StringComparison.Ordinal)).Order());

        // every file has the columns of the description, texts in quotes, numbers with a comma, and no text is too long
        var rows = new Dictionary<string, List<Dictionary<string, string>>>();
        foreach (var table in tables)
        {
            var columns = table.Descendants("VariableColumn").Select(c => (Name: (string)c.Element("Name")!, Number: c.Element("Numeric"), Max: (int?)c.Element("MaxLength"))).ToList();
            var lines = files[(string)table.Element("URL")!].Split("\r\n");
            Assert.Equal(string.Join(';', columns.Select(c => c.Name)), lines[0]);
            Assert.Equal(string.Empty, lines[^1]);
            rows[(string)table.Element("URL")!] = [.. lines[1..^1].Select(line =>
            {
                var cells = Regex.Matches(line, "(?:^|;)(\"(?:[^\"]|\"\")*\"|[^\";]*)").Select(m => m.Groups[1].Value).ToList();
                Assert.Equal(columns.Count, cells.Count);
                for (var i = 0; i < cells.Count; i++)
                {
                    if (columns[i].Number is { } number)
                    {
                        Assert.Matches((int?)number.Element("Accuracy") is { } d and > 0 ? $"^(-?\\d+,\\d{{{d}}})?$" : "^(-?\\d+)?$", cells[i]);
                    }
                    else
                    {
                        Assert.Matches("^\".*\"$", cells[i]);
                        Assert.True(cells[i].Length - 2 <= (columns[i].Max ?? int.MaxValue), columns[i].Name);
                    }
                }

                return columns.Zip(cells).ToDictionary(x => x.First.Name, x => (x.Second.StartsWith('"') ? x.Second[1..^1] : x.Second).Replace("\"\"", "\"", StringComparison.Ordinal));
            })];
        }

        decimal Sum(string file, string column) => rows[file].Sum(r => decimal.Parse(r[column].Replace(',', '.'), CultureInfo.InvariantCulture));
        var closing = Assert.Single(rows["cashpointclosing.csv"]);
        Assert.Equal(("1", "7", "2.4", "TSV Musterstadt e. V.", "DEU", "0,00"), (closing["Z_START_ID"], closing["Z_ENDE_ID"], closing["TAXONOMIE_VERSION"], closing["NAME"], closing["LAND"], closing["Z_SE_BARZAHLUNGEN"]));
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7"], rows["transactions.csv"].Select(r => r["BON_NR"]));
        Assert.Equal(["Beleg", "AVBelegabbruch", "Beleg", "Beleg", "Beleg", "Beleg", "Beleg"], rows["transactions.csv"].Select(r => r["BON_TYP"]));
        Assert.Equal(["4"], rows["transactions.csv"].Where(r => r["BON_STORNO"] == "1").Select(r => r["BON_ID"]));
        Assert.Equal(("4", "3", "Transaktion", records[0].Till!.Serial), rows["references.csv"].Select(r => (r["BON_ID"], r["REF_BON_ID"], r["REF_TYP"], r["REF_Z_KASSE_ID"])).Single());
        Assert.Equal(["50,00", "0,00", "6,50", "-6,50", "9,00", "-0,50", "-58,50"], rows["transactions.csv"].Select(r => r["UMS_BRUTTO"]));

        // the sums of the closing are those of its receipts, however one adds them up
        Assert.Equal((0m, 0m, 0m), (Sum("payment.csv", "Z_ZAHLART_BETRAG"), Sum("datapayment.csv", "BASISWAEH_BETRAG"), Sum("businesscases.csv", "Z_UMS_BRUTTO")));
        Assert.Equal(Sum("transactions.csv", "UMS_BRUTTO"), Sum("transactions_vat.csv", "BON_BRUTTO"));
        Assert.Equal(Sum("businesscases.csv", "Z_UMS_BRUTTO"), Sum("businesscases.csv", "Z_UMS_NETTO") + Sum("businesscases.csv", "Z_UST"));
        Assert.Equal(["DifferenzSollIst", "Geldtransit", "PfandRueckzahlung", "Umsatz", "Umsatz", "Umsatz"], rows["businesscases.csv"].Select(r => r["GV_TYP"]));
        var coffee = rows["lines_vat.csv"].First(r => r["BON_ID"] == "3" && r["UST_SCHLUESSEL"] == "1");
        Assert.Equal(("5,00000", "4,20168", "0,79832"), (coffee["POS_BRUTTO"], coffee["POS_NETTO"], coffee["POS_UST"]));
        Assert.Equal([("1", "19,00"), ("2", "7,00"), ("6", "0,00")], rows["vat.csv"].Select(r => (r["UST_SCHLUESSEL"], r["UST_SATZ"])));

        // what the device said, and why it said nothing
        var tse = rows["transactions_tse.csv"].ToDictionary(r => r["BON_ID"]);
        Assert.Equal((records[2].Signature, "Kassenbeleg-V1", records[2].Counter.ToString(), string.Empty), (tse["3"]["TSE_TA_SIG"], tse["3"]["TSE_TA_VORGANGSART"], tse["3"]["TSE_TA_SIGZ"], tse["3"]["TSE_TA_FEHLER"]));
        Assert.Matches("^\\d{4}-\\d\\d-\\d\\dT\\d\\d:\\d\\d:\\d\\d\\.\\d{3}Z$", tse["3"]["TSE_TA_ENDE"]);
        Assert.Equal((string.Empty, "Keine Verbindung zum Server; \"offline\""), (tse["5"]["TSE_TA_SIG"], tse["5"]["TSE_TA_FEHLER"]));
        var device = Assert.Single(rows["tse.csv"]);
        Assert.Equal((records[0].Till!.Device!.Serial, "ecdsa-plain-SHA256", "unixTime", "UTF-8"), (device["TSE_SERIAL"], device["TSE_SIG_ALGO"], device["TSE_ZEITFORMAT"], device["TSE_PD_ENCODING"]));
        Assert.Equal(records[0].Till!.Device!.Certificate, string.Concat(device.Where(c => c.Key.StartsWith("TSE_ZERTIFIKAT_", StringComparison.Ordinal)).Select(c => c.Value)));

        // the days: nothing of yesterday
        var yesterday = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.SubmitAsync("/Tse", new() { ["from"] = yesterday, ["to"] = yesterday }, "Records")).StatusCode);
    }

    [DbFact]
    public async Task The_day_closes_itself_and_new_data_of_the_business_close_before()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        Assert.Equal(0, await factory.WithAsync(s => s.GetRequiredService<ClosingService>().CloseOldAsync()));
        await DbAsync(db => db.FiscalRecords.Where(r => r.ListId == list.Id).ExecuteUpdateAsync(r => r.SetProperty(x => x.EndedAt, DateTime.UtcNow.AddDays(-1))));
        Assert.Equal(1, await factory.WithAsync(s => s.GetRequiredService<ClosingService>().CloseOldAsync()));

        await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        await DoneAsync(await browser.SubmitAsync("/Tse", new(Business) { ["Street"] = "Neue Straße 2" }, "Business"));
        await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        Assert.Contains("Noch offene Vorgänge: 1", Plain(await browser.GetStringAsync("/Tse")), StringComparison.Ordinal);
        await DoneAsync(await browser.SubmitAsync("/Tse", [], "Close"));
        var closings = await DbAsync(db => db.Closings.AsNoTracking().Where(c => c.Till!.Device!.OwnerId == anna.PersonId).OrderBy(c => c.Number).ToListAsync());
        Assert.Equal([(1, "Am Sportplatz 1"), (2, "Am Sportplatz 1"), (3, "Neue Straße 2")], closings.Select(c => (c.Number, ClosingService.MasterOf(c).Street)));
    }

    [DbFact]
    public async Task Another_device_takes_over_and_the_data_of_both_can_be_had()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var till = Guid.NewGuid();
        var before = await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        var old = (await RecordsAsync(list.Id)).Single().Till!.DeviceId;
        await DoneAsync(await browser.SubmitAsync("/Tse", [], "Replace"));
        var after = await SellAsync(anna, Sale(list, till, ("Kaffee", 1)));
        Assert.True(after.IsSigned());
        Assert.NotEqual(before.Device, after.Device);
        Assert.NotEqual(before.Till, after.Till); // the number of a till at a device is never used twice

        var asked = await browser.SubmitAsync("/Tse", new() { ["Device"] = old.ToString() }, "Data");
        Assert.Equal(HttpStatusCode.Redirect, asked.StatusCode);
        var page = await browser.GetStringAsync(asked.Headers.Location!.ToString().Split('#')[0]);
        var file = await browser.GetAsync(WebUtility.HtmlDecode(Regex.Match(page, "href=\"([^\"]*handler=Data[^\"]*)\"").Groups[1].Value));
        Assert.Equal(("application/x-tar", "TAR of " + old), (file.Content.Headers.ContentType!.MediaType, await file.Content.ReadAsStringAsync()));

        var stranger = await factory.SignedInAsync((await factory.PersonAsync("Other" + Guid.NewGuid().ToString("N")[..6])).Email);
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.SubmitAsync("/Tse", new() { ["Device"] = old.ToString() }, "Data")).StatusCode);
        Assert.DoesNotContain("handler=Data", await stranger.GetStringAsync("/Tse"), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_records_stay_when_the_list_goes_and_go_with_the_account()
    {
        var (anna, browser, list) = await NewAsync("Anna");
        var sale = Sale(list, Guid.NewGuid(), ("Kaffee", 1));
        await SellAsync(anna, sale);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}?sales=true")).StatusCode);
        Assert.Equal("Sommerfest", (await RecordsAsync(list.Id)).Single().ListName);
        Assert.Equal("application/zip", (await browser.SubmitAsync("/Tse", [], "Records")).Content.Headers.ContentType!.MediaType);

        await factory.WithAsync(async s =>
        {
            await s.GetRequiredService<PeopleService>().EraseAsync(anna.PersonId);
            return 0;
        });
        Assert.Empty(await RecordsAsync(list.Id));
        Assert.Equal((0, 0, 0), await DbAsync(async db => (await db.Businesses.CountAsync(b => b.OwnerId == anna.PersonId), await db.Devices.CountAsync(d => d.OwnerId == anna.PersonId), await db.Closings.CountAsync(c => c.Till!.Device!.OwnerId == anna.PersonId))));
    }
}
