using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Domain.Reports;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>What the history, the report and the CSV look at: days in the time zone of the person; what is null does not narrow it.</summary>
public sealed record HistoryFilter
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public Guid? ListId { get; init; }

    public long? SellerId { get; init; }

    public Guid? ShiftId { get; init; }

    public SaleKind? Kind { get; init; }

    /// <summary>Only lists of this currency (ISO 4217): amounts of two currencies are never added.</summary>
    public string? Currency { get; init; }

    /// <summary>A product, a person, a list, the name of a shift, or the number of a receipt.</summary>
    public string? Search { get; init; }
}

/// <summary>A row of the history.</summary>
public sealed record HistoryRow(Sale Sale, string ListName, Currency Currency, string? ShiftName, bool IsCancelled);

/// <summary>One sale with everything its page shows.</summary>
public sealed record SaleDetails(Sale Sale, string ListName, Currency Currency, List<ReceiptRow> Receipt, Shift? Shift, Sale? Cancellation, Sale? Original, bool CanCancel);

/// <summary>A choice of a filter.</summary>
public sealed record NamedId(string Id, string Name);

/// <summary>What was sold, for the pages: the history, one sale, the report, the CSV. Everything starts with what the person may see (<see cref="Visibility"/>).</summary>
public sealed class HistoryService(TapSaleDb db, Fiscal.FiscalService fiscal)
{
    public async Task<(List<HistoryRow> Rows, int Total)> SearchAsync(SaleActor me, HistoryFilter filter, int page, int pageSize, bool ascending = false, CancellationToken ct = default)
    {
        var query = Filter(me, filter);
        var total = await query.CountAsync(ct);
        var ordered = ascending ? query.OrderBy(s => s.SoldAt).ThenBy(s => s.Revision) : query.OrderByDescending(s => s.SoldAt).ThenByDescending(s => s.Revision);
        var rows = await ordered.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).Include(s => s.Seller).Include(s => s.List).Include(s => s.Shift).Include(s => s.Lines)
            .AsSplitQuery().AsNoTracking().ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var cancelled = (await db.Sales.Where(s => s.OriginalId != null && ids.Contains(s.OriginalId.Value)).Select(s => s.OriginalId!.Value).ToListAsync(ct)).ToHashSet();
        return ([.. rows.Select(r => new HistoryRow(Mapping.Record(r), r.List!.Name, Currencies.Of(r.List.Currency), r.ShiftId is null ? null : r.Shift!.Name ?? Text.T("Shifts.Unnamed"), cancelled.Contains(r.Id)))], total);
    }

    /// <summary>One sale; null when the person does not see it.</summary>
    public async Task<SaleDetails?> GetAsync(SaleActor me, Guid id, CancellationToken ct = default)
    {
        var sale = await db.SalesOf(me.PersonId).AsNoTracking().Include(s => s.Seller).Include(s => s.List).Include(s => s.Shift!.Seller).Include(s => s.Lines).AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sale is null)
        {
            return null;
        }

        var cancellation = await db.SalesOf(me.PersonId).AsNoTracking().Include(s => s.Seller).Include(s => s.Lines).FirstOrDefaultAsync(s => s.OriginalId == id, ct);
        var original = sale.OriginalId is { } o ? await db.SalesOf(me.PersonId).AsNoTracking().Include(s => s.Seller).Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == o, ct) : null;
        var manages = await db.Lists.Where(l => l.Id == sale.ListId).AnyAsync(Visibility.Manages(me.PersonId), ct);
        var record = Mapping.Record(sale);
        // a sale of before the security device keeps the head it had
        var seller = record.Fiscal is null ? null : (await fiscal.SellersAsync([sale.List!.OwnerId], ct)).GetValueOrDefault(sale.List.OwnerId);
        var receipt = Receipt.Rows(record, new SaleList { Fiscal = seller, Name = sale.List!.Name, Currency = sale.List.Currency, ReceiptHeader = sale.List.ReceiptHeader, ReceiptFooter = sale.List.ReceiptFooter },
            Days.Zone(me.TimeZone), Languages.Current);
        return new SaleDetails(record, sale.List.Name, Currencies.Of(sale.List.Currency), receipt, sale.Shift is null ? null : Mapping.Record(sale.Shift), cancellation is null ? null : Mapping.Record(cancellation),
            original is null ? null : Mapping.Record(original), manages && sale.Kind == SaleKind.Sale && cancellation is null);
    }

    /// <summary>
    /// The currencies a report of this selection could be in: that of the list or shift it is about, else those of all lists the person sees, the one that was sold in last first.
    /// </summary>
    public async Task<List<Currency>> CurrenciesAsync(SaleActor me, HistoryFilter filter, CancellationToken ct = default)
    {
        var lists = db.ListsOf(me.PersonId);
        if (filter.ListId is { } list)
        {
            lists = lists.Where(l => l.Id == list);
        }

        if (filter.ShiftId is { } shift)
        {
            lists = lists.Where(l => db.Shifts.Any(s => s.Id == shift && s.ListId == l.Id));
        }

        var codes = await lists.OrderByDescending(l => db.Sales.Where(s => s.ListId == l.Id).Max(s => (DateTime?)s.SoldAt) ?? DateTime.UnixEpoch).ThenByDescending(l => l.UpdateDate)
            .Select(l => l.Currency).ToListAsync(ct);
        return codes.Count == 0 ? [Currencies.Of(null)] : [.. codes.Distinct().Select(Currencies.Of)];
    }

    /// <summary>
    /// The numbers of the sales the person sees, as every app computes them (<see cref="Report"/>). Only of one currency: the filter has to name it when their lists have
    /// several (<see cref="CurrenciesAsync"/>).
    /// </summary>
    public async Task<(Report Report, Dictionary<Guid, string> ListOfShift)> ReportAsync(SaleActor me, HistoryFilter filter, CancellationToken ct = default)
    {
        var zone = Days.Zone(me.TimeZone);
        var start = filter.From is { } from ? Days.Start(from, zone).UtcDateTime : DateTime.UnixEpoch;
        var end = filter.To is { } to ? Days.End(to, zone).UtcDateTime : DateTime.UnixEpoch.AddYears(500);
        var shifts = await db.ShiftsOf(me.PersonId).AsNoTracking()
            .Where(s => s.OpenedAt >= start && s.OpenedAt < end && (filter.ListId == null || s.ListId == filter.ListId) && (filter.SellerId == null || s.SellerId == filter.SellerId)
                        && (filter.ShiftId == null || s.Id == filter.ShiftId) && (filter.Currency == null || s.List!.Currency == filter.Currency))
            .Include(s => s.Seller).Include(s => s.List).ToListAsync(ct);

        // the sales of the days, and all those of the shifts that began in them: a drawer is counted as a whole
        var ofShifts = shifts.Select(s => s.Id).ToList();
        var sales = await db.SalesOf(me.PersonId).AsNoTracking()
            .Where(s => (filter.ListId == null || s.ListId == filter.ListId) && (filter.ShiftId == null || s.ShiftId == filter.ShiftId)
                        && (filter.Currency == null || s.List!.Currency == filter.Currency)
                        && ((s.SoldAt >= start && s.SoldAt < end) || (s.ShiftId != null && ofShifts.Contains(s.ShiftId.Value))))
            .Include(s => s.Seller).Include(s => s.Lines).AsSplitQuery().ToListAsync(ct);

        var records = sales.Select(Mapping.Record).ToList();
        var shiftRecords = shifts.Select(Mapping.Record).ToList();
        var report = Report.Build(records, shiftRecords, zone,
            new ReportFilter { From = filter.From, To = filter.To, ListId = filter.ListId, ShiftId = filter.ShiftId, SellerId = filter.SellerId is { } seller ? Mapping.IdOf(seller) : null });
        if (filter.SellerId is not null)
        {
            // the drawer of a shift holds the cancellations others made of its sales too
            report.ByShift = [.. shiftRecords.OrderByDescending(s => s.OpenedAt).ThenBy(s => s.Id.ToString(), StringComparer.Ordinal).Select(s => ShiftRow(s, records))];
        }

        return (report, shifts.ToDictionary(s => s.Id, s => s.List!.Name));

        static Domain.Reports.ShiftRow ShiftRow(Shift shift, List<Sale> all) => Domain.Reports.ShiftRow.Of(shift, all.Where(s => s.ShiftId == shift.Id));
    }

    /// <summary>The table of the sales for a spreadsheet, in the language and the time zone of the person.</summary>
    public async Task<byte[]> CsvAsync(SaleActor me, HistoryFilter filter, string language, CancellationToken ct = default)
    {
        var rows = await Filter(me, filter).AsNoTracking().Include(s => s.Seller).Include(s => s.List).Include(s => s.Shift).Include(s => s.Lines).AsSplitQuery().ToListAsync(ct);
        var lists = rows.Select(r => r.List!).DistinctBy(l => l.Id).ToDictionary(l => l.Id);
        var shifts = rows.Where(r => r.Shift is not null).Select(r => r.Shift!).DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.Name ?? Text.T("Shifts.Unnamed"));
        return SaleCsv.Bytes(SaleCsv.Write(rows.Select(Mapping.Record), id => lists.GetValueOrDefault(id)?.Name, id => lists.GetValueOrDefault(id)?.Currency, shifts.GetValueOrDefault, Days.Zone(me.TimeZone), language));
    }

    /// <summary>How many sales a list has (also those of others): what goes when it is deleted.</summary>
    public Task<int> CountAsync(Guid listId, CancellationToken ct = default) => db.Sales.CountAsync(s => s.ListId == listId, ct);

    /// <summary>The choices of the filters: the lists the person sees, and the people whose sales they see there.</summary>
    public async Task<(List<NamedId> Lists, List<NamedId> Sellers)> ChoicesAsync(SaleActor me, CancellationToken ct = default)
    {
        var lists = await db.ListsOf(me.PersonId).OrderBy(l => l.Name).Select(l => new NamedId(l.Id.ToString(), l.Name)).ToListAsync(ct);
        var sellers = await db.People.AsNoTracking().Where(p => db.SalesOf(me.PersonId).Any(s => s.SellerId == p.Id)).ToListAsync(ct);
        return (lists, [.. sellers.Select(p => new NamedId(Mapping.IdOf(p.Id), Mapping.NameOf(p))).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)]);
    }

    private IQueryable<SaleRow> Filter(SaleActor me, HistoryFilter filter)
    {
        var query = db.SalesOf(me.PersonId);
        var zone = Days.Zone(me.TimeZone);
        if (filter.From is { } from)
        {
            var start = Days.Start(from, zone).UtcDateTime;
            query = query.Where(s => s.SoldAt >= start);
        }

        if (filter.To is { } to)
        {
            var end = Days.End(to, zone).UtcDateTime;
            query = query.Where(s => s.SoldAt < end);
        }

        if (filter.ListId is { } list)
        {
            query = query.Where(s => s.ListId == list);
        }

        if (filter.SellerId is { } seller)
        {
            query = query.Where(s => s.SellerId == seller);
        }

        if (filter.ShiftId is { } shift)
        {
            query = query.Where(s => s.ShiftId == shift);
        }

        if (filter.Kind is { } kind)
        {
            query = query.Where(s => s.Kind == kind);
        }

        var search = filter.Search?.Trim().TrimStart('#');
        if (string.IsNullOrEmpty(search))
        {
            return query;
        }

        // the number of a receipt is the beginning of its id
        var number = search.Length >= 4 && search.All(c => char.IsAsciiHexDigit(c) || c == '-') ? search.ToLowerInvariant() + "%" : "-";
        var like = "%" + search.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        return query.Where(s => s.Lines.Any(l => EF.Functions.ILike(l.Name, like)) || EF.Functions.ILike(s.Seller!.DisplayName, like) || EF.Functions.ILike(s.List!.Name, like)
                                || (s.Shift != null && s.Shift.Name != null && EF.Functions.ILike(s.Shift.Name, like)) || EF.Functions.Like(s.Id.ToString(), number));
    }
}
