using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>What an account keeps in TapSale: rows and bytes, never what they say.</summary>
public sealed record SpaceUsed(long Items, long Bytes, DateTime? LastChange);

/// <summary>
/// The people of TapSale: copies of the host's accounts (name and address), made at the first visit or when a list is shared with them; and what the GDPR asks for: the
/// export (Art. 15 and 20) and the erasure (Art. 17).
/// </summary>
public sealed class PeopleService(TapSaleDb db, PictureStore pictures, LiveSignals signals)
{
    /// <summary>The person of an account exists and carries its present name.</summary>
    public async Task EnsureAsync(SalePerson person, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var name = person.DisplayName.Length > 200 ? person.DisplayName[..200] : person.DisplayName;
        var known = await db.People.AsNoTracking().Where(p => p.Id == person.Id).Select(p => new { p.DisplayName, p.Email }).FirstOrDefaultAsync(ct);
        if (known is not null && known.DisplayName == name && known.Email == person.Email)
        {
            return;
        }

        var now = Mapping.Utc(DateTimeOffset.UtcNow);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tapsale."Person" ("Id", "DisplayName", "Email", "IsErased", "CreateDate", "CreateUserId", "UpdateDate", "UpdateUserId")
            VALUES ({person.Id}, {name}, {person.Email}, FALSE, {now}, {person.Id}, {now}, {person.Id})
            ON CONFLICT ("Id") DO UPDATE SET "DisplayName" = EXCLUDED."DisplayName", "Email" = EXCLUDED."Email", "UpdateDate" = EXCLUDED."UpdateDate"
            """, ct);
    }

    /// <summary>
    /// Deletes everything a person keeps in TapSale. The lists they own go with everything in them, for everybody. At the lists of others only their membership goes: what
    /// they sold stays with the list – its drawer was counted with it –, but under nobody's name and device (<see cref="Person.IsErased"/>).
    /// </summary>
    public async Task EraseAsync(long personId, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // the locks in one order, so that two erasures never wait for each other
        var own = await db.Lists.Where(l => l.OwnerId == personId).Select(l => l.Id).ToListAsync(ct);
        var others = await db.Members.Where(m => m.PersonId == personId).Select(m => m.ListId)
            .Union(db.Sales.Where(s => s.SellerId == personId && s.List!.OwnerId != personId).Select(s => s.ListId))
            .Union(db.Shifts.Where(s => s.SellerId == personId && s.List!.OwnerId != personId).Select(s => s.ListId)).ToListAsync(ct);
        foreach (var list in own.Concat(others).Distinct().Order())
        {
            await ListLock.TakeAsync(db, list, ct);
        }

        var told = await db.Lists.Where(l => own.Contains(l.Id) || others.Contains(l.Id)).Select(l => l.OwnerId)
            .Union(db.Members.Where(m => own.Contains(m.ListId) || others.Contains(m.ListId)).Select(m => m.PersonId)).ToListAsync(ct);
        var files = await db.Pictures.Where(p => own.Contains(p.ListId)).Select(p => p.Id).ToListAsync(ct);
        await db.Lists.Where(l => l.OwnerId == personId).ExecuteDeleteAsync(ct);

        // the records for the tax office: their own go with their account (the page about the security device says to export them first), in those of others their name goes
        await db.FiscalRecords.Where(r => r.Till!.Device!.OwnerId == personId).ExecuteDeleteAsync(ct);
        await db.Businesses.Where(b => b.OwnerId == personId).ExecuteDeleteAsync(ct);
        var seller = Mapping.IdOf(personId);
        await db.FiscalRecords.Where(r => r.SellerId == seller).ExecuteUpdateAsync(r => r.SetProperty(x => x.SellerId, string.Empty).SetProperty(x => x.SellerName, string.Empty), ct);
        await db.Members.Where(m => m.PersonId == personId).ExecuteDeleteAsync(ct);

        if (await db.Sales.AnyAsync(s => s.SellerId == personId, ct) || await db.Shifts.AnyAsync(s => s.SellerId == personId, ct))
        {
            await ForgetAsync(personId, others, ct);
        }

        await db.People.Where(p => p.Id == personId).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        pictures.Delete(files);
        signals.Changed(told);
    }

    /// <summary>The sales and shifts of a person at the lists of others get somebody without a name; every one is written into the feed again, so that the clients forget the name too.</summary>
    private async Task ForgetAsync(long personId, List<Guid> lists, CancellationToken ct)
    {
        var nobody = Math.Min(await db.People.MinAsync(p => (long?)p.Id, ct) ?? 0, 0) - 1;
        db.People.Add(new Person { Id = nobody, IsErased = true });
        await db.SaveChangesAsync(ct);
        var now = Mapping.Utc(DateTimeOffset.UtcNow);
        await db.Shifts.Where(s => s.SellerId == personId && s.ClosedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.ClosedAt, x => x.OpenedAt > now ? x.OpenedAt : now), ct);
        foreach (var list in lists)
        {
            // numbered behind the last revision of the list, in their old order
            await db.Database.ExecuteSqlAsync($"""
                WITH last AS (SELECT "Revision" AS n FROM tapsale."SaleList" WHERE "Id" = {list}),
                rows AS (
                    SELECT "Id", ROW_NUMBER() OVER (ORDER BY "Revision") AS n FROM (
                        SELECT "Id", "Revision" FROM tapsale."Sale" WHERE "ListId" = {list} AND "SellerId" = {personId}
                        UNION ALL
                        SELECT "Id", "Revision" FROM tapsale."Shift" WHERE "ListId" = {list} AND "SellerId" = {personId}) all_rows),
                sales AS (
                    UPDATE tapsale."Sale" s SET "SellerId" = {nobody}, "Device" = '', "Revision" = last.n + rows.n FROM rows, last WHERE s."Id" = rows."Id" AND s."ListId" = {list}),
                shifts AS (
                    UPDATE tapsale."Shift" s SET "SellerId" = {nobody}, "Revision" = last.n + rows.n FROM rows, last WHERE s."Id" = rows."Id" AND s."ListId" = {list})
                UPDATE tapsale."SaleList" SET "Revision" = "Revision" + (SELECT COUNT(*) FROM rows) + 1 WHERE "Id" = {list}
                """, ct);
        }

        // who wrote a row is a trace of the person too
        foreach (var table in (string[])["SaleList", "Member", "Category", "Product", "ProductVersion", "Picture", "Shift", "Sale", "Person", "FiscalBusiness", "FiscalDevice", "FiscalTill", "FiscalRecord", "FiscalClosing"])
        {
#pragma warning disable EF1002 // the table names are the constants above
            await db.Database.ExecuteSqlRawAsync(
                $"UPDATE tapsale.\"{table}\" SET \"CreateUserId\" = NULLIF(\"CreateUserId\", {{0}}), \"UpdateUserId\" = NULLIF(\"UpdateUserId\", {{0}}) WHERE \"CreateUserId\" = {{0}} OR \"UpdateUserId\" = {{0}}",
                [personId], ct);
#pragma warning restore EF1002
        }
    }

    /// <summary>Everything about a person, for their export: their lists whole, the lists shared with them by name, what they sold and their shifts. No secret is in it.</summary>
    public async Task<object> ExportAsync(long personId, CancellationToken ct = default)
    {
        var lists = await db.Lists.AsNoTracking().Where(l => l.OwnerId == personId).Include(l => l.Categories).Include(l => l.Products).Include(l => l.Members).ThenInclude(m => m.Person)
            .AsSplitQuery().OrderBy(l => l.Name).ToListAsync(ct);
        var sales = await db.Sales.AsNoTracking().Where(s => s.SellerId == personId || s.List!.OwnerId == personId).Include(s => s.Lines).Include(s => s.Seller).AsSplitQuery()
            .OrderBy(s => s.SoldAt).ToListAsync(ct);
        var shifts = await db.Shifts.AsNoTracking().Where(s => s.SellerId == personId || s.List!.OwnerId == personId).Include(s => s.Seller).OrderBy(s => s.OpenedAt).ToListAsync(ct);
        var business = await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.OwnerId == personId, ct);
        return new
        {
            // the records for the tax office are a file of their own: the page about the security device exports them
            Business = business is null ? null : new { business.Name, business.Street, business.PostalCode, business.City, business.TaxNumber, business.VatId, business.ExemptNote },
            Lists = lists.Select(l => new
            {
                l.Id, l.Name, l.Currency, l.ReceiptHeader, l.ReceiptFooter, l.CategoryDisplayMode, l.IsActive, l.CreateDate,
                SharedWith = l.Members.Select(m => new { Name = Mapping.NameOf(m.Person), m.Person!.Email, m.Role }),
                Categories = l.Categories.OrderBy(c => c.SortOrder).Select(Mapping.Record),
                Products = l.Products.OrderBy(p => p.SortOrder).Select(Mapping.Record),
            }),
            SharedWithMe = await db.Members.AsNoTracking().Where(m => m.PersonId == personId).OrderBy(m => m.List!.Name)
                .Select(m => new { m.List!.Id, m.List.Name, Owner = m.List.Owner!.DisplayName, m.Role, Since = m.CreateDate }).ToListAsync(ct),
            Shifts = shifts.Select(Mapping.Record),
            Sales = sales.Select(Mapping.Record),
        };
    }

    /// <summary>What a person keeps (the lists they own with everything in them; the pictures by their size, a row as 200 bytes); null: everybody.</summary>
    public async Task<SpaceUsed> UsageAsync(long? personId, CancellationToken ct = default)
    {
        var lists = db.Lists.Where(l => personId == null || l.OwnerId == personId);
        var ids = lists.Select(l => l.Id);
        var rows = await lists.LongCountAsync(ct)
                   + await db.Categories.LongCountAsync(c => ids.Contains(c.ListId), ct)
                   + await db.Products.LongCountAsync(p => ids.Contains(p.ListId), ct)
                   + await db.Shifts.LongCountAsync(s => ids.Contains(s.ListId), ct)
                   + await db.Sales.LongCountAsync(s => ids.Contains(s.ListId), ct)
                   + await db.FiscalRecords.LongCountAsync(r => personId == null || r.Till!.Device!.OwnerId == personId, ct);
        var bytes = await db.Pictures.Where(p => ids.Contains(p.ListId)).SumAsync(p => (long?)p.Size, ct) ?? 0;
        var changed = await lists.MaxAsync(l => (DateTime?)l.UpdateDate, ct);
        var sold = await db.Sales.Where(s => ids.Contains(s.ListId)).MaxAsync(s => (DateTime?)s.RecordedAt, ct);
        return new SpaceUsed(rows, bytes + (rows * 200), changed is null ? sold : sold is null || changed > sold ? changed : sold);
    }

    /// <summary>The housekeeping: files of pictures no row names any more. Answers how many went.</summary>
    public Task<int> CleanUpAsync(CancellationToken ct = default)
        => pictures.CleanUpAsync(async ids => [.. await db.Pictures.Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)], DateTime.UtcNow);
}
