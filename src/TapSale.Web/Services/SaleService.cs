using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Domain.Texts;
using TapSale.Fiscal;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>A pending sale of the old TapSale's till (its IndexedDB store "TabSale"): the keys are the numbers of before.</summary>
public sealed record LegacySale
{
    public Guid Token { get; set; }

    public long SaleListId { get; set; }

    public DateTimeOffset SoldDate { get; set; }

    public long? TenderedCents { get; set; }

    public List<LegacySaleLine> Lines { get; set; } = [];
}

public sealed record LegacySaleLine
{
    public long ProductId { get; set; }

    public int Version { get; set; }

    public int Quantity { get; set; }
}

/// <summary>
/// Selling: taking in what the tills send, cancelling a sale, opening and closing a shift. Names, prices and totals are computed here from the versions of the products;
/// who may do what is decided here too. At a list with a security device (TSE) everything is written down for the tax office in the same transaction and signed right after it
/// (<see cref="FiscalService"/>); the answer carries the stamp for the receipt.
/// </summary>
public sealed class SaleService(TapSaleDb db, ListService lists, LiveSignals signals, TimeProvider clock, FiscalService fiscal, ClosingService closings)
{
    private DateTimeOffset Now => Moments.Clean(clock.GetUtcNow());

    /// <summary>
    /// Stores the sales a till sends, each on its own: one that cannot be taken is refused with its reason and holds up none of the others. A sale that is there already is
    /// answered as a duplicate, also when the same batch arrives twice at the same moment.
    /// </summary>
    /// <param name="me">Who sells.</param>
    /// <param name="sales">What was sold.</param>
    /// <param name="sentAt">The clock of the till when it sent them: a sale of long before is not signed any more, however wrong that clock is.</param>
    /// <param name="ct">The end of the request.</param>
    public async Task<SalesAnswer> TakeAsync(SaleActor me, IReadOnlyList<SaleInput?> sales, DateTimeOffset? sentAt = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sales);
        var answer = new SalesAnswer();
        var versions = new Dictionary<Guid, Dictionary<Guid, ProductVersion>>();
        var changed = new HashSet<Guid>();
        foreach (var sale in sales)
        {
            var (state, error, record) = sale is null ? (SaleState.Refused, SaleErrors.Invalid, null) : await TakeAsync(me, sale, (sentAt ?? Now) - sale.SoldAt, versions, ct);
            FiscalStamp? stamp = null;
            if (state == SaleState.Accepted)
            {
                changed.Add(sale!.ListId);
                stamp = record is { } id ? await fiscal.SignAsync(id, ct) : null;
            }
            else if (state == SaleState.Duplicate)
            {
                stamp = await StampAsync(sale!.Id, ct);
            }

            answer.Results.Add(new SaleResult { Id = sale?.Id ?? Guid.Empty, State = state, Error = error, Message = error is null ? null : DomainTexts.Refusal(error, Languages.Current), Fiscal = stamp });
        }

        foreach (var list in changed)
        {
            signals.Changed(await lists.PeopleOfAsync(list, ct));
        }

        return answer;
    }

    /// <summary>The stamp of a sale that is there; one that another call signs at this moment is waited for.</summary>
    private async Task<FiscalStamp?> StampAsync(Guid id, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            var stamp = (await db.Sales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)) is { } sale ? Mapping.Record(sale).Fiscal : null;
            if (stamp?.Error != FiscalService.Waiting || i >= 20)
            {
                return stamp;
            }

            await Task.Delay(250, ct);
        }
    }

    private async Task<(SaleState State, string? Error, Guid? Record)> TakeAsync(SaleActor me, SaleInput input, TimeSpan age, Dictionary<Guid, Dictionary<Guid, ProductVersion>> known, CancellationToken ct)
    {
        if (!SaleRules.IsWellFormed(input, Now))
        {
            return (SaleState.Refused, SaleErrors.Invalid, null);
        }

        var state = SaleState.Accepted;
        Guid? record = null;
        var outcome = await ListLock.RunAsync<string?>(db, input.ListId, async () =>
        {
            // what is there already was taken: the answer of the first time was lost
            if (await db.Sales.AsNoTracking().Where(s => s.Id == input.Id).Select(s => new { s.ListId, s.SellerId, s.Kind, s.TotalCents }).FirstOrDefaultAsync(ct) is { } there)
            {
                state = SaleState.Duplicate;
                return there.ListId == input.ListId && there.SellerId == me.PersonId && there.Kind == SaleKind.Sale && there.TotalCents == input.TotalCents
                    ? new Outcome<string?>(null)
                    : Refused(SaleErrors.IdTaken);
            }

            state = SaleState.Accepted;
            record = null;
            if (await lists.RoleAsync(me.PersonId, input.ListId, ct) is null)
            {
                return Refused(SaleErrors.ListUnknown);
            }

            if (input.ShiftId is { } shiftId)
            {
                var shift = await db.Shifts.AsNoTracking().Include(s => s.Seller).FirstOrDefaultAsync(s => s.Id == shiftId, ct);
                if (shift is null || !SaleRules.FitsShift(Mapping.Record(shift), input.ListId, Mapping.IdOf(me.PersonId), input.SoldAt))
                {
                    return Refused(SaleErrors.ShiftUnknown);
                }
            }

            // a version never changes, so what one sale of the batch looked up serves the next; one that is missing may have come since
            if (!known.TryGetValue(input.ListId, out var versions) || input.Lines.Any(l => !versions.ContainsKey(l.VersionId)))
            {
                known[input.ListId] = versions = await db.Versions.AsNoTracking().Where(v => v.Product!.ListId == input.ListId).ToDictionaryAsync(v => v.Id, Mapping.Record, ct);
            }

            var sale = SaleRules.Compute(input, versions.GetValueOrDefault, Now);
            if (sale.Error is { } error)
            {
                return Refused(error);
            }

            if (await db.Lists.AsNoTracking().FirstAsync(l => l.Id == input.ListId, ct) is { IsFiscal: true } list)
            {
                record = await fiscal.WriteAsync(me, list, new FiscalEntry(FiscalKind.Sale, input.Id, input.TillId, [.. sale.Lines], input.StartedAt ?? input.SoldAt, input.SoldAt,
                    input.TseError is { Length: > 0 } reason ? reason : age > FiscalRules.Late ? FiscalService.TooLate : null), ct);
            }

            db.Sales.Add(new SaleRow
            {
                Id = input.Id,
                ListId = input.ListId,
                ShiftId = input.ShiftId,
                Stamp = record is null ? null : WaitingStamp,
                Kind = SaleKind.Sale,
                SellerId = me.PersonId,
                Device = Cut(me.Device),
                SoldAt = Mapping.Utc(input.SoldAt),
                RecordedAt = Mapping.Utc(Now),
                TotalCents = sale.TotalCents,
                TenderedCents = sale.TenderedCents,
                ChangeCents = sale.ChangeCents,
                Revision = await ListLock.NextRevisionAsync(db, input.ListId, ct),
                Lines = Mapping.Rows(sale.Lines),
            });
            await db.SaveChangesAsync(ct);
            return new Outcome<string?>(null);
        }, ct);
        return outcome.Ok ? (state, null, record) : (SaleState.Refused, outcome.Problem!.Code, null);

        static Outcome<string?> Refused(string error) => new Problem(ProblemKind.Invalid, error, error);
    }

    /// <summary>What a sale says until its signature is there: never that its list has no security device.</summary>
    private static readonly string WaitingStamp = System.Text.Json.JsonSerializer.Serialize(new FiscalStamp { Error = FiscalService.Waiting }, RecordFormat.Options);

    /// <summary>
    /// The pending sales of a till of before the takeover (<see cref="Data.LegacyId"/>): their numbers become the ids of today, then they are sales like any other. Their id is
    /// the token of before. They carried no shift and no total: the sale counts in none and comes to what its versions say.
    /// </summary>
    public async Task<SalesAnswer> TakeLegacyAsync(SaleActor me, IReadOnlyList<LegacySale> sales, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sales);
        var oldLists = sales.Select(s => s.SaleListId).Distinct().ToList();
        var oldProducts = sales.SelectMany(s => s.Lines ?? []).Select(l => l.ProductId).Distinct().ToList();
        var listIds = await db.LegacyIds.Where(l => l.Kind == LegacyKind.List && oldLists.Contains(l.Old)).ToDictionaryAsync(l => l.Old, l => l.NewId, ct);
        var versionIds = await db.LegacyIds.Where(l => l.Kind == LegacyKind.Version && oldProducts.Contains(l.Old)).ToDictionaryAsync(l => (l.Old, l.OldVersion), l => l.NewId, ct);
        var ids = versionIds.Values.ToList();
        var versions = await db.Versions.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, Mapping.Record, ct);

        return await TakeAsync(me, [.. sales.Select(s =>
        {
            var lines = (s.Lines ?? []).Select(l => (Line: l, Version: versionIds.TryGetValue((l.ProductId, l.Version), out var id) ? versions.GetValueOrDefault(id) : null)).ToList();
            return new SaleInput
            {
                Id = s.Token,
                ListId = listIds.TryGetValue(s.SaleListId, out var list) ? list : NoList,
                SoldAt = s.SoldDate,
                TenderedCents = s.TenderedCents,
                TotalCents = lines.Sum(l => l.Version is { } v && l.Line.Quantity is >= Limits.MinQuantity and <= Limits.MaxQuantity ? SaleRules.LineTotal(v.Kind, v.PriceCents, l.Line.Quantity) : 0),
                Lines = [.. lines.Select(l => new SaleLineInput { ProductId = l.Version?.ProductId ?? Guid.Empty, VersionId = l.Version?.Id ?? Guid.Empty, Quantity = l.Line.Quantity })],
            };
        })], ct: ct);
    }

    /// <summary>A list nobody has: an old number that was not taken over is an unknown list, not a broken sale.</summary>
    private static readonly Guid NoList = new("00000000-0000-4000-8000-00000000dead");

    /// <summary>
    /// Cancels a sale by the opposite sale. Once: the same id again answers the cancellation there is, another one is a conflict. It counts in the shift of the sale while
    /// that is open, else in the open shift of who cancels, else in none (<see cref="SaleRules.ShiftOfCancellation"/>).
    /// </summary>
    public async Task<Outcome<Sale>> CancelAsync(SaleActor me, Guid saleId, CancelInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Id == Guid.Empty)
        {
            return Problem.Invalid("id", "Api.Invalid.Id");
        }

        var at = Moments.Clean(input.CancelledAt ?? Now);
        if (at > Now + Limits.ClockAhead || at <= DateTimeOffset.UnixEpoch)
        {
            return Problem.Invalid("cancelledAt", "Api.Invalid.Moment");
        }

        // only what the person sees can be cancelled; that they see it does not say they may
        if (await db.SalesOf(me.PersonId).Where(s => s.Id == saleId).Select(s => (Guid?)s.ListId).FirstOrDefaultAsync(ct) is not { } listId)
        {
            return Problem.NotFound();
        }

        Guid? record = null;
        var outcome = await ListLock.RunAsync<bool>(db, listId, async () =>
        {
            record = null;
            switch (await lists.RoleAsync(me.PersonId, listId, ct))
            {
                case null:
                    return Problem.NotFound();
                case ListRole.Seller:
                    return Problem.Forbidden();
            }

            if (await db.Sales.AsNoTracking().Where(s => s.Id == input.Id).Select(s => new { s.OriginalId }).FirstOrDefaultAsync(ct) is { } there)
            {
                return there.OriginalId == saleId ? false : Problem.Conflict(SaleErrors.IdTaken, "Sales.IdTaken");
            }

            var row = await db.Sales.AsNoTracking().Include(s => s.Lines).Include(s => s.Seller).Include(s => s.Shift).FirstOrDefaultAsync(s => s.Id == saleId, ct);
            if (row is null)
            {
                return Problem.NotFound();
            }

            if (row.Kind == SaleKind.Cancellation || await db.Sales.AnyAsync(s => s.OriginalId == saleId, ct))
            {
                return Problem.Conflict("already_cancelled", row.Kind == SaleKind.Cancellation ? "Sales.IsCancellation" : "Sales.AlreadyCancelled");
            }

            var own = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.ListId == listId && s.SellerId == me.PersonId && s.ClosedAt == null, ct);
            var shift = SaleRules.ShiftOfCancellation(row.Shift is null ? null : Mapping.Record(row.Shift), own is null ? null : Mapping.Record(own));
            var cancellation = SaleRules.Cancel(Mapping.Record(row), input.Id, new PersonName { Id = Mapping.IdOf(me.PersonId) }, Cut(me.Device), shift, at);
            if (await db.Lists.AsNoTracking().FirstAsync(l => l.Id == listId, ct) is { IsFiscal: true } list)
            {
                record = await fiscal.WriteAsync(me, list, new FiscalEntry(FiscalKind.Cancellation, cancellation.Id, input.TillId, [.. cancellation.Lines], at, at, (input.SentAt ?? Now) - at > FiscalRules.Late ? FiscalService.TooLate : null, saleId), ct);
            }

            db.Sales.Add(new SaleRow
            {
                Stamp = record is null ? null : WaitingStamp,
                Id = cancellation.Id,
                ListId = listId,
                ShiftId = cancellation.ShiftId,
                Kind = SaleKind.Cancellation,
                OriginalId = saleId,
                SellerId = me.PersonId,
                Device = cancellation.Device,
                SoldAt = Mapping.Utc(at),
                RecordedAt = Mapping.Utc(Now),
                TotalCents = cancellation.TotalCents,
                Revision = await ListLock.NextRevisionAsync(db, listId, ct),
                Lines = Mapping.Rows(cancellation.Lines),
            });
            await db.SaveChangesAsync(ct);
            return new Outcome<bool>(true, Created: true);
        }, ct);
        if (!outcome.Ok)
        {
            return outcome.Problem!;
        }

        if (record is { } id)
        {
            await fiscal.SignAsync(id, ct);
        }

        if (outcome.Created)
        {
            signals.Changed(await lists.PeopleOfAsync(listId, ct));
        }

        var sale = await db.Sales.AsNoTracking().Include(s => s.Lines).Include(s => s.Seller).FirstAsync(s => s.Id == input.Id, ct);
        return new Outcome<Sale>(Mapping.Record(sale), Created: outcome.Created);
    }

    // ---- shifts ------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Opens a shift of the person at a list; they have at most one open there. The same id again answers the shift there is.</summary>
    public async Task<Outcome<Shift>> OpenShiftAsync(SaleActor me, Guid id, ShiftInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (id == Guid.Empty || input.ListId == Guid.Empty)
        {
            return Problem.Invalid(id == Guid.Empty ? "id" : "listId", "Api.Invalid.Id");
        }

        if (input.OpeningCents is < 0 or > Limits.MaxCashCents)
        {
            return Problem.Invalid("openingCents", "Shifts.Amount.Invalid");
        }

        var at = Moments.Clean(input.OpenedAt ?? Now);
        if (at > Now + Limits.ClockAhead || at <= DateTimeOffset.UnixEpoch)
        {
            return Problem.Invalid("openedAt", "Api.Invalid.Moment");
        }

        var cash = new List<FiscalEntry>();
        if (input.OpeningCents > 0)
        {
            cash.Add(new FiscalEntry(FiscalKind.CashIn, null, input.TillId, [FiscalService.CashLine("Geldtransit", input.OpeningCents)], at, at, (input.SentAt ?? Now) - at > FiscalRules.Late ? FiscalService.TooLate : null));
        }

        return await ShiftAsync(me, input.ListId, id, cash, isEnd: false, async () =>
        {
            if (await lists.RoleAsync(me.PersonId, input.ListId, ct) is null)
            {
                return Problem.NotFound();
            }

            if (await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct) is { } there)
            {
                return there.SellerId == me.PersonId && there.ListId == input.ListId ? false : Problem.NotFound();
            }

            if (await db.Shifts.AnyAsync(s => s.ListId == input.ListId && s.SellerId == me.PersonId && s.ClosedAt == null, ct))
            {
                return Problem.Conflict("shift_open", "Shifts.AlreadyOpen");
            }

            db.Shifts.Add(new ShiftRow
            {
                Id = id, ListId = input.ListId, SellerId = me.PersonId, OpeningCents = input.OpeningCents, OpenedAt = Mapping.Utc(at),
                Revision = await ListLock.NextRevisionAsync(db, input.ListId, ct),
            });
            await db.SaveChangesAsync(ct);
            return new Outcome<bool>(true, Created: true);
        }, ct);
    }

    /// <summary>Closes the person's own shift with the cash they counted. A closed shift stays as it was counted; the same values again are answered as done.</summary>
    public async Task<Outcome<Shift>> CloseShiftAsync(SaleActor me, Guid id, ShiftCloseInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.CountedCents is < -Limits.MaxCashCents or > Limits.MaxCashCents)
        {
            return Problem.Invalid("countedCents", "Shifts.Amount.Invalid");
        }

        var name = Limits.CleanName(input.Name);
        if (name.Length > Limits.ShiftName)
        {
            return Problem.Invalid("name", "Api.Invalid.TooLong", Limits.ShiftName);
        }

        var at = Moments.Clean(input.ClosedAt ?? Now);
        if (at > Now + Limits.ClockAhead)
        {
            return Problem.Invalid("closedAt", "Api.Invalid.Moment");
        }

        if (await db.ShiftsOf(me.PersonId).Where(s => s.Id == id).Select(s => new { s.ListId, s.SellerId }).FirstOrDefaultAsync(ct) is not { } found)
        {
            return Problem.NotFound();
        }

        if (found.SellerId != me.PersonId)
        {
            return Problem.Forbidden();
        }

        var cash = new List<FiscalEntry>();
        return await ShiftAsync(me, found.ListId, id, cash, isEnd: true, async () =>
        {
            cash.Clear();
            var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == id, ct);
            if (shift is null || await lists.RoleAsync(me.PersonId, found.ListId, ct) is null)
            {
                return Problem.NotFound();
            }

            var called = name.Length == 0 ? null : name;
            if (shift.ClosedAt is not null)
            {
                return shift.CountedCents == input.CountedCents && shift.Name == called ? false : Problem.Conflict("shift_closed", "Shifts.AlreadyClosed");
            }

            // what differs is written down, and then the drawer is emptied: the next shift puts its change in again
            var expected = ShiftRules.Expected(shift.OpeningCents, await db.Sales.Where(s => s.ShiftId == id).Select(s => s.TotalCents).ToListAsync(ct));
            var late = (input.SentAt ?? Now) - at > FiscalRules.Late ? FiscalService.TooLate : null;
            if (input.CountedCents != expected)
            {
                cash.Add(new FiscalEntry(FiscalKind.Difference, null, input.TillId, [FiscalService.CashLine("Kassendifferenz", input.CountedCents - expected)], at, at, late));
            }

            if (input.CountedCents != 0)
            {
                cash.Add(new FiscalEntry(FiscalKind.CashOut, null, input.TillId, [FiscalService.CashLine("Geldtransit", -input.CountedCents)], at, at, late));
            }

            shift.Name = called;
            shift.CountedCents = input.CountedCents;
            shift.ClosedAt = Mapping.Utc(at) < shift.OpenedAt ? shift.OpenedAt : Mapping.Utc(at);
            shift.Revision = await ListLock.NextRevisionAsync(db, found.ListId, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>A change of a shift, with the cash it moves at a list with a security device; its end closes the till.</summary>
    private async Task<Outcome<Shift>> ShiftAsync(SaleActor me, Guid listId, Guid id, List<FiscalEntry> cash, bool isEnd, Func<Task<Outcome<bool>>> change, CancellationToken ct)
    {
        var records = new List<Guid>();
        var outcome = await ListLock.RunAsync<bool>(db, listId, async () =>
        {
            records.Clear();
            var done = await change();
            if (done is { Ok: true, Value: true } && await db.Lists.AsNoTracking().FirstAsync(l => l.Id == listId, ct) is { IsFiscal: true } list)
            {
                foreach (var entry in cash)
                {
                    if (await fiscal.WriteAsync(me, list, entry, ct) is { } record)
                    {
                        records.Add(record);
                    }
                }
            }

            return done;
        }, ct);
        if (!outcome.Ok)
        {
            return outcome.Problem!;
        }

        foreach (var record in records)
        {
            await fiscal.SignAsync(record, ct);
        }

        if (isEnd && outcome.Value)
        {
            // every till this shift sold at
            var tills = await db.FiscalRecords.Where(r => records.Contains(r.Id) || (r.ClosingId == null && r.Number != null && db.Sales.Any(s => s.Id == r.SaleId && s.ShiftId == id))).Select(r => r.TillId).Distinct().ToListAsync(ct);
            foreach (var till in tills)
            {
                await closings.CloseAsync(till, ct);
            }
        }

        if (outcome.Value)
        {
            signals.Changed(await lists.PeopleOfAsync(listId, ct));
        }

        var shift = await db.Shifts.AsNoTracking().Include(s => s.Seller).FirstAsync(s => s.Id == id, ct);
        return new Outcome<Shift>(Mapping.Record(shift), Created: outcome.Created);
    }

    /// <summary>The person's open shifts, for the till: a sale names the one of its list.</summary>
    public async Task<List<Shift>> OpenShiftsAsync(long personId, CancellationToken ct = default)
        => [.. (await db.Shifts.AsNoTracking().Include(s => s.Seller).Where(s => s.SellerId == personId && s.ClosedAt == null).ToListAsync(ct)).Select(Mapping.Record)];

    /// <summary>The open shift of a person at a list with what its drawer should hold; null when there is none.</summary>
    public async Task<(Shift Shift, long ExpectedCents, int Sales)?> OpenShiftAsync(long personId, Guid listId, CancellationToken ct = default)
    {
        var shift = await db.Shifts.AsNoTracking().Include(s => s.Seller).FirstOrDefaultAsync(s => s.ListId == listId && s.SellerId == personId && s.ClosedAt == null, ct);
        if (shift is null)
        {
            return null;
        }

        var totals = await db.Sales.Where(s => s.ShiftId == shift.Id).Select(s => s.TotalCents).ToListAsync(ct);
        return (Mapping.Record(shift), ShiftRules.Expected(shift.OpeningCents, totals), totals.Count);
    }

    private static string Cut(string text) => text.Length <= 120 ? text : text[..120];
}
