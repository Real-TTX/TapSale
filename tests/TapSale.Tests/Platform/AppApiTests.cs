using System.Net;
using System.Text;

namespace TapSale.Tests.Platform;

/// <summary>The calls of the app API as docs/APP-API.md says, against real PostgreSQL.</summary>
public sealed class AppApiTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private async Task<AppClient> NewAsync(string name) => await factory.PersonAsync(name + Guid.NewGuid().ToString("N")[..6]);

    [DbFact]
    public async Task Me_says_who_and_what()
    {
        var anna = await NewAsync("Anna");
        var me = await anna.ReadAsync<MeAnswer>("me");
        Assert.Equal(anna.Id, me.Id);
        Assert.Equal("tapsale", me.Server);
        Assert.Equal("en", me.Language);
        Assert.Equal("Europe/Berlin", me.TimeZone);
        Assert.Equal(100, me.Limits.SalesPerBatch);
        Assert.Equal(5242880, me.Limits.ImageBytes);
        Assert.Equal(["share", "images", "wait", "currency", "tax", "barcode", "receipt", "tse"], me.Features);
    }

    [DbFact]
    public async Task Without_a_token_there_is_401_in_json_and_never_a_page()
    {
        var nobody = factory.Browser();
        await (await nobody.GetAsync("/api/apps/v1/lists")).IsAsync(401, "unauthorized");
        nobody.DefaultRequestHeaders.Authorization = new("Bearer", "tps_wrong");
        await (await nobody.GetAsync("/api/apps/v1/lists")).IsAsync(401, "unauthorized");

        // the cookie of a browser opens the pages, not this API
        var browser = await factory.SignedInAsync();
        await (await browser.GetAsync("/api/apps/v1/lists")).IsAsync(401, "unauthorized");

        // and the token opens no page
        var anna = await NewAsync("Anna");
        Assert.Equal(HttpStatusCode.Redirect, (await anna.Http.GetAsync("/Account")).StatusCode);
    }

    [DbFact]
    public async Task A_list_is_made_once_and_changed_by_leaving_out_what_stays()
    {
        var anna = await NewAsync("Anna");
        var id = Guid.NewGuid();
        var made = await (await anna.PutAsync($"lists/{id}", new ListInput { Name = "  Summer fair ", CategoryDisplayMode = CategoryDisplayMode.Sections })).AsAsync<SaleList>(HttpStatusCode.Created);
        Assert.Equal("Summer fair", made.Name);
        Assert.Equal(ListRole.Owner, made.Role);
        Assert.Equal(SaleScope.All, made.Scope);
        Assert.Equal(anna.Id, made.Owner.Id);
        Assert.Equal("EUR", made.Currency);

        var again = await (await anna.PutAsync($"lists/{id}", new ListInput { Name = "Summer fair", CategoryDisplayMode = CategoryDisplayMode.Sections })).AsAsync<SaleList>();
        Assert.Equal(made.Revision, again.Revision);

        var changed = await (await anna.PutAsync($"lists/{id}", new ListInput { IsActive = false })).AsAsync<SaleList>();
        Assert.Equal("Summer fair", changed.Name);
        Assert.Equal(CategoryDisplayMode.Sections, changed.CategoryDisplayMode);
        Assert.False(changed.IsActive);
        Assert.Equal(made.Revision + 1, changed.Revision);

        // archived ones are listed too
        Assert.Contains((await anna.ReadAsync<ListsAnswer>("lists")).Lists, l => l.Id == id);

        await (await anna.PutAsync($"lists/{Guid.NewGuid()}", new ListInput { Name = " " })).IsAsync(422, "invalid", "name");
        await (await anna.PutAsync($"lists/{Guid.NewGuid()}", new ListInput())).IsAsync(422, "invalid", "name");
        await (await anna.PutAsync($"lists/{Guid.Empty}", new ListInput { Name = "x" })).IsAsync(422, "invalid", "id");
        await (await anna.Http.PutAsync($"/api/apps/v1/lists/{id}", new StringContent("{", Encoding.UTF8, "application/json"))).IsAsync(400, "invalid_body");
        await (await anna.GetAsync("nothing/here")).IsAsync(404, "not_found");
    }

    [DbFact]
    public async Task A_version_keeps_its_name_price_and_kind_for_good()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var cola = list.Products.Single(p => p.Name == "Cola");

        // everything else keeps the version
        var blue = await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", cola with { Color = "#0000FF", SortOrder = 50, Icon = "drink" })).AsAsync<Product>();
        Assert.Equal(cola.VersionId, blue.VersionId);
        Assert.Equal("#0000FF", blue.Color);

        // another price needs a new one
        await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", cola with { PriceCents = 300 })).IsAsync(409, "version_conflict");
        await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", cola with { Name = "Cola 0.5 l" })).IsAsync(409, "version_conflict");
        var dearer = await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", cola with { PriceCents = 300, VersionId = Guid.NewGuid() })).AsAsync<Product>();
        Assert.Equal(300, dearer.PriceCents);

        // the version of another product is none of this one
        var other = list.Products.Single(p => p.Name != "Cola");
        await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", dearer with { VersionId = other.VersionId })).IsAsync(409, "version_conflict");

        // a sale that was sold before the new price still counts with the old one
        var results = await anna.SellAsync(AppClient.Sale(list));
        Assert.Equal(SaleState.Accepted, results[0].State);
        Assert.Equal(250, (await anna.FeedAsync(list.Id)).Sales.Single().TotalCents);
    }

    /// <summary>A device without a network sends the whole product with the version it knew, also when only the colour changed: that brought the old price back to every till.</summary>
    [DbFact]
    public async Task An_old_version_changes_the_rest_and_never_the_price()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var cola = list.Products.Single(p => p.Name == "Cola");
        var path = $"lists/{list.Id}/products/{cola.Id}";
        var drinks = new Category { Id = Guid.NewGuid(), Name = "Drinks" };
        await (await anna.PutAsync($"lists/{list.Id}/categories/{drinks.Id}", drinks)).AsAsync<Category>();
        var dearer = await (await anna.PutAsync(path, cola with { VersionId = Guid.NewGuid(), Name = "Cola 0.5 l", PriceCents = 350, TaxRate = 1900 })).AsAsync<Product>();

        var late = cola with { Color = "#0000FF", Icon = "drink", Barcode = "LOS-7", CategoryId = drinks.Id, SortOrder = 50, IsActive = false };
        var answer = await (await anna.PutAsync(path, late)).AsAsync<Product>();
        Assert.Equal((350L, dearer.VersionId, "#0000FF"), (answer.PriceCents, answer.VersionId, answer.Color));
        Assert.Equal(dearer with { Color = "#0000FF", Icon = "drink", Barcode = "LOS-7", CategoryId = drinks.Id, SortOrder = 50, IsActive = false }, answer);

        // the same call once more changes nothing, and an old version is as fixed as the present one
        var now = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single();
        Assert.Equal(answer, now.Products.Single(p => p.Id == cola.Id));
        Assert.Equal(answer, await (await anna.PutAsync(path, late)).AsAsync<Product>());
        await (await anna.PutAsync(path, late with { PriceCents = 300 })).IsAsync(409, "version_conflict");
        Assert.Equal(now.Revision, (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Revision);

        // what was sold with either of them counts with its own price
        Assert.All(await anna.SellAsync(AppClient.Sale(list), AppClient.Sale(now, product: "Cola 0.5 l")), r => Assert.Equal(SaleState.Accepted, r.State));
        Assert.Equal([250L, 350L], (await anna.FeedAsync(list.Id)).Sales.Select(s => s.TotalCents));
    }

    [DbTheory]
    [InlineData("priceCents", """{"versionId":"11111111-1111-4111-8111-111111111111","name":"x","priceCents":-1}""")]
    [InlineData("priceCents", """{"versionId":"11111111-1111-4111-8111-111111111111","name":"x","priceCents":100000000}""")]
    [InlineData("versionId", """{"name":"x","priceCents":1}""")]
    [InlineData("name", """{"versionId":"11111111-1111-4111-8111-111111111111","priceCents":1}""")]
    [InlineData("color", """{"versionId":"11111111-1111-4111-8111-111111111111","name":"x","color":"red"}""")]
    [InlineData("icon", """{"versionId":"11111111-1111-4111-8111-111111111111","name":"x","icon":"<b>"}""")]
    public async Task A_value_that_does_not_fit_names_its_field(string field, string body)
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        await (await anna.Http.PutAsync($"/api/apps/v1/lists/{list.Id}/products/{Guid.NewGuid()}", new StringContent(body, Encoding.UTF8, "application/json"))).IsAsync(422, "invalid", field);
    }

    [DbFact]
    public async Task Categories_and_the_order_of_everything()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var drinks = new Category { Id = Guid.NewGuid(), Name = "Drinks", Icon = "drink" };
        var food = new Category { Id = Guid.NewGuid(), Name = "Food", Icon = "from-tomorrow" };
        await (await anna.PutAsync($"lists/{list.Id}/categories/{drinks.Id}", drinks)).AsAsync<Category>();
        Assert.Equal("from-tomorrow", (await (await anna.PutAsync($"lists/{list.Id}/categories/{food.Id}", food)).AsAsync<Category>()).Icon);
        var tea = await anna.ProductAsync(list.Id, "Tea", 200, category: drinks.Id);
        Assert.Equal(drinks.Id, tea.CategoryId);

        Assert.Equal(HttpStatusCode.NoContent, (await anna.PutAsync($"lists/{list.Id}/order", new OrderInput { Categories = [food.Id, Guid.NewGuid(), drinks.Id], Products = [tea.Id] })).StatusCode);
        var now = (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single(l => l.Id == list.Id);
        Assert.Equal(["Food", "Drinks"], now.Categories.Select(c => c.Name));
        Assert.Equal("Tea", now.Products.OrderBy(p => p.SortOrder).First().Name);
        Assert.Equal(3, now.Products.Select(p => p.SortOrder).Distinct().Count());

        // a product with a category that is gone meanwhile is saved without one, not lost
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}/categories/{drinks.Id}")).StatusCode);
        await (await anna.DeleteAsync($"lists/{list.Id}/categories/{drinks.Id}")).IsAsync(404, "not_found");
        Assert.Null((await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single(l => l.Id == list.Id).Products.Single(p => p.Id == tea.Id).CategoryId);
        Assert.Null((await (await anna.PutAsync($"lists/{list.Id}/products/{tea.Id}", tea with { IsActive = false })).AsAsync<Product>()).CategoryId);
    }

    /// <summary>The server answered the products category by category, the apps place them by their number alone: the browser and the phone showed other places.</summary>
    [DbFact]
    public async Task Products_come_in_their_own_order_whatever_their_category()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var (drinks, food) = (new Category { Id = Guid.NewGuid(), Name = "Drinks", SortOrder = 10 }, new Category { Id = Guid.NewGuid(), Name = "Food", SortOrder = 20 });
        await (await anna.PutAsync($"lists/{list.Id}/categories/{drinks.Id}", drinks)).AsAsync<Category>();
        await (await anna.PutAsync($"lists/{list.Id}/categories/{food.Id}", food)).AsAsync<Category>();
        var tea = await anna.ProductAsync(list.Id, "Tea", 200, category: drinks.Id);
        var roll = await anna.ProductAsync(list.Id, "Roll", 300, category: food.Id);
        var cola = list.Products.Single(p => p.Name == "Cola");
        async Task<IEnumerable<string>> NamesAsync() => (await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products.Select(p => p.Name);

        Assert.Equal(["Cola", "Cup back", "Roll", "Tea"], await NamesAsync()); // all of them have the number 0: by name
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PutAsync($"lists/{list.Id}/order", new OrderInput { Products = [cola.Id, roll.Id, tea.Id] })).StatusCode);
        Assert.Equal(["Cola", "Roll", "Tea", "Cup back"], await NamesAsync());
    }

    [DbFact]
    public async Task What_was_sold_is_not_deleted_by_accident()
    {
        var anna = await NewAsync("Anna");
        var list = await anna.ListAsync();
        var unsold = list.Products.Single(p => p.Name != "Cola");
        await anna.SellAsync(AppClient.Sale(list));
        await (await anna.DeleteAsync($"lists/{list.Id}/products/{list.Products.Single(p => p.Name == "Cola").Id}")).IsAsync(409, "has_sales");
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}/products/{unsold.Id}")).StatusCode);

        await (await anna.DeleteAsync($"lists/{list.Id}")).IsAsync(409, "has_sales");
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}?sales=true")).StatusCode);
        Assert.Empty((await anna.ReadAsync<ListsAnswer>("lists")).Lists);
        await (await anna.GetAsync($"lists/{list.Id}/feed")).IsAsync(404, "not_found");
    }

    /// <summary>
    /// A till without a network sells what somebody deletes meanwhile: the server knows of no sale yet, so the product goes. Its versions went with it, and every sale of that till
    /// was refused for good: the money was missing in the report and in the shift.
    /// </summary>
    [DbFact]
    public async Task What_was_sold_before_the_product_was_deleted_counts()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        await anna.ShareAsync(list.Id, ben, ListRole.Seller);
        var cola = list.Products.Single(p => p.Name == "Cola");
        var shift = await ben.OpenShiftAsync(list.Id);
        var late = AppClient.Sale(list, quantity: 2, shift: shift.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"lists/{list.Id}/products/{cola.Id}")).StatusCode);

        Assert.Equal((SaleState.Accepted, null), (await ben.SellAsync(late)).Select(r => (r.State, r.Error)).Single());
        var sold = (await anna.FeedAsync(list.Id)).Sales.Single();
        Assert.Equal((late.Id, 500L, shift.Id), (sold.Id, sold.TotalCents, sold.ShiftId!.Value));
        Assert.Equal(("Cola", 250L, cola.Id, cola.VersionId), sold.Lines.Select(l => (l.Name, l.PriceCents, l.ProductId, l.VersionId)).Single());
        Assert.DoesNotContain((await anna.ReadAsync<ListsAnswer>("lists")).Lists.Single().Products, p => p.Name == "Cola");

        // it is a sale like any other: it can be cancelled, and a device that brings the product back has its price
        await (await anna.PostAsync($"sales/{late.Id}/cancel", new CancelInput { Id = Guid.NewGuid() })).AsAsync<Sale>(HttpStatusCode.Created);
        Assert.Equal(cola with { Color = "#0000FF" }, await (await anna.PutAsync($"lists/{list.Id}/products/{cola.Id}", cola with { Color = "#0000FF" })).AsAsync<Product>());
        await (await anna.DeleteAsync($"lists/{list.Id}/products/{cola.Id}")).IsAsync(409, "has_sales");
    }

    [DbFact]
    public async Task Pictures_are_what_they_are_and_only_for_people_of_the_list()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        var path = $"lists/{list.Id}/products/{list.Products[0].Id}/image";
        var first = await (await anna.PutBytesAsync(path, Png)).AsAsync<Product>();
        Assert.NotNull(first.ImageId);

        var picture = await anna.GetAsync($"images/{first.ImageId}");
        Assert.Equal("image/png", picture.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await picture.Content.ReadAsByteArrayAsync());
        Assert.Contains("immutable", picture.Headers.CacheControl!.ToString());
        Assert.True(picture.Headers.CacheControl.Private);
        await (await ben.GetAsync($"images/{first.ImageId}")).IsAsync(404, "not_found");

        // a PUT of the product leaves the picture alone
        Assert.Equal(first.ImageId, (await (await anna.PutAsync($"lists/{list.Id}/products/{first.Id}", first with { ImageId = null, SortOrder = 3 })).AsAsync<Product>()).ImageId);

        // a new picture has a new address, the old one is gone
        var second = await (await anna.PutBytesAsync(path, [.. "GIF89a"u8, 1, 2])).AsAsync<Product>();
        Assert.NotEqual(first.ImageId, second.ImageId);
        await (await anna.GetAsync($"images/{first.ImageId}")).IsAsync(404, "not_found");

        await (await anna.PutBytesAsync(path, "<svg onload=alert(1)>"u8.ToArray())).IsAsync(422, "invalid", "image");
        await (await anna.PutBytesAsync(path, [.. Png, .. new byte[Limits.ImageBytes]])).IsAsync(413, "too_large", "image");
        Assert.Null((await (await anna.DeleteAsync(path)).AsAsync<Product>()).ImageId);
        await (await anna.GetAsync($"images/{second.ImageId}")).IsAsync(404, "not_found");
        Assert.Empty(Directory.GetFiles(Path.Combine(factory.DataFolder, "pictures")));
    }

    [DbFact]
    public async Task The_state_changes_with_every_change_and_the_tag_saves_the_rest()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        static async Task<string> StateAsync(AppClient who) => (await who.ReadAsync<ListsAnswer>("lists")).State;

        var before = await StateAsync(anna);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/apps/v1/lists");
        request.Headers.TryAddWithoutValidation("If-None-Match", $"\"{before}\"");
        Assert.Equal(HttpStatusCode.NotModified, (await anna.Http.SendAsync(request)).StatusCode);

        var bens = await StateAsync(ben);
        await anna.ShareAsync(list.Id, ben, ListRole.Seller);
        Assert.NotEqual(before, await StateAsync(anna));
        Assert.NotEqual(bens, await StateAsync(ben));

        before = await StateAsync(anna);
        await ben.SellAsync(AppClient.Sale(list));
        Assert.NotEqual(before, await StateAsync(anna));

        before = await StateAsync(anna);
        await ben.OpenShiftAsync(list.Id);
        Assert.NotEqual(before, await StateAsync(anna));
        Assert.Equal(await StateAsync(anna), await StateAsync(anna));
    }

    [DbFact]
    public async Task Waiting_ends_as_soon_as_something_changes()
    {
        var anna = await NewAsync("Anna");
        var ben = await NewAsync("Ben");
        var list = await anna.ListAsync();
        await anna.ShareAsync(list.Id, ben, ListRole.Seller);
        var state = (await anna.ReadAsync<ListsAnswer>("lists")).State;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(state, (await anna.ReadAsync<WaitAnswer>($"wait?state={state}&timeout=1")).State);
        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(900));

        clock.Restart();
        var waiting = anna.ReadAsync<WaitAnswer>($"wait?state={state}&timeout=20");
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);
        await ben.SellAsync(AppClient.Sale(list));
        Assert.NotEqual(state, (await waiting).State);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");

        // a state that is old already answers at once
        clock.Restart();
        await anna.ReadAsync<WaitAnswer>("wait?state=something-old&timeout=20");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }
}
