using TapSale.Domain.Records;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Reports;

/// <summary>What a report looks at; what is null does not narrow it.</summary>
public sealed record ReportFilter
{
    /// <summary>The first day, in the time zone of the person.</summary>
    public DateOnly? From { get; set; }

    /// <summary>The last day (it counts).</summary>
    public DateOnly? To { get; set; }

    public Guid? ListId { get; set; }

    public Guid? ShiftId { get; set; }

    public string? SellerId { get; set; }
}

/// <summary>
/// The numbers of a list: revenue, how often something was sold, and both by product, day, seller and shift. Computed from the sales a place knows
/// (<see cref="Build"/>), so the server and an app that is offline show the same numbers. A cancellation counts where it happened (its day, its shift, its person), not
/// where the sale was. Amounts of different currencies are never added: the sales and shifts of one report come from lists of one currency.
/// </summary>
public sealed record Report
{
    /// <summary>Everything sold less what was paid out and cancelled.</summary>
    public long RevenueCents { get; set; }

    /// <summary>The sales (a cancelled one stays one).</summary>
    public int SaleCount { get; set; }

    /// <summary>The cancellations.</summary>
    public int CancellationCount { get; set; }

    /// <summary>By product, the highest revenue first.</summary>
    public List<ProductRow> ByProduct { get; set; } = [];

    /// <summary>The days something happened, in their order.</summary>
    public List<DayRow> ByDay { get; set; } = [];

    /// <summary>By seller, the highest revenue first.</summary>
    public List<SellerRow> BySeller { get; set; } = [];

    /// <summary>The shifts opened in the time of the report, the newest first, each with all of its sales: a drawer is counted as a whole.</summary>
    public List<ShiftRow> ByShift { get; set; } = [];

    /// <summary>By tax rate, the highest first; empty when nothing was sold with a rate. The tax is computed from the sum of a rate, so it can differ by a cent or two from the receipts added up.</summary>
    public List<TaxSum> ByTax { get; set; } = [];

    /// <summary>The report of these sales and shifts in a time zone.</summary>
    public static Report Build(IEnumerable<Sale> sales, IEnumerable<Shift> shifts, TimeZoneInfo zone, ReportFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(shifts);
        ArgumentNullException.ThrowIfNull(zone);
        filter ??= new ReportFilter();
        var start = filter.From is { } from ? Days.Start(from, zone) : (DateTimeOffset?)null;
        var end = filter.To is { } to ? Days.End(to, zone) : (DateTimeOffset?)null;
        bool InTime(DateTimeOffset at) => (start is null || at >= start) && (end is null || at < end);

        var known = sales.Where(s => (filter.ListId is null || s.ListId == filter.ListId) && (filter.SellerId is null || s.Seller.Id == filter.SellerId)
                                     && (filter.ShiftId is null || s.ShiftId == filter.ShiftId)).ToList();
        var counted = known.Where(s => InTime(s.SoldAt)).OrderBy(s => s.SoldAt).ThenBy(s => s.Id.ToString(), StringComparer.Ordinal).ToList();
        var report = new Report
        {
            RevenueCents = counted.Sum(s => s.TotalCents),
            SaleCount = counted.Count(s => s.Kind == SaleKind.Sale),
            CancellationCount = counted.Count(s => s.Kind == SaleKind.Cancellation),
        };

        var products = new Dictionary<Guid, ProductRow>();
        foreach (var sale in counted)
        {
            foreach (var line in sale.Lines)
            {
                if (!products.TryGetValue(line.ProductId, out var row))
                {
                    products[line.ProductId] = row = new ProductRow { ProductId = line.ProductId };
                }

                // the name and kind it was sold with last
                row.Name = line.Name;
                row.Kind = line.Kind;
                row.Quantity += sale.Kind == SaleKind.Cancellation ? -line.Quantity : line.Quantity;
                row.RevenueCents += line.TotalCents;
            }
        }

        report.ByProduct = [.. products.Values.OrderByDescending(p => p.RevenueCents).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.ProductId.ToString(), StringComparer.Ordinal)];
        report.ByTax = TaxRates.Sums(counted.SelectMany(s => s.Lines).Select(l => (l.TaxRate, l.TotalCents)));
        report.ByDay = [.. counted.GroupBy(s => Days.Of(s.SoldAt, zone)).OrderBy(g => g.Key).Select(g => new DayRow
        {
            Date = g.Key,
            RevenueCents = g.Sum(s => s.TotalCents),
            SaleCount = g.Count(s => s.Kind == SaleKind.Sale),
            CancellationCount = g.Count(s => s.Kind == SaleKind.Cancellation),
        })];
        report.BySeller = [.. counted.GroupBy(s => s.Seller.Id, StringComparer.Ordinal).Select(g => new SellerRow
        {
            Seller = new PersonName { Id = g.Key, Name = g.Last().Seller.Name },
            RevenueCents = g.Sum(s => s.TotalCents),
            SaleCount = g.Count(s => s.Kind == SaleKind.Sale),
            CancellationCount = g.Count(s => s.Kind == SaleKind.Cancellation),
        }).OrderByDescending(r => r.RevenueCents).ThenBy(r => r.Seller.Name, StringComparer.Ordinal).ThenBy(r => r.Seller.Id, StringComparer.Ordinal)];

        // a shift is a drawer: every sale of it counts, also one outside the days of the report
        var ofShift = known.Where(s => s.ShiftId is not null).ToLookup(s => s.ShiftId!.Value);
        report.ByShift = [.. shifts.Where(s => InTime(s.OpenedAt) && (filter.ListId is null || s.ListId == filter.ListId) && (filter.ShiftId is null || s.Id == filter.ShiftId)
                                               && (filter.SellerId is null || s.Seller.Id == filter.SellerId))
            .OrderByDescending(s => s.OpenedAt).ThenBy(s => s.Id.ToString(), StringComparer.Ordinal)
            .Select(s => ShiftRow.Of(s, ofShift[s.Id]))];
        return report;
    }
}

/// <summary>One product of a report.</summary>
public sealed record ProductRow
{
    public Guid ProductId { get; set; }

    /// <summary>As it was sold last.</summary>
    public string Name { get; set; } = string.Empty;

    public ProductKind Kind { get; set; }

    /// <summary>Sold less cancelled.</summary>
    public int Quantity { get; set; }

    public long RevenueCents { get; set; }
}

/// <summary>One day of a report.</summary>
public sealed record DayRow
{
    public DateOnly Date { get; set; }

    public long RevenueCents { get; set; }

    public int SaleCount { get; set; }

    public int CancellationCount { get; set; }
}

/// <summary>One person of a report.</summary>
public sealed record SellerRow
{
    public PersonName Seller { get; set; } = new();

    public long RevenueCents { get; set; }

    public int SaleCount { get; set; }

    public int CancellationCount { get; set; }
}

/// <summary>One shift of a report: what its drawer should hold and what was counted.</summary>
public sealed record ShiftRow
{
    public Guid ShiftId { get; set; }

    public string? Name { get; set; }

    public PersonName Seller { get; set; } = new();

    public DateTimeOffset OpenedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public long OpeningCents { get; set; }

    public long RevenueCents { get; set; }

    public int SaleCount { get; set; }

    public int CancellationCount { get; set; }

    /// <summary>The cash the drawer should hold.</summary>
    public long ExpectedCents { get; set; }

    public long? CountedCents { get; set; }

    /// <summary>Counted minus expected; null while the shift is open.</summary>
    public long? DifferenceCents { get; set; }

    /// <summary>The row of a shift from its sales.</summary>
    public static ShiftRow Of(Shift shift, IEnumerable<Sale> itsSales)
    {
        ArgumentNullException.ThrowIfNull(shift);
        var sales = itsSales.ToList();
        var expected = ShiftRules.Expected(shift.OpeningCents, sales.Select(s => s.TotalCents));
        return new ShiftRow
        {
            ShiftId = shift.Id,
            Name = shift.Name,
            Seller = shift.Seller,
            OpenedAt = shift.OpenedAt,
            ClosedAt = shift.ClosedAt,
            OpeningCents = shift.OpeningCents,
            RevenueCents = sales.Sum(s => s.TotalCents),
            SaleCount = sales.Count(s => s.Kind == SaleKind.Sale),
            CancellationCount = sales.Count(s => s.Kind == SaleKind.Cancellation),
            ExpectedCents = expected,
            CountedCents = shift.CountedCents,
            DifferenceCents = ShiftRules.Difference(shift.CountedCents, expected),
        };
    }
}
