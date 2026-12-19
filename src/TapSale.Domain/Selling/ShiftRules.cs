using TapSale.Domain.Records;

namespace TapSale.Domain.Selling;

/// <summary>What the drawer of a shift should hold.</summary>
public static class ShiftRules
{
    /// <summary>The cash the drawer should hold: the opening cash and everything sold, paid out and cancelled in the shift.</summary>
    public static long Expected(long openingCents, IEnumerable<long> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        return openingCents + totals.Sum();
    }

    /// <summary>The same from the sales a client knows: those of the shift count, the others do not.</summary>
    public static long Expected(Shift shift, IEnumerable<Sale> sales)
    {
        ArgumentNullException.ThrowIfNull(shift);
        ArgumentNullException.ThrowIfNull(sales);
        return Expected(shift.OpeningCents, sales.Where(s => s.ShiftId == shift.Id).Select(s => s.TotalCents));
    }

    /// <summary>Counted minus expected: negative when cash is missing. Null while the shift is open.</summary>
    public static long? Difference(long? countedCents, long expectedCents) => countedCents - expectedCents;
}
