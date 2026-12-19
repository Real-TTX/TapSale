using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>
/// The lock of a list: every write to a list, its sales, its shifts and its members runs alone, from the first read to the commit. So the revisions of a list are committed
/// in their order – the feed has no gap (docs/APP-API.md "The feed") –, two batches with the same sale store it once, and two taps cancel it once. An advisory lock of
/// PostgreSQL, so that it also holds for a list that does not exist yet.
/// </summary>
public static class ListLock
{
    /// <summary>The name space of TapSale's locks ("TAPS"): in MatCloud other modules share the database.</summary>
    private const int Space = 0x54415053;

    /// <summary>Takes the lock until the transaction ends.</summary>
    public static Task TakeAsync(TapSaleDb db, Guid listId, CancellationToken ct)
        => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({Space}, {Key(listId)})", ct);

    /// <summary>The next revision of a list, for the record that is written now; the list has to be locked.</summary>
    public static async Task<long> NextRevisionAsync(TapSaleDb db, Guid listId, CancellationToken ct)
        => (await db.Database.SqlQuery<long>($"UPDATE tapsale.\"SaleList\" SET \"Revision\" = \"Revision\" + 1 WHERE \"Id\" = {listId} RETURNING \"Revision\" AS \"Value\"").ToListAsync(ct)).Single();

    /// <summary>
    /// Runs <paramref name="work"/> under the lock of a list, in one transaction: committed when it succeeds, rolled back when it answers a problem. A row that another list
    /// took in the same moment (an id used twice) is found by the second try.
    /// </summary>
    public static async Task<Outcome<T>> RunAsync<T>(TapSaleDb db, Guid listId, Func<Task<Outcome<T>>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                await TakeAsync(db, listId, ct);
                var outcome = await work();
                if (outcome.Ok)
                {
                    await transaction.CommitAsync(ct);
                }

                return outcome;
            }
            catch (DbUpdateException ex) when (attempt == 1 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // looked up again from the start, with the row that is there now
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private static int Key(Guid id) => BitConverter.ToInt32(id.ToByteArray(), 12);
}
