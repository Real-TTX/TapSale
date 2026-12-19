using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Fiscal;

/// <summary>What is written down for the tax office.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="SaleId">The sale or order; null for cash.</param>
/// <param name="TillId">What the app calls its till; null: an app from before, which has one by its name.</param>
/// <param name="Lines">What was sold, or the cash as one line.</param>
/// <param name="StartedAt">By the clock of the till.</param>
/// <param name="EndedAt">By the clock of the till.</param>
/// <param name="Error">Why it is not signed: the till went on without the device, or it arrives too late.</param>
/// <param name="OriginalSaleId">The sale a cancellation takes back.</param>
public sealed record FiscalEntry(
    FiscalKind Kind, Guid? SaleId, Guid? TillId, IReadOnlyList<SaleLine> Lines, DateTimeOffset StartedAt, DateTimeOffset EndedAt, string? Error = null, Guid? OriginalSaleId = null);

/// <summary>
/// The sales of a list with a certified security device (TSE, § 146a AO, KassenSichV): an order is begun at the device with its first product, and ended – signed – when it is
/// paid, given up or taken back; the change put into a drawer and taken out of it are signed too. Every record is written down first, with its number, and signed after that:
/// when the device does not answer, the record says so, the outage is written down, and selling goes on (AEAO on § 146a no. 1.14). Nothing is ever signed afterwards.
/// </summary>
public sealed class FiscalService(TapSaleDb db, FiskalyClient tse, FiscalSecrets secrets, TseGate gate, TimeProvider clock, ILogger<FiscalService> log)
{
    /// <summary>What a record says in the language of the tax office.</summary>
    public const string NotReached = "Keine Verbindung zur TSE", TooLate = "Ohne Verbindung verkauft, später übertragen", NotReady = "TSE nicht eingerichtet", Waiting = "Signatur steht aus";

    /// <summary>An order that nobody ended for so long is ended at the device.</summary>
    private static readonly TimeSpan Forgotten = TimeSpan.FromHours(6);

    private DateTimeOffset Now => Moments.Clean(clock.GetUtcNow());

    // ---- who sells -----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The head of the receipts of these owners.</summary>
    public async Task<Dictionary<long, FiscalSeller>> SellersAsync(IEnumerable<long> owners, CancellationToken ct = default)
    {
        var ids = owners.Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Businesses.AsNoTracking().Where(b => ids.Contains(b.OwnerId)).ToDictionaryAsync(b => b.OwnerId, b => new FiscalSeller
        {
            Name = b.Name, Street = b.Street, PostalCode = b.PostalCode, City = b.City, TaxNumber = b.TaxNumber, VatId = b.VatId, ExemptNote = b.ExemptNote, IsTest = b.IsTest,
        }, ct);
    }

    // ---- an order ------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>An order is begun: the device gives it its number and first moment. Without it the end does both at once.</summary>
    public async Task<Outcome<FiscalAnswer>> StartAsync(SaleActor me, Guid id, FiscalStartInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (id == Guid.Empty || input.TillId == Guid.Empty)
        {
            return Problem.Invalid(id == Guid.Empty ? "id" : "tillId", "Api.Invalid.Id");
        }

        if (await ListAsync(me, input.ListId, ct) is not { } list)
        {
            return Problem.NotFound();
        }

        if (!list.IsFiscal)
        {
            return Problem.Conflict("no_tse", "Fiscal.ListWithout");
        }

        var known = await db.FiscalRecords.AsNoTracking().Include(r => r.Till!.Device).FirstOrDefaultAsync(r => r.SaleId == id, ct);
        if (known is not null)
        {
            return known.ListId == input.ListId ? new FiscalAnswer { Id = id, Fiscal = StampOf(known) } : Problem.NotFound();
        }

        if (await DeviceAsync(list.OwnerId, ct) is not { } device)
        {
            return new FiscalAnswer { Id = id, Fiscal = new FiscalStamp { Error = NotReady, IsTest = true } };
        }

        db.ChangeTracker.Clear();
        var till = await TillAsync(device.Id, input.TillId, me.Device, ct);
        var row = new FiscalRow
        {
            Id = id, TillId = till.Id, SaleId = id, ListId = list.Id, ListName = list.Name, Kind = FiscalKind.Sale, StartedAt = Mapping.Utc(input.StartedAt), SellerId = Mapping.IdOf(me.PersonId),
        };
        db.FiscalRecords.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // the same order twice at the same moment
            db.ChangeTracker.Clear();
            return await StartAsync(me, id, input, ct);
        }

        db.ChangeTracker.Clear();
        await AtDeviceAsync(row.Id, isStart: true, ct);
        row = await db.FiscalRecords.AsNoTracking().Include(r => r.Till!.Device).FirstAsync(r => r.Id == row.Id, ct);
        return new FiscalAnswer { Id = id, Fiscal = StampOf(row) };
    }

    /// <summary>An order was given up: the device ends it, and it is written down with what stood in it.</summary>
    public async Task<Outcome<FiscalAnswer>> AbortAsync(SaleActor me, Guid id, FiscalAbortInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (id == Guid.Empty || input.TillId == Guid.Empty)
        {
            return Problem.Invalid(id == Guid.Empty ? "id" : "tillId", "Api.Invalid.Id");
        }

        if (await ListAsync(me, input.ListId, ct) is not { } list)
        {
            return Problem.NotFound();
        }

        if (!list.IsFiscal)
        {
            return Problem.Conflict("no_tse", "Fiscal.ListWithout");
        }

        var known = await db.FiscalRecords.AsNoTracking().Include(r => r.Till!.Device).FirstOrDefaultAsync(r => r.SaleId == id, ct);
        if (known is { Number: not null } || (known is not null && known.ListId != list.Id))
        {
            return known.ListId == list.Id ? new FiscalAnswer { Id = id, Fiscal = StampOf(known) } : Problem.NotFound(); // sold, or given up already
        }

        var wanted = (input.Lines ?? []).Select(l => l.VersionId).ToList();
        var versions = await db.Versions.AsNoTracking().Where(v => wanted.Contains(v.Id) && v.Product!.ListId == list.Id).ToDictionaryAsync(v => v.Id, Mapping.Record, ct);
        var lines = (input.Lines ?? []).Where(l => versions.ContainsKey(l.VersionId) && l.Quantity is >= Limits.MinQuantity and <= Limits.MaxQuantity).Select(l =>
        {
            var v = versions[l.VersionId];
            return new SaleLine
            {
                ProductId = v.ProductId, VersionId = v.Id, Name = v.Name, Kind = v.Kind, PriceCents = v.PriceCents, TaxRate = v.TaxRate, Quantity = l.Quantity,
                TotalCents = SaleRules.LineTotal(v.Kind, v.PriceCents, l.Quantity),
            };
        }).ToList();

        Guid? row = null;
        await ListLock.RunAsync<Done>(db, list.Id, async () =>
        {
            row = await WriteAsync(me, list, new FiscalEntry(FiscalKind.Abort, id, input.TillId, lines, input.StartedAt, input.EndedAt, known?.Transaction is null && (input.SentAt ?? Now) - input.EndedAt > FiscalRules.Late ? TooLate : null), ct);
            return Done.It;
        }, ct);
        return new FiscalAnswer { Id = id, Fiscal = row is { } r ? await SignAsync(r, ct) : new FiscalStamp { Error = NotReady, IsTest = true } };
    }

    // ---- writing down, signing -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes a record of a list with its number, in the transaction of the sale or shift it belongs to (the list is locked). <see cref="SignAsync"/> comes after the commit.
    /// Null when the owner has no device: the sale is taken all the same.
    /// </summary>
    public async Task<Guid?> WriteAsync(SaleActor me, ListRow list, FiscalEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(entry);
        if (await DeviceAsync(list.OwnerId, ct) is not { } device)
        {
            return null;
        }

        // the order that was begun for it; one that was ended already (given up by a till that then sold it all the same) is another record
        var row = entry.SaleId is { } sale ? await db.FiscalRecords.FirstOrDefaultAsync(r => r.SaleId == sale && r.Number == null, ct) : null;
        if (row is null)
        {
            var till = await TillAsync(device.Id, entry.TillId ?? TillOfName(list.OwnerId, me), me.Device, ct);
            var isTaken = entry.SaleId is { } wanted && await db.FiscalRecords.AnyAsync(r => r.Id == wanted, ct);
            row = new FiscalRow { Id = entry.SaleId is { } id && !isTaken ? id : Guid.NewGuid(), TillId = till.Id, StartedAt = Mapping.Utc(entry.StartedAt > entry.EndedAt ? entry.EndedAt : entry.StartedAt) };
            db.FiscalRecords.Add(row);
        }

        row.SaleId = entry.SaleId;
        row.ListId = list.Id;
        row.ListName = list.Name;
        row.Kind = entry.Kind;
        row.EndedAt = Mapping.Utc(entry.EndedAt);
        row.SellerId = Mapping.IdOf(me.PersonId);
        row.SellerName = await db.People.Where(p => p.Id == me.PersonId).Select(p => p.DisplayName).FirstOrDefaultAsync(ct) ?? string.Empty;
        row.TotalCents = entry.Kind == FiscalKind.Abort ? 0 : entry.Lines.Sum(l => l.TotalCents);
        row.Lines = JsonSerializer.Serialize(entry.Lines.ToList(), RecordFormat.Options);
        row.OriginalSaleId = entry.OriginalSaleId;
        var reason = entry.Error is { Length: > 0 } error ? Cut(error) : entry.Lines.FirstOrDefault(l => !FiscalRules.IsAllowed(l.TaxRate)) is { } odd ? Cut($"Steuersatz {TaxRates.Format(odd.TaxRate!.Value, "de")} nicht vorgesehen") : null;
        (row.State, row.Error) = reason is null ? (FiscalState.Open, Waiting) : (FiscalState.Failed, reason);
        await db.SaveChangesAsync(ct);
        row.Number = (await db.Database.SqlQuery<long>($"UPDATE tapsale.\"FiscalTill\" SET \"LastReceipt\" = \"LastReceipt\" + 1 WHERE \"Id\" = {row.TillId} RETURNING \"LastReceipt\" AS \"Value\"").ToListAsync(ct)).Single();
        await db.SaveChangesAsync(ct);
        return row.Id;
    }

    /// <summary>Ends a record at the device and keeps what it said, also at the sale. Never throws because of the device.</summary>
    public async Task<FiscalStamp?> SignAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        db.ChangeTracker.Clear();
        await AtDeviceAsync(id, isStart: false, CancellationToken.None); // the sale is made: a till that hangs up changes nothing about its signature
        var row = await db.FiscalRecords.AsNoTracking().Include(r => r.Till!.Device).FirstAsync(r => r.Id == id, CancellationToken.None);
        var stamp = StampOf(row);
        if (row is { SaleId: { } sale, ListId: { } list, Kind: FiscalKind.Sale or FiscalKind.Cancellation })
        {
            // the sale is told to the other tills again, now with its stamp
            var text = JsonSerializer.Serialize(stamp, RecordFormat.Options);
            await ListLock.RunAsync<Done>(db, list, async () =>
            {
                if (await db.Sales.AnyAsync(s => s.Id == sale && s.Stamp != text, CancellationToken.None))
                {
                    var revision = await ListLock.NextRevisionAsync(db, list, CancellationToken.None);
                    await db.Sales.Where(s => s.Id == sale).ExecuteUpdateAsync(s => s.SetProperty(x => x.Stamp, text).SetProperty(x => x.Revision, revision), CancellationToken.None);
                }

                return Done.It;
            }, CancellationToken.None);
        }

        return stamp;
    }

    /// <summary>One turn of a record at its device: its beginning, or its end (with the beginning, when that did not get through).</summary>
    private async Task AtDeviceAsync(Guid id, bool isStart, CancellationToken ct)
    {
        var row = await db.FiscalRecords.Include(r => r.Till!.Device).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row is null || row.State != FiscalState.Open || (isStart && row.Transaction is not null))
        {
            return;
        }

        var (till, device) = (row.Till!, row.Till!.Device!);
        var access = secrets.Access(await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.OwnerId == device.OwnerId, ct));
        string? problem = null;
        var isSkipped = false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(isStart ? TimeSpan.FromSeconds(60) : FiscalRules.Patience - TimeSpan.FromSeconds(1)); // the till waits a little longer than this
        try
        {
            if (access is null || device.State != TseState.Ready)
            {
                problem = NotReady;
            }
            else if (!isStart && gate.IsAway(device.Id))
            {
                (problem, isSkipped) = (NotReached, true);
            }
            else
            {
                using var turn = await gate.EnterAsync(device.Id, FiscalRules.Patience, limit.Token) ?? throw new TseException("The device is busy.");
                await db.Entry(row).ReloadAsync(limit.Token); // its beginning may have had the turn before
                await db.Entry(till).ReloadAsync(limit.Token);
                await RegisterAsync(access, device, till, limit.Token);
                var transaction = row.Transaction is null ? await tse.StartAsync(access, device.Id, till.Id, row.Id, limit.Token) : null;
                if (transaction is not null)
                {
                    (row.Transaction, row.Start, row.IsPending) = (transaction.Number, transaction.Start.UtcDateTime, true);
                    await db.SaveChangesAsync(CancellationToken.None);
                }

                if (!isStart)
                {
                    await FinishAsync(access, device, row, limit.Token);
                }

                gate.Answered(device.Id);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("The security device {Device} took too long for record {Record}.", device.Id, id);
            problem = NotReached;
        }
        catch (TseException ex)
        {
            log.LogWarning("The security device {Device} did not answer record {Record}: {Reason}", device.Id, id, ex.Message);
            problem = ex.Status is null or >= System.Net.HttpStatusCode.InternalServerError ? NotReached : Cut("TSE: " + ex.Message);
        }

        if (problem == NotReached && !isSkipped)
        {
            gate.Failed(device.Id);
        }

        if (problem is not null && !isStart)
        {
            // what the device perhaps heard is ended by the worker; the record stays without a signature
            (row.State, row.Error) = (FiscalState.Failed, problem);
            row.IsPending = row.IsPending || problem == NotReached;
        }

        await db.SaveChangesAsync(CancellationToken.None);
        await OutageAsync(device.Id, problem);
        db.ChangeTracker.Clear();
    }

    private async Task FinishAsync(TseAccess access, TseRow device, FiscalRow row, CancellationToken ct)
    {
        var lines = LinesOf(row);
        var isAbort = row.Kind == FiscalKind.Abort;
        var amounts = isAbort ? new long[FiscalRules.Slots] : FiscalRules.Amounts(lines.Select(l => (l.TaxRate, l.TotalCents)));
        var cash = isAbort ? 0 : row.TotalCents;
        var end = await tse.FinishAsync(access, device.Id, row.TillId, row.Id, revision: 2, amounts, cash, isAbort, ct);
        Keep(row, end, FiscalRules.ProcessData(isAbort ? FiscalRules.Abort : FiscalRules.Sale, amounts, cash));
    }

    private void Keep(FiscalRow row, TseTransaction end, string processData)
    {
        if (end is not { IsEnded: true, Signature: { Length: > 0 } signature, End: { } at })
        {
            throw new TseException("The answer has no signature.");
        }

        row.ProcessData = processData;
        row.Transaction = end.Number;
        row.Start = end.Start.UtcDateTime;
        row.End = at.UtcDateTime;
        row.Counter = end.Counter;
        row.Signature = signature;
        row.Code = end.Code;
        row.IsPending = false;
        (row.State, row.Error) = (FiscalState.Signed, null);
        if (end.Code is { } code && !code.Contains(";" + processData + ";", StringComparison.Ordinal))
        {
            // the device signed something else than what is written here: it counts what the device says, and somebody has to look
            log.LogError("The device signed other data for record {Record} than {Data}: {Code}", row.Id, processData, code);
            row.ProcessData = code.Split(';') is { Length: > 3 } parts ? parts[3] : processData;
        }
    }

    private async Task RegisterAsync(TseAccess access, TseRow device, TillRow till, CancellationToken ct)
    {
        if (till.RegisteredAt is null)
        {
            await tse.RegisterAsync(access, device.Id, secrets.Read(device.AdminPin) ?? throw new TseException("The PIN of the device cannot be read.", System.Net.HttpStatusCode.Unauthorized), till.Id, till.Serial, ct);
            till.RegisteredAt = Mapping.Utc(Now);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    // ---- the worker ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// What was left over, once a minute: records whose signing was cut off (a restart of the server) get the answer the device has for them or stay unsigned; orders nobody
    /// ended and transactions nothing came of are ended at the device.
    /// </summary>
    public async Task<int> TidyAsync(CancellationToken ct = default)
    {
        var cut = Mapping.Utc(Now - TimeSpan.FromMinutes(2));
        var old = Mapping.Utc(Now - Forgotten);
        var left = await db.FiscalRecords.AsNoTracking()
            .Where(r => (r.State == FiscalState.Open && r.Number != null && r.UpdateDate < cut) || (r.State == FiscalState.Open && r.Number == null && r.CreateDate < old) || (r.State == FiscalState.Failed && r.IsPending && r.UpdateDate < cut))
            .OrderBy(r => r.CreateDate).Take(50).Select(r => r.Id).ToListAsync(ct);
        foreach (var id in left)
        {
            await TidyAsync(id, ct);
        }

        return left.Count;
    }

    private async Task TidyAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var row = await db.FiscalRecords.Include(r => r.Till!.Device).FirstAsync(r => r.Id == id, ct);
        var device = row.Till!.Device!;
        var access = secrets.Access(await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.OwnerId == device.OwnerId, ct));
        if (access is null || device.State is not (TseState.Ready or TseState.Retired))
        {
            return;
        }

        try
        {
            var there = await tse.FindAsync(access, device.Id, row.Id, ct);
            if (row is { State: FiscalState.Open, Number: not null } && there is { IsEnded: true })
            {
                // signed, and the answer was lost on the way to the disk
                var lines = LinesOf(row);
                Keep(row, there, FiscalRules.ProcessData(row.Kind == FiscalKind.Abort ? FiscalRules.Abort : FiscalRules.Sale,
                    row.Kind == FiscalKind.Abort ? new long[FiscalRules.Slots] : FiscalRules.Amounts(lines.Select(l => (l.TaxRate, l.TotalCents))), row.Kind == FiscalKind.Abort ? 0 : row.TotalCents));
            }
            else
            {
                if (there is { IsEnded: false })
                {
                    await tse.FinishAsync(access, device.Id, row.TillId, row.Id, there.Revision + 1, new long[FiscalRules.Slots], 0, isAbort: true, ct);
                }

                if (row.Number is null)
                {
                    // nobody sold it and nobody gave it up: the browser was closed
                    if (there is null)
                    {
                        db.FiscalRecords.Remove(row);
                    }
                    else
                    {
                        await ForgetAsync(row, access, ct);
                    }
                }
                else if (row.State == FiscalState.Open)
                {
                    (row.State, row.Error) = (FiscalState.Failed, NotReached);
                }

                row.IsPending = false;
            }

            await db.SaveChangesAsync(CancellationToken.None);
            await OutageAsync(device.Id, null);
        }
        catch (TseException ex)
        {
            log.LogInformation("The security device {Device} could not be tidied up: {Reason}", device.Id, ex.Message);
            return;
        }

        if (row.Kind is FiscalKind.Sale or FiscalKind.Cancellation && row.Number is not null)
        {
            await SignAsync(row.Id, ct); // nothing is open any more: it only tells the sale
        }
    }

    /// <summary>The order a till never ended, as one that was given up.</summary>
    private async Task ForgetAsync(FiscalRow row, TseAccess access, CancellationToken ct)
    {
        var end = await tse.FindAsync(access, row.Till!.DeviceId, row.Id, ct) ?? throw new TseException("The transaction is gone.");
        row.Kind = FiscalKind.Abort;
        row.EndedAt = end.End?.UtcDateTime ?? Mapping.Utc(Now);
        row.SellerName = string.Empty;
        row.Number = (await db.Database.SqlQuery<long>($"UPDATE tapsale.\"FiscalTill\" SET \"LastReceipt\" = \"LastReceipt\" + 1 WHERE \"Id\" = {row.TillId} RETURNING \"LastReceipt\" AS \"Value\"").ToListAsync(ct)).Single();
        Keep(row, end, FiscalRules.ProcessData(FiscalRules.Abort, new long[FiscalRules.Slots], 0));
    }

    /// <summary>Writes down when a device was not there, and since when it is again.</summary>
    private async Task OutageAsync(Guid device, string? problem)
    {
        var open = await db.Outages.FirstOrDefaultAsync(o => o.DeviceId == device && o.To == null, CancellationToken.None);
        if (problem is not null && open is null)
        {
            db.Outages.Add(new OutageRow { DeviceId = device, From = Mapping.Utc(Now), Reason = problem });
        }
        else if (problem is null && open is not null)
        {
            open.To = Mapping.Utc(Now);
        }
        else
        {
            return;
        }

        await db.SaveChangesAsync(CancellationToken.None);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The stamp of a receipt.</summary>
    public static FiscalStamp StampOf(FiscalRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new FiscalStamp
        {
            Till = row.Till!.Serial, Number = row.Number, Device = row.Till.Device!.Serial, Transaction = row.Transaction, Counter = row.Counter,
            Start = row.Start is { } start ? Mapping.Moment(start) : null, End = row.End is { } end ? Mapping.Moment(end) : null, Signature = row.Signature, Code = row.Code,
            Error = row.State == FiscalState.Signed || row.Number is null ? null : row.Error ?? Waiting, IsTest = row.Till.Device.IsTest,
        };
    }

    public static List<SaleLine> LinesOf(FiscalRow row) => JsonSerializer.Deserialize<List<SaleLine>>(row?.Lines ?? "[]", RecordFormat.Options) ?? [];

    /// <summary>Cash put in, taken out or found to differ, as the one line of its record.</summary>
    public static SaleLine CashLine(string name, long cents) => new() { Name = name, PriceCents = Math.Abs(cents), Quantity = 1, TotalCents = cents };

    private Task<ListRow?> ListAsync(SaleActor me, Guid list, CancellationToken ct) => db.ListsOf(me.PersonId).AsNoTracking().FirstOrDefaultAsync(l => l.Id == list, ct);

    private async Task<TseRow?> DeviceAsync(long owner, CancellationToken ct)
        => await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => db.Businesses.Any(b => b.OwnerId == owner && b.DeviceId == d.Id) && d.State == TseState.Ready, ct);

    private async Task<TillRow> TillAsync(Guid device, Guid app, string name, CancellationToken ct)
    {
        var shown = name.Length > 120 ? name[..120] : name;
        var till = await db.Tills.FirstOrDefaultAsync(t => t.DeviceId == device && t.AppId == app, ct);
        if (till is null)
        {
            var id = Guid.NewGuid();
            var (serial, now) = ("TAPSALE-" + id.ToString("N")[..12].ToUpperInvariant(), Mapping.Utc(Now));
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tapsale."FiscalTill" ("Id", "DeviceId", "AppId", "Serial", "Name", "LastReceipt", "LastClosing", "CreateDate", "UpdateDate")
                VALUES ({id}, {device}, {app}, {serial}, {shown}, 0, 0, {now}, {now}) ON CONFLICT ("DeviceId", "AppId") DO NOTHING
                """, ct);
            till = await db.Tills.FirstAsync(t => t.DeviceId == device && t.AppId == app, ct);
        }

        till.Name = shown;
        return till;
    }

    /// <summary>The till of an app from before, which does not say which one it is: the same for the same person at a machine of the same name.</summary>
    private static Guid TillOfName(long owner, SaleActor me) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{owner}|{me.PersonId}|{me.Device}")).AsSpan(0, 16));

    private static string Cut(string text) => text.Length <= 200 ? text : text[..200];
}
