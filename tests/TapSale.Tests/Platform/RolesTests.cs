using System.Net;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>Who may do what, per call (docs/APP-API.md "Roles"): a stranger finds nothing, a seller sells and sees the own sales, a manager runs the list, the owner shares and deletes it.</summary>
public sealed class RolesTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private async Task<AppClient> NewAsync(string name, UserRole role = UserRole.User) => await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6], role);

    private sealed record Scene(AppClient Owner, AppClient Manager, AppClient Seller, AppClient Stranger, SaleList List, SaleInput OwnersSale, Shift OwnersShift, Guid Picture);

    private async Task<Scene> SceneAsync()
    {
        var (owner, manager, seller, stranger) = (await NewAsync("Anna"), await NewAsync("Max"), await NewAsync("Sara"), await NewAsync("Udo", UserRole.Admin));
        var list = await owner.ListAsync();
        var category = new Category { Id = Guid.NewGuid(), Name = "Drinks" };
        await (await owner.PutAsync($"lists/{list.Id}/categories/{category.Id}", category)).AsAsync<Category>();
        var picture = (await (await owner.PutBytesAsync($"lists/{list.Id}/products/{list.Products[0].Id}/image", Png)).AsAsync<Product>()).ImageId!.Value;
        await owner.ShareAsync(list.Id, manager, ListRole.Manager);
        await owner.ShareAsync(list.Id, seller, ListRole.Seller);
        var shift = await owner.OpenShiftAsync(list.Id);
        var sale = AppClient.Sale(list, shift: shift.Id);
        await owner.SellAsync(sale);
        return new Scene(owner, manager, seller, stranger, (await owner.ReadAsync<ListsAnswer>("lists")).Lists.Single(), sale, shift, picture);
    }

    /// <summary>Every call that names a list, a sale, a shift or a picture, as the person who may do the most would send it.</summary>
    private static IEnumerable<(string What, Func<AppClient, Task<HttpResponseMessage>> Send, ListRole Needs)> Calls(Scene s)
    {
        var list = $"lists/{s.List.Id}";
        var product = s.List.Products[1];
        var category = s.List.Categories[0];
        yield return ("feed", c => c.GetAsync($"{list}/feed"), ListRole.Seller);
        yield return ("image", c => c.GetAsync($"images/{s.Picture}"), ListRole.Seller);
        yield return ("rename the list", c => c.PutAsync(list, new ListInput { Name = "Mine" }), ListRole.Manager);
        yield return ("category", c => c.PutAsync($"{list}/categories/{category.Id}", category with { Name = "X" }), ListRole.Manager);
        yield return ("product", c => c.PutAsync($"{list}/products/{product.Id}", product with { SortOrder = 5 }), ListRole.Manager);
        yield return ("order", c => c.PutAsync($"{list}/order", new OrderInput { Products = [product.Id] }), ListRole.Manager);
        yield return ("put a picture", c => c.PutBytesAsync($"{list}/products/{product.Id}/image", Png), ListRole.Manager);
        yield return ("delete a picture", c => c.DeleteAsync($"{list}/products/{product.Id}/image"), ListRole.Manager);
        yield return ("members", c => c.GetAsync($"{list}/members"), ListRole.Manager);
        yield return ("cancel", c => c.PostAsync($"sales/{s.OwnersSale.Id}/cancel", new CancelInput { Id = Guid.NewGuid() }), ListRole.Manager);
        yield return ("delete a product", c => c.DeleteAsync($"{list}/products/{product.Id}"), ListRole.Manager);
        yield return ("delete a category", c => c.DeleteAsync($"{list}/categories/{category.Id}"), ListRole.Manager);
        yield return ("share", c => c.PostAsync($"{list}/members", new MemberInput { Person = s.Stranger.Email, Role = ListRole.Seller }), ListRole.Owner);
        yield return ("change a role", c => c.PutAsync($"{list}/members/{s.Seller.Id}", new MemberInput { Role = ListRole.Manager }), ListRole.Owner);
        yield return ("take the list back", c => c.DeleteAsync($"{list}/members/{(c == s.Seller ? s.Manager : s.Seller).Id}"), ListRole.Owner);
        yield return ("delete the list", c => c.DeleteAsync($"{list}?sales=true"), ListRole.Owner);
    }

    /// <summary>An administrator of the server is a stranger too: accounts are theirs, lists are not.</summary>
    [DbFact]
    public async Task A_stranger_finds_nothing_whatever_they_call()
    {
        var s = await SceneAsync();
        foreach (var (what, send, _) in Calls(s))
        {
            var answer = await send(s.Stranger);
            Assert.True(answer.StatusCode == HttpStatusCode.NotFound, $"{what}: {(int)answer.StatusCode}");
            await answer.IsAsync(404, "not_found");
        }

        Assert.Empty((await s.Stranger.ReadAsync<ListsAnswer>("lists")).Lists);
        Assert.Equal(SaleErrors.ListUnknown, (await s.Stranger.SellAsync(AppClient.Sale(s.List)))[0].Error);
        await (await s.Stranger.PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = s.List.Id })).IsAsync(404, "not_found");
        await (await s.Stranger.PostAsync($"shifts/{s.OwnersShift.Id}/close", new ShiftCloseInput { CountedCents = 0 })).IsAsync(404, "not_found");

        // and nothing changed
        var now = (await s.Owner.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Equal((s.List.Revision, s.List.Name, 2), (now.Revision, now.Name, now.MemberCount));
    }

    [DbFact]
    public async Task A_seller_sells_and_nothing_else_a_manager_does_not_share()
    {
        var s = await SceneAsync();
        foreach (var (what, send, needs) in Calls(s))
        {
            // a sale of somebody else is not even there for a seller
            if (what == "cancel")
            {
                await (await send(s.Seller)).IsAsync(404, "not_found");
            }
            else if (needs != ListRole.Seller)
            {
                var answer = await send(s.Seller);
                Assert.True(answer.StatusCode == HttpStatusCode.Forbidden, $"seller, {what}: {(int)answer.StatusCode}");
                await answer.IsAsync(403, "forbidden");
            }
        }

        var own = AppClient.Sale(s.List);
        await s.Seller.SellAsync(own);
        await (await s.Seller.PostAsync($"sales/{own.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })).IsAsync(403, "forbidden");

        foreach (var (what, send, needs) in Calls(s))
        {
            var answer = await send(s.Manager);
            Assert.True(needs == ListRole.Owner ? answer.StatusCode == HttpStatusCode.Forbidden : answer.IsSuccessStatusCode, $"manager, {what}: {(int)answer.StatusCode}");
        }

        // nobody closes the shift of somebody else
        await (await s.Manager.PostAsync($"shifts/{s.OwnersShift.Id}/close", new ShiftCloseInput { CountedCents = 0 })).IsAsync(403, "forbidden");
        foreach (var (what, send, _) in Calls(s))
        {
            // the product and the category are gone by now; everything else is the owner's to do
            var answer = await send(s.Owner);
            Assert.True(answer.IsSuccessStatusCode || answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict, $"owner, {what}: {(int)answer.StatusCode}");
        }

        Assert.Empty((await s.Owner.ReadAsync<ListsAnswer>("lists")).Lists);
    }

    [DbFact]
    public async Task A_seller_sees_the_own_sales_and_shifts_and_what_others_cancelled_of_them()
    {
        var s = await SceneAsync();
        var shift = await s.Seller.OpenShiftAsync(s.List.Id, 5000);
        var (one, two) = (AppClient.Sale(s.List, shift: shift.Id), AppClient.Sale(s.List, shift: shift.Id));
        await s.Seller.SellAsync(one, two);
        await s.Manager.PostAsync($"sales/{one.Id}/cancel", new CancelInput { Id = Guid.NewGuid() });

        var mine = (await s.Seller.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Equal((ListRole.Seller, SaleScope.Own), (mine.Role, mine.Scope));
        var feed = await s.Seller.FeedAsync(s.List.Id);
        Assert.DoesNotContain(feed.Sales, x => x.Id == s.OwnersSale.Id);
        Assert.Equal(3, feed.Sales.Count);
        Assert.Equal(shift.Id, Assert.Single(feed.Shifts).Id);
        Assert.Equal(5250, ShiftRules.Expected(shift, feed.Sales));

        var all = await s.Manager.FeedAsync(s.List.Id);
        Assert.Equal((4, 2), (all.Sales.Count, all.Shifts.Count));
    }

    [DbFact]
    public async Task A_member_leaves_and_the_role_decides_from_the_next_call_on()
    {
        var s = await SceneAsync();
        await (await s.Owner.PutAsync($"lists/{s.List.Id}/members/{s.Manager.Id}", new MemberInput { Role = ListRole.Seller })).AsAsync<ListMember>();
        await (await s.Manager.PutAsync($"lists/{s.List.Id}", new ListInput { Name = "X" })).IsAsync(403, "forbidden");

        Assert.Equal(HttpStatusCode.NoContent, (await s.Seller.DeleteAsync($"lists/{s.List.Id}/members/{s.Seller.Id}")).StatusCode);
        Assert.Empty((await s.Seller.ReadAsync<ListsAnswer>("lists")).Lists);
        await (await s.Seller.GetAsync($"images/{s.Picture}")).IsAsync(404, "not_found");

        // the owner cannot leave the own list, nobody is added twice, and an unknown person is not named
        Assert.False((await s.Owner.DeleteAsync($"lists/{s.List.Id}/members/{s.Owner.Id}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Owner.PostAsync($"lists/{s.List.Id}/members", new MemberInput { Person = s.Manager.Email, Role = ListRole.Seller })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Owner.PostAsync($"lists/{s.List.Id}/members", new MemberInput { Person = "nobody@example.com", Role = ListRole.Seller })).StatusCode);
    }

    /// <summary>The ids of one list open nothing at another one the person does own.</summary>
    [DbFact]
    public async Task Nothing_reaches_across_two_lists()
    {
        var s = await SceneAsync();
        var mine = await s.Stranger.ListAsync("Mine");
        await (await s.Stranger.PutAsync($"lists/{mine.Id}/products/{s.List.Products[0].Id}", s.List.Products[0])).IsAsync(404, "not_found");
        await (await s.Stranger.DeleteAsync($"lists/{mine.Id}/products/{s.List.Products[0].Id}")).IsAsync(404, "not_found");
        await (await s.Stranger.PutAsync($"lists/{mine.Id}/categories/{s.List.Categories[0].Id}", s.List.Categories[0])).IsAsync(404, "not_found");
        Assert.Null((await (await s.Stranger.PutAsync($"lists/{mine.Id}/products/{mine.Products[0].Id}", mine.Products[0] with { CategoryId = s.List.Categories[0].Id })).AsAsync<Product>()).CategoryId);
        Assert.Equal(SaleErrors.ProductUnknown, (await s.Stranger.SellAsync(AppClient.Sale(s.List) with { ListId = mine.Id }))[0].Error);
        Assert.Equal(SaleErrors.ShiftUnknown, (await s.Stranger.SellAsync(AppClient.Sale(mine, shift: s.OwnersShift.Id)))[0].Error);
        Assert.Equal(HttpStatusCode.OK, (await s.Owner.GetAsync($"lists/{s.List.Id}/feed")).StatusCode);
    }

    /// <summary>The pages decide the same way.</summary>
    [DbFact]
    public async Task The_pages_of_a_list_open_for_whom_the_calls_do()
    {
        var s = await SceneAsync();
        var paths = new[] { $"/Lists/{s.List.Id}", $"/Lists/{s.List.Id}/Categories", $"/Lists/{s.List.Id}/Sharing", $"/Lists/{s.List.Id}/Settings", $"/Lists/{s.List.Id}/Product/{s.List.Products[0].Id}", $"/Lists/{s.List.Id}/Category/{s.List.Categories[0].Id}", $"/History/{s.OwnersSale.Id}" };
        async Task<HttpStatusCode[]> OpenAsync(AppClient who)
        {
            using var browser = await factory.SignedInAsync(who.Email);
            var answers = new List<HttpStatusCode>();
            foreach (var path in paths)
            {
                answers.Add((await browser.GetAsync(path)).StatusCode);
            }

            return [.. answers];
        }

        const HttpStatusCode ok = HttpStatusCode.OK, no = HttpStatusCode.Forbidden, none = HttpStatusCode.NotFound;
        Assert.Equal([ok, ok, ok, ok, ok, ok, ok], await OpenAsync(s.Manager));
        Assert.Equal([ok, no, no, no, no, no, none], await OpenAsync(s.Seller));
        Assert.Equal([none, none, none, none, none, none, none], await OpenAsync(s.Stranger));

        // the buttons of the owner are not a manager's, and posting without them helps nobody
        using var manager = await factory.SignedInAsync(s.Manager.Email);
        Assert.DoesNotContain("handler=Remove", await manager.GetStringAsync(paths[2]), StringComparison.Ordinal);
        var removed = await manager.SubmitAsync(paths[3], new() { ["Member"] = s.Seller.Id }, marker: "<form class=\"mat-form\"");
        Assert.NotEqual(HttpStatusCode.InternalServerError, removed.StatusCode);
        Assert.Equal(2, (await s.Owner.ReadAsync<ListsAnswer>("lists")).Lists.Single().MemberCount);
    }
}
