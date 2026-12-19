using System.Data;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>The sales and shifts of a list in the order they were written: what a client mirrors (docs/APP-API.md "The feed").</summary>
public sealed class FeedService(TapSaleDb db, ListService lists)
{
    public const int MaxLimit = 500;

    /// <summary>
    /// What comes after <paramref name="after"/>, the oldest first. The revisions of a list are committed in their order (<see cref="ListLock"/>) and both tables are read in
    /// one snapshot, so nothing up to <see cref="FeedAnswer.Next"/> was missed.
    /// </summary>
    public async Task<Outcome<FeedAnswer>> ReadAsync(SaleActor me, Guid listId, long after, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxLimit);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (await lists.RoleAsync(me.PersonId, listId, ct) is null)
        {
            return Problem.NotFound();
        }

        var latest = await db.Lists.Where(l => l.Id == listId).Select(l => l.Revision).FirstAsync(ct);
        var sales = await db.SalesOf(me.PersonId).AsNoTracking().Where(s => s.ListId == listId && s.Revision > after).OrderBy(s => s.Revision).Take(limit + 1)
            .Include(s => s.Seller).Include(s => s.Lines).AsSplitQuery().ToListAsync(ct);
        var shifts = await db.ShiftsOf(me.PersonId).AsNoTracking().Where(s => s.ListId == listId && s.Revision > after).OrderBy(s => s.Revision).Take(limit + 1)
            .Include(s => s.Seller).ToListAsync(ct);
        await snapshot.CommitAsync(ct);

        var revisions = sales.Select(s => s.Revision).Concat(shifts.Select(s => s.Revision)).Order().ToList();
        var more = revisions.Count > limit;
        var next = more ? revisions[limit - 1] : Math.Max(latest, after);
        return new FeedAnswer
        {
            Sales = [.. sales.Where(s => s.Revision <= next).Select(Mapping.Record)],
            Shifts = [.. shifts.Where(s => s.Revision <= next).Select(Mapping.Record)],
            Next = next,
            HasMore = more,
        };
    }
}
