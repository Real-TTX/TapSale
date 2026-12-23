using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;
using TapSale.Services;
using TapSale.Services.Takeover;

namespace TapSale.Tests.Platform;

/// <summary>A server with the data folder of the TapSale of before (Takeover/README.md).</summary>
public sealed class OldServerFactory() : TapSaleFactory(withAdmin: false)
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var old = Path.Combine(AppContext.BaseDirectory, "Takeover");
        foreach (var file in new[] { "tabsale.db", "theme.json", Path.Combine("uploads", "0123456789abcdef0123456789abcdef.png") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(DataFolder, file))!);
            File.Copy(Path.Combine(old, file), Path.Combine(DataFolder, file), overwrite: true);
        }

        base.ConfigureWebHost(builder);
    }
}

/// <summary>The old SQLite file moves in, once and whole (docs/CONCEPT.md "Data of before").</summary>
public sealed class TakeoverTests(OldServerFactory factory) : IClassFixture<OldServerFactory>
{
    private Task<T> DbAsync<T>(Func<TapSaleDb, Task<T>> read) => factory.WithAsync(s => read(s.GetRequiredService<TapSaleDb>()));

    [DbFact]
    public async Task Everybody_signs_in_as_before_and_has_the_lists_of_before()
    {
        // with the user name and the password of before; the address comes later, in the settings
        using var chef = await factory.SignedInAsync("Chef");
        Assert.Contains("Vera Vorstand", await chef.GetStringAsync("/Account"), StringComparison.Ordinal);
        var saved = await chef.SubmitAsync("/Account", new() { ["Email"] = "vera@example.com" });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, saved.StatusCode);
        using var again = await factory.SignedInAsync("vera@example.com");
        using var second = await factory.SignedInAsync("zweite@example.com");

        var people = await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync());
        Assert.Equal(["Vera Vorstand", "Zoe Zweite", "Leo Leitung", "Tina Theke", "Fritz Früher"], people.Select(p => p.DisplayName));
        Assert.Equal([UserRole.Admin, UserRole.Admin, UserRole.User, UserRole.User, UserRole.User], people.Select(p => p.Role));
        Assert.Equal([true, true, true, true, false], people.Select(p => p.IsActive));

        var lists = await DbAsync(db => db.Lists.AsNoTracking().Include(l => l.Members).Include(l => l.Owner).OrderBy(l => l.Name).ToListAsync());
        Assert.Equal(["Sommerfest", "Weihnachtsmarkt"], lists.Select(l => l.Name));
        Assert.All(lists, l => Assert.Equal("Vera Vorstand", l.Owner!.DisplayName));
        Assert.Equal((true, CategoryDisplayMode.Drilldown), (lists[0].IsActive, lists[0].CategoryDisplayMode));
        Assert.False(lists[1].IsActive);
        var names = people.ToDictionary(p => p.Id, p => p.DisplayName);
        Assert.Equal([("Leo Leitung", ListRole.Manager), ("Tina Theke", ListRole.Seller), ("Zoe Zweite", ListRole.Manager)], lists[0].Members.Select(m => (names[m.PersonId], m.Role)).Order());
        Assert.Equal([("Tina Theke", ListRole.Seller), ("Zoe Zweite", ListRole.Manager)], lists[1].Members.Select(m => (names[m.PersonId], m.Role)).Order());

        // the next account gets a number of its own
        var next = await factory.PersonAsync("Neu");
        Assert.DoesNotContain(people, p => p.Id == next.PersonId);
    }

    [DbFact]
    public async Task Sales_shifts_prices_and_pictures_come_along_to_the_cent()
    {
        var list = await DbAsync(db => db.Lists.AsNoTracking().SingleAsync(l => l.Name == "Sommerfest"));
        var sales = await DbAsync(db => db.Sales.AsNoTracking().Include(s => s.Lines).Where(s => s.ListId == list.Id && s.SoldAt < new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc)).OrderBy(s => s.Revision).ToListAsync());
        Assert.Equal(7, sales.Count);
        Assert.Equal(750 + 150 - 200 + 150 - 750 - 150 - 150, sales.Sum(s => s.TotalCents));
        Assert.Equal(sales.Count, sales.Select(s => s.Revision).Distinct().Count());
        Assert.True(sales.Max(s => s.Revision) <= list.Revision);

        var first = sales.Single(s => s.Id == Token(1));
        Assert.Equal((750L, 1000L, 250L, new DateTime(2026, 7, 18, 16, 10, 0, DateTimeKind.Utc)), (first.TotalCents, first.TenderedCents!.Value, first.ChangeCents!.Value, first.SoldAt));
        Assert.Equal([("Cola", 200L, 2, 400L), ("Bratwurst", 350L, 1, 350L)], first.Lines.OrderBy(l => l.Position).Select(l => (l.Name, l.PriceCents, l.Quantity, l.TotalCents)));
        Assert.Equal(first.Id, sales.Single(s => s.Id == Token(5)).OriginalId);

        // a sale that was cancelled twice keeps both entries in the sums, the second names no sale any more
        Assert.Equal(1, sales.Count(s => s.OriginalId == Token(4)));
        Assert.Equal(1, sales.Count(s => s is { Kind: SaleKind.Cancellation, OriginalId: null }));

        // a product that was deleted since is named by one id in all its lines
        Assert.Single(sales.SelectMany(s => s.Lines).Where(l => l.Name == "Kuchen").Select(l => l.ProductId).Distinct());

        var shifts = await DbAsync(db => db.Shifts.AsNoTracking().Where(s => s.ListId == list.Id).OrderBy(s => s.OpenedAt).ToListAsync());
        Assert.Equal((Token(901), "Samstag", 10000L, 10700L), (shifts[0].Id, shifts[0].Name!, shifts[0].OpeningCents, shifts[0].CountedCents!.Value));
        Assert.Equal(4, sales.Count(s => s.ShiftId == Token(901)));
        Assert.Equal(1, shifts.Count(s => s.ClosedAt is null)); // two open ones were the fault of before: the newest stays open
        Assert.Equal(Token(903), shifts.Single(s => s.ClosedAt is null).Id);

        var cola = await DbAsync(db => db.Products.AsNoTracking().Include(p => p.Category).SingleAsync(p => p.Name == "Cola"));
        var versions = await DbAsync(db => db.Versions.AsNoTracking().Where(v => v.ProductId == cola.Id).OrderBy(v => v.PriceCents).ToListAsync());
        Assert.Equal((250L, "drink", "Getränke"), (cola.PriceCents, cola.Icon, cola.Category!.Name));
        Assert.Equal([(200L, list.Id), (250L, list.Id)], versions.Select(v => (v.PriceCents, v.ListId)));
        Assert.Equal(cola.VersionId, versions[1].Id);
        Assert.Equal(first.Lines.First(l => l.Name == "Cola").VersionId, versions[0].Id);
        var picture = await factory.WithAsync(s => s.GetRequiredService<ListService>().OpenPictureAsync(list.OwnerId, cola.ImageId!.Value));
        await using (picture!.Value.Content)
        {
            Assert.Equal("image/png", picture.Value.Type);
        }

        // the club's own colour becomes the accent
        var settings = await factory.WithAsync(s => SettingsStore.LoadAsync(s.GetRequiredService<AppDbContext>(), CancellationToken.None));
        Assert.Equal("#9B3E46", settings.AccentColor);
    }

    /// <summary>The sales a till of before still has on the device: they name the numbers of before and find their list and their price all the same.</summary>
    [DbFact]
    public async Task Pending_sales_of_the_old_till_are_taken()
    {
        var (theke, fest, cola) = await factory.WithAsync(async s =>
        {
            var db = s.GetRequiredService<TapSaleDb>();
            var person = await s.GetRequiredService<AppDbContext>().Users.SingleAsync(u => u.UserName == "theke");
            var listId = await db.Lists.Where(l => l.Name == "Sommerfest").Select(l => l.Id).SingleAsync();
            var old = await db.LegacyIds.SingleAsync(l => l.Kind == LegacyKind.List && l.NewId == listId);
            var version = await db.Versions.Where(v => v.Name == "Cola" && v.PriceCents == 200).Select(v => v.Id).SingleAsync();
            return (person, old.Old, (await db.LegacyIds.SingleAsync(l => l.Kind == LegacyKind.Version && l.NewId == version)).Old);
        });
        var actor = new SaleActor(theke.Id, theke.DisplayName, theke.UserName!);
        var token = Guid.NewGuid();
        LegacySale[] sales =
        [
            new() { Token = token, SaleListId = fest, SoldDate = DateTimeOffset.UtcNow, TenderedCents = 500, Lines = [new LegacySaleLine { ProductId = cola, Version = 1, Quantity = 2 }] },
            new() { Token = Guid.NewGuid(), SaleListId = 4711, SoldDate = DateTimeOffset.UtcNow, TenderedCents = 500, Lines = [new LegacySaleLine { ProductId = cola, Version = 1, Quantity = 1 }] },
            new() { Token = Token(1), SaleListId = fest, SoldDate = new DateTimeOffset(2026, 7, 18, 16, 10, 0, TimeSpan.Zero), TenderedCents = 1000, Lines = [new LegacySaleLine { ProductId = cola, Version = 1, Quantity = 2 }] },
        ];
        var results = (await factory.WithAsync(s => s.GetRequiredService<SaleService>().TakeLegacyAsync(actor, sales))).Results;
        Assert.Equal([null, SaleErrors.ListUnknown], results.Take(2).Select(r => r.Error));
        Assert.Equal(400, await DbAsync(db => db.Sales.Where(s => s.Id == token).Select(s => s.TotalCents).SingleAsync()));

        // sent before the move and once more after it: it is there once
        Assert.NotEqual(SaleState.Accepted, results[2].State);
        Assert.Equal(1, await DbAsync(db => db.Sales.CountAsync(s => s.Id == Token(1))));
    }

    [DbFact]
    public async Task It_happens_once_and_leaves_the_old_file_alone()
    {
        Assert.Null(await factory.WithAsync(s => s.GetRequiredService<TakeoverService>().RunAsync()));
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Takeover", "tabsale.db")), await File.ReadAllBytesAsync(Path.Combine(factory.DataFolder, "tabsale.db")));
        Assert.Equal(["tabsale.db"], Directory.GetFiles(factory.DataFolder, "tabsale.db*").Select(Path.GetFileName));
    }

    private static Guid Token(int n) => new($"00000000-0000-4000-8000-{n:D12}");
}
