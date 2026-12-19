using System.Collections.Concurrent;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>Sales, cancellations and shifts: REVIEW 1, 3, 4, 7 and 8, against real PostgreSQL, also at the same moment.</summary>
public sealed class SalesTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private async Task<AppClient> NewAsync(string name) => await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);

    /// <summary>REVIEW 3: one sale the server cannot take held up every later one.</summary>
    [DbFact]
    public async Task A_refused_sale_holds_up_none_of_the_others()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var good = AppClient.Sale(list);
        var results = await anna.SellAsync(
            AppClient.Sale(list) with { Lines = [new SaleLineInput { ProductId = Guid.NewGuid(), VersionId = Guid.NewGuid(), Quantity = 1 }] },
            good,
            AppClient.Sale(list) with { TotalCents = 1 },
            AppClient.Sale(list) with { TenderedCents = 1 },
            AppClient.Sale(list) with { ListId = Guid.NewGuid() },
            AppClient.Sale(list) with { ShiftId = Guid.NewGuid() },
            AppClient.Sale(list) with { SoldAt = DateTimeOffset.UtcNow.AddDays(2) },
            AppClient.Sale(list) with { Lines = [] },
            AppClient.Sale(list, quantity: 2));

        Assert.Equal(
            [SaleErrors.ProductUnknown, null, SaleErrors.TotalMismatch, SaleErrors.InsufficientCash, SaleErrors.ListUnknown, SaleErrors.ShiftUnknown, SaleErrors.Invalid, SaleErrors.Invalid, null],
            results.Select(r => r.Error));
        Assert.All(results.Where(r => r.State == SaleState.Refused), r => Assert.NotEmpty(r.Message!));
        Assert.Equal(good.Id, results[1].Id);
        Assert.Equal(2, (await anna.FeedAsync(list.Id)).Sales.Count);
    }

    /// <summary>REVIEW 1: more than a hundred at once are no batch; the till sends them in portions.</summary>
    [DbFact]
    public async Task A_batch_holds_a_hundred_sales()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var sales = Enumerable.Range(0, 101).Select(_ => AppClient.Sale(list)).ToArray();
        await (await anna.PostAsync("sales", new SalesInput { Sales = [.. sales] })).IsAsync(400, "invalid_body");
        Assert.All(await anna.SellAsync(sales[..100]), r => Assert.Equal(SaleState.Accepted, r.State));
        Assert.Equal(SaleState.Accepted, (await anna.SellAsync(sales[100..]))[0].State);
        Assert.Equal(101, (await anna.FeedAsync(list.Id)).Sales.Count);
    }

    [DbFact]
    public async Task The_same_batch_twice_at_the_same_moment_is_stored_once()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var sales = Enumerable.Range(0, 40).Select(_ => AppClient.Sale(list)).ToArray();
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => anna.SellAsync(sales)));
        for (var i = 0; i < sales.Length; i++)
        {
            Assert.Equal(1, answers.Count(a => a[i].State == SaleState.Accepted));
            Assert.Equal(3, answers.Count(a => a[i].State == SaleState.Duplicate));
        }

        Assert.Equal(40, (await anna.FeedAsync(list.Id)).Sales.Count);
        Assert.All(await anna.SellAsync(sales), r => Assert.Equal(SaleState.Duplicate, r.State));
    }

    [DbFact]
    public async Task An_id_that_belongs_to_another_sale_is_taken()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        var bens = await ben.ListAsync();
        var sale = AppClient.Sale(list);
        await anna.SellAsync(sale);
        Assert.Equal(SaleErrors.IdTaken, (await ben.SellAsync(AppClient.Sale(bens) with { Id = sale.Id }))[0].Error);
        Assert.Equal(SaleErrors.IdTaken, (await anna.SellAsync(AppClient.Sale(list, quantity: 2) with { Id = sale.Id }))[0].Error);

        // also when both lists ask for it at the same moment
        for (var i = 0; i < 5; i++)
        {
            var id = Guid.NewGuid();
            var both = await Task.WhenAll(anna.SellAsync(AppClient.Sale(list) with { Id = id }), ben.SellAsync(AppClient.Sale(bens) with { Id = id }));
            Assert.Equal([null, SaleErrors.IdTaken], both.Select(b => b[0].Error).Order());
        }
    }

    [DbFact]
    public async Task The_server_computes_names_prices_and_change()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var cup = list.Products.Single(p => p.Name == "Cup back");
        var sale = AppClient.Sale(list, quantity: 2) with { TenderedCents = 1000, TotalCents = 300 };
        sale.Lines.Add(new SaleLineInput { ProductId = cup.Id, VersionId = cup.VersionId, Quantity = 1 });
        var payout = AppClient.Sale(list, quantity: 3, product: "Cup back") with { TenderedCents = 500 };
        await anna.SellAsync(sale, payout);

        var feed = (await anna.FeedAsync(list.Id)).Sales;
        Assert.Equal(700, feed[0].ChangeCents);
        Assert.Equal(["Cola", "Cup back"], feed[0].Lines.Select(l => l.Name));
        Assert.Equal([500, -200], feed[0].Lines.Select(l => l.TotalCents));
        Assert.Equal(anna.Name + "-PC", feed[0].Device);
        Assert.Equal(anna.Name, feed[0].Seller.Name);
        Assert.Equal(-600, feed[1].TotalCents);
        Assert.Null(feed[1].TenderedCents);
        Assert.Null(feed[1].ChangeCents);
    }

    /// <summary>REVIEW 4: an offline sale went into the shift that was open when it arrived.</summary>
    [DbFact]
    public async Task A_sale_counts_in_the_shift_it_was_sold_in()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-5);
        var first = await anna.OpenShiftAsync(list.Id, 5000, start);
        var offline = AppClient.Sale(list, shift: first.Id, at: start.AddHours(1));
        await (await anna.PostAsync($"shifts/{first.Id}/close", new ShiftCloseInput { CountedCents = 5250, ClosedAt = start.AddHours(2) })).AsAsync<Shift>();
        var second = await anna.OpenShiftAsync(list.Id, 0, start.AddHours(3));
        var without = AppClient.Sale(list);

        var results = await anna.SellAsync(offline, AppClient.Sale(list, shift: second.Id), without, AppClient.Sale(list, shift: first.Id, at: start.AddHours(4)));
        Assert.Equal([null, null, null, SaleErrors.ShiftUnknown], results.Select(r => r.Error));
        var sales = (await anna.FeedAsync(list.Id)).Sales.ToDictionary(s => s.Id, s => s.ShiftId);
        Assert.Equal(first.Id, sales[offline.Id]);
        Assert.Null(sales[without.Id]); // the open shift does not take what does not name it

        // nobody sells into the shift of somebody else
        var ben = await NewAsync("Ben");
        await anna.ShareAsync(list.Id, ben, ListRole.Manager);
        Assert.Equal(SaleErrors.ShiftUnknown, (await ben.SellAsync(AppClient.Sale(list, shift: second.Id)))[0].Error);
    }

    /// <summary>A shift the server never opened (its opening was refused, or never arrived): the sale is refused, and the same sale without the shift is taken, once.</summary>
    [DbFact]
    public async Task A_sale_of_an_unknown_shift_is_taken_without_it_under_the_same_id()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        await anna.OpenShiftAsync(list.Id);
        var other = Guid.NewGuid();
        await (await anna.PutAsync($"shifts/{other}", new ShiftInput { ListId = list.Id, OpeningCents = 0 })).IsAsync(409, "shift_open");

        var sale = AppClient.Sale(list, shift: other);
        for (var i = 0; i < 2; i++)
        {
            var refused = (await anna.SellAsync(sale))[0];
            Assert.Equal((sale.Id, SaleState.Refused, SaleErrors.ShiftUnknown), (refused.Id, refused.State, refused.Error));
        }

        Assert.Empty((await anna.FeedAsync(list.Id)).Sales);
        Assert.Equal(SaleState.Accepted, (await anna.SellAsync(sale with { ShiftId = null }))[0].State);
        Assert.Equal(SaleState.Duplicate, (await anna.SellAsync(sale with { ShiftId = null }))[0].State);
        var stored = Assert.Single((await anna.FeedAsync(list.Id)).Sales);
        Assert.Equal(sale.Id, stored.Id);
        Assert.Null(stored.ShiftId);
    }

    /// <summary>REVIEW 7: two taps at once booked two cancellations.</summary>
    [DbFact]
    public async Task A_sale_is_cancelled_once_also_by_many_at_the_same_moment()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var sale = AppClient.Sale(list, quantity: 2);
        await anna.SellAsync(sale);
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => anna.PostAsync($"sales/{sale.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })));
        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        await answers.First(a => a.StatusCode == HttpStatusCode.Conflict).IsAsync(409, "already_cancelled");

        var cancellation = await answers.Single(a => a.StatusCode == HttpStatusCode.Created).AsAsync<Sale>(HttpStatusCode.Created);
        Assert.Equal(-500, cancellation.TotalCents);
        Assert.Equal(sale.Id, cancellation.OriginalId);

        // the same call again – its answer was lost – finds it done
        Assert.Equal(cancellation.Id, (await (await anna.PostAsync($"sales/{sale.Id}/cancel", new CancelInput { Id = cancellation.Id })).AsAsync<Sale>()).Id);
        await (await anna.PostAsync($"sales/{cancellation.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })).IsAsync(409, "already_cancelled");
        await (await anna.PostAsync($"sales/{Guid.NewGuid()}/cancel", new CancelInput { Id = Guid.NewGuid() })).IsAsync(404, "not_found");
        Assert.Equal(0, (await anna.FeedAsync(list.Id)).Sales.Sum(s => s.TotalCents));
    }

    /// <summary>REVIEW 7: a cancellation changed the totals of a shift that was counted and closed.</summary>
    [DbFact]
    public async Task A_closed_shift_stays_as_it_was_counted()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var shift = await anna.OpenShiftAsync(list.Id);
        var (one, two) = (AppClient.Sale(list, shift: shift.Id), AppClient.Sale(list, shift: shift.Id));
        await anna.SellAsync(one, two);
        var open = await (await anna.PostAsync($"sales/{one.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })).AsAsync<Sale>(HttpStatusCode.Created);
        Assert.Equal(shift.Id, open.ShiftId);
        await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 10250 })).AsAsync<Shift>();

        var none = await (await anna.PostAsync($"sales/{two.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })).AsAsync<Sale>(HttpStatusCode.Created);
        Assert.Null(none.ShiftId);
        Assert.Equal(10250, ShiftRules.Expected(shift, (await anna.FeedAsync(list.Id)).Sales));

        // closing it again with the same values is done, with others a conflict
        Assert.Equal(10250, (await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 10250 })).AsAsync<Shift>()).CountedCents);
        await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 1 })).IsAsync(409, "shift_closed");
    }

    /// <summary>REVIEW 8: two open shifts of one person at one list were possible, and the shift page answered 500 for good.</summary>
    [DbFact]
    public async Task A_person_has_one_open_shift_at_a_list()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => anna.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list.Id, OpeningCents = 100 })));
        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        await answers.First(a => a.StatusCode != HttpStatusCode.Created).IsAsync(409, "shift_open");
        var shift = await answers.Single(a => a.StatusCode == HttpStatusCode.Created).AsAsync<Shift>(HttpStatusCode.Created);
        Assert.Equal(shift.Id, (await (await anna.PutAsync($"shifts/{shift.Id}", new ShiftInput { ListId = list.Id, OpeningCents = 100 })).AsAsync<Shift>()).Id);

        // the database holds it too, whatever the code does
        await Assert.ThrowsAsync<DbUpdateException>(() => factory.WithAsync(async services =>
        {
            var db = services.GetRequiredService<TapSaleDb>();
            db.Shifts.Add(new ShiftRow { Id = Guid.NewGuid(), ListId = list.Id, SellerId = anna.PersonId, OpenedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        }));

        // another list, and the same one after closing
        await anna.OpenShiftAsync((await anna.ListAsync("Another")).Id);
        await (await anna.PostAsync($"shifts/{shift.Id}/close", new ShiftCloseInput { CountedCents = 100, Name = " Saturday " })).AsAsync<Shift>();
        await anna.OpenShiftAsync(list.Id);
        await (await anna.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list.Id, OpeningCents = -1 })).IsAsync(422, "invalid", "openingCents");
    }

    /// <summary>The feed under parallel writes: nothing up to "next" is ever missed, whoever reads whenever.</summary>
    [DbFact]
    public async Task The_feed_has_no_gaps_while_many_sell()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        await anna.ShareAsync(list.Id, ben, ListRole.Seller);

        var seen = new HashSet<Guid>();
        using var done = new CancellationTokenSource();
        var reader = Task.Run(async () =>
        {
            var after = 0L;
            while (true)
            {
                var last = done.IsCancellationRequested;
                FeedAnswer feed;
                do
                {
                    feed = await anna.FeedAsync(list.Id, after, 7);
                    Assert.All(feed.Sales, s => Assert.True(s.Revision > after && s.Revision <= feed.Next, $"revision {s.Revision} after {after}, next {feed.Next}"));
                    foreach (var sale in feed.Sales)
                    {
                        Assert.True(seen.Add(sale.Id));
                    }

                    after = feed.Next;
                }
                while (feed.HasMore);
                if (last)
                {
                    return;
                }
            }
        });

        var sent = new ConcurrentBag<Guid>();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            for (var round = 0; round < 6; round++)
            {
                var sales = Enumerable.Range(0, 5).Select(_ => AppClient.Sale(list)).ToArray();
                Assert.All(await (i % 2 == 0 ? anna : ben).SellAsync(sales), r => Assert.Equal(SaleState.Accepted, r.State));
                foreach (var sale in sales)
                {
                    sent.Add(sale.Id);
                }
            }
        }));
        await done.CancelAsync();
        await reader;
        Assert.Equal(180, sent.Count);
        Assert.Equal(sent.Order(), seen.Order());

        var revisions = (await anna.FeedAsync(list.Id)).Sales.Select(s => s.Revision).ToList();
        Assert.Equal(revisions.Order(), revisions);
        Assert.Equal(revisions.Distinct().Count(), revisions.Count);
    }

    [DbFact]
    public async Task The_same_change_at_the_same_moment_is_made_once()
    {
        var anna = await NewAsync("Anna");
        var id = Guid.NewGuid();
        var lists = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => anna.PutAsync($"lists/{id}", new ListInput { Name = "Fair" })));
        Assert.Equal(1, lists.Count(l => l.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, lists.Count(l => l.StatusCode == HttpStatusCode.OK));

        var product = new Product { Id = Guid.NewGuid(), VersionId = Guid.NewGuid(), Name = "Tea", PriceCents = 200 };
        var products = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => anna.PutAsync($"lists/{id}/products/{product.Id}", product)));
        Assert.All(products, p => Assert.Equal(HttpStatusCode.OK, p.StatusCode));
        var list = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Single(list.Products);
        Assert.Equal(2, list.Revision);
    }
}
