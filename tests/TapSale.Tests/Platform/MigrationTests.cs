using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TapSale.Data;

namespace TapSale.Tests.Platform;

/// <summary>A database that is in use gets the tables of today and keeps what is in it: every other test begins with an empty one.</summary>
public sealed class MigrationTests : IDisposable
{
    private const string BeforeVersionsOfList = "20261219203628_SecurityDevice";

    private readonly string _database = "tapsale_m_" + Guid.NewGuid().ToString("N")[..12];

    private TapSaleDb Open()
    {
        var options = new DbContextOptionsBuilder<TapSaleDb>();
        TapSaleDb.Use(options, TestServer.ConnectionOf(_database)!);
        return new TapSaleDb(options.Options);
    }

    public void Dispose()
    {
        NpgsqlConnection.ClearAllPools();
        TestServer.Drop(_database);
    }

    /// <summary>Two lists: at the fair the cola became dearer after one was sold, at the market the tea was never sold.</summary>
    [DbFact]
    public async Task Versions_move_from_their_product_to_its_list()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeVersionsOfList);
        var (fair, market, cola, tea) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (cheap, dear, hot, sale) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tapsale."Person" ("Id", "DisplayName", "Email", "IsErased", "CreateDate", "UpdateDate") VALUES (1, 'Anna', 'anna@example.com', FALSE, now(), now());
            INSERT INTO tapsale."SaleList" ("Id", "OwnerId", "Name", "Currency", "CategoryDisplayMode", "IsActive", "IsFiscal", "Revision", "CreateDate", "UpdateDate") VALUES
                ({fair}, 1, 'Fair', 'EUR', 0, TRUE, FALSE, 4, now(), now()),
                ({market}, 1, 'Market', 'EUR', 0, TRUE, FALSE, 2, now(), now());
            INSERT INTO tapsale."Product" ("Id", "ListId", "VersionId", "Name", "PriceCents", "Kind", "TaxRate", "Color", "Icon", "SortOrder", "IsActive", "CreateDate", "UpdateDate") VALUES
                ({cola}, {fair}, {dear}, 'Cola', 350, 0, 1900, '#167D6D', 'drink', 10, TRUE, now(), now()),
                ({tea}, {market}, {hot}, 'Tea', 200, 0, NULL, '#167D6D', 'drink', 10, TRUE, now(), now());
            INSERT INTO tapsale."ProductVersion" ("Id", "ProductId", "Name", "PriceCents", "Kind", "TaxRate", "CreateDate", "UpdateDate") VALUES
                ({cheap}, {cola}, 'Cola', 250, 0, NULL, now(), now()),
                ({dear}, {cola}, 'Cola', 350, 0, 1900, now(), now()),
                ({hot}, {tea}, 'Tea', 200, 0, NULL, now(), now());
            INSERT INTO tapsale."Sale" ("Id", "ListId", "Kind", "SellerId", "Device", "SoldAt", "RecordedAt", "TotalCents", "TenderedCents", "ChangeCents", "Revision", "CreateDate", "UpdateDate") VALUES
                ({sale}, {fair}, 0, 1, 'Till', now(), now(), 500, 1000, 500, 3, now(), now());
            INSERT INTO tapsale."SaleLine" ("SaleId", "Position", "ProductId", "VersionId", "Name", "Kind", "PriceCents", "Quantity", "TotalCents") VALUES
                ({sale}, 0, {cola}, {cheap}, 'Cola', 0, 250, 2, 500);
            """);

        await db.Database.MigrateAsync();
        Assert.Equal([(hot, market, tea, 200L, null), (cheap, fair, cola, 250L, null), (dear, fair, cola, 350L, 1900)],
            (await db.Versions.AsNoTracking().OrderBy(v => v.PriceCents).ToListAsync()).Select(v => (v.Id, v.ListId, v.ProductId, v.PriceCents, v.TaxRate)));
        var sold = await db.Sales.AsNoTracking().Include(s => s.Lines).SingleAsync();
        Assert.Equal((sale, fair, 500L, 3L), (sold.Id, sold.ListId, sold.TotalCents, sold.Revision));
        Assert.Equal((cola, cheap, "Cola", 250L, 2), sold.Lines.Select(l => (l.ProductId, l.VersionId, l.Name, l.PriceCents, l.Quantity)).Single());
        Assert.Equal([(cola, dear, 350L), (tea, hot, 200L)], (await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync()).Select(p => (p.Id, p.VersionId, p.PriceCents)));

        // a version outlives its product; the tables of before have no place for one without
        Assert.Equal(1, await db.Products.Where(p => p.Id == tea).ExecuteDeleteAsync());
        Assert.Equal(3, await db.Versions.CountAsync());
        await migrator.MigrateAsync(BeforeVersionsOfList);
        await db.Database.MigrateAsync();
        Assert.Equal([(cheap, fair), (dear, fair)], (await db.Versions.AsNoTracking().OrderBy(v => v.PriceCents).ToListAsync()).Select(v => (v.Id, v.ListId)));

        // and goes with its list
        Assert.Equal(1, await db.Lists.Where(l => l.Id == fair).ExecuteDeleteAsync());
        Assert.Equal(0, await db.Versions.CountAsync());
    }
}
