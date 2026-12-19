using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Domain.Reports;
using TapSale.Services;

namespace TapSale.Fiscal;

/// <summary>
/// The closings of the tills (DSFinV-K 3.3): when a shift is closed, at the end of a day, before the master data change, and when somebody asks. Each takes every record of its
/// till since the one before, and keeps who the business, the till and the device were. Their numbers run without a gap.
/// </summary>
public sealed class ClosingService(TapSaleDb db, TimeProvider clock)
{
    private static readonly string Version = typeof(ClosingService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Closes a till; null when there is nothing to close. A record that waits for its signature goes into the next one.</summary>
    public async Task<ClosingRow?> CloseAsync(Guid till, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // the row of the till is the lock of its numbers
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM tapsale.\"FiscalTill\" WHERE \"Id\" = {till} FOR UPDATE", ct);
        var row = await db.Tills.Include(t => t.Device).FirstOrDefaultAsync(t => t.Id == till, ct);
        if (row is null || !await Open(till).AnyAsync(ct))
        {
            return null;
        }

        var business = await db.Businesses.AsNoTracking().FirstAsync(b => b.OwnerId == row.Device!.OwnerId, ct);
        var closing = new ClosingRow
        {
            Id = Guid.NewGuid(), TillId = till, Number = ++row.LastClosing, ClosedAt = Mapping.Utc(clock.GetUtcNow()), Master = JsonSerializer.Serialize(Master(business, row), Json),
        };
        db.Closings.Add(closing);
        await db.SaveChangesAsync(ct);
        await Open(till).ExecuteUpdateAsync(r => r.SetProperty(x => x.ClosingId, closing.Id), ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return closing;
    }

    /// <summary>Closes every till of an owner that has something to close.</summary>
    public async Task<int> CloseAllAsync(long owner, CancellationToken ct = default)
    {
        var closed = 0;
        foreach (var till in await db.Tills.Where(t => t.Device!.OwnerId == owner && db.FiscalRecords.Any(r => r.TillId == t.Id && r.Number != null && r.ClosingId == null && r.State != FiscalState.Open))
                     .OrderBy(t => t.Serial).Select(t => t.Id).ToListAsync(ct))
        {
            closed += await CloseAsync(till, ct) is null ? 0 : 1;
        }

        return closed;
    }

    /// <summary>The end of the day: closes the tills whose first open record is of a day before today (in Germany: that is where the rule is).</summary>
    public async Task<int> CloseOldAsync(CancellationToken ct = default)
    {
        var zone = Days.Zone("Europe/Berlin");
        var today = Mapping.Utc(Days.Start(Days.Of(clock.GetUtcNow(), zone), zone));
        var closed = 0;
        foreach (var till in await db.FiscalRecords.Where(r => r.Number != null && r.ClosingId == null && r.State != FiscalState.Open && r.EndedAt < today).Select(r => r.TillId).Distinct().ToListAsync(ct))
        {
            closed += await CloseAsync(till, ct) is null ? 0 : 1;
        }

        return closed;
    }

    public static ClosingMaster MasterOf(ClosingRow closing) => JsonSerializer.Deserialize<ClosingMaster>(closing?.Master ?? "{}", Json)!;

    private IQueryable<FiscalRow> Open(Guid till) => db.FiscalRecords.Where(r => r.TillId == till && r.Number != null && r.ClosingId == null && r.State != FiscalState.Open);

    private static ClosingMaster Master(BusinessRow b, TillRow t) => new(b.Name, b.Street, b.PostalCode, b.City, b.TaxNumber, b.VatId, t.Serial, t.Name, Version,
        t.Device!.Serial, t.Device.Algorithm, t.Device.TimeFormat, t.Device.Encoding, t.Device.PublicKey, t.Device.Certificate, t.Device.IsTest, "Europe/Berlin");
}

/// <summary>Once a minute: what was left over at the devices, and the closings of the days that are over.</summary>
public sealed class FiscalWorker(IServiceScopeFactory scopes, ILogger<FiscalWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the host ends
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<FiscalService>().TidyAsync(ct);
            await scope.ServiceProvider.GetRequiredService<ClosingService>().CloseOldAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The records for the tax office could not be tidied up; the next try is in a minute.");
        }
    }
}
