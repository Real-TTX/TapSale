using TapSale.Domain.Records;

namespace TapSale.Domain.Selling;

/// <summary>Why a sale is refused: the codes of the app API.</summary>
public static class SaleErrors
{
    /// <summary>No lines, a quantity that is not 1 … 999, an empty id, a moment more than a day ahead.</summary>
    public const string Invalid = "invalid";

    /// <summary>The list does not exist for the person (any more).</summary>
    public const string ListUnknown = "list_unknown";

    /// <summary>A line names a product or a version the list does not have.</summary>
    public const string ProductUnknown = "product_unknown";

    /// <summary>The till showed another total than the products come to.</summary>
    public const string TotalMismatch = "total_mismatch";

    /// <summary>Less cash than the total.</summary>
    public const string InsufficientCash = "insufficient_cash";

    /// <summary>The shift is not one of the person at this list, or was not open when it was sold.</summary>
    public const string ShiftUnknown = "shift_unknown";

    /// <summary>The id belongs to something else already.</summary>
    public const string IdTaken = "id_taken";

    public static IReadOnlyList<string> All { get; } = [ListUnknown, ProductUnknown, TotalMismatch, InsufficientCash, ShiftUnknown, Invalid, IdTaken];
}

/// <summary>What a sale comes to: its lines with names and prices, or why it is refused (<see cref="SaleErrors"/>).</summary>
public sealed record SaleComputation(string? Error, IReadOnlyList<SaleLine> Lines, long TotalCents, long? TenderedCents, long? ChangeCents)
{
    public bool Ok => Error is null;

    public static SaleComputation Refused(string error) => new(error, [], 0, null, null);
}

/// <summary>What a sale comes to and why it is refused: the same on the till, in the apps and on the server.</summary>
public static class SaleRules
{
    /// <summary>The amount of one line: the price times the quantity, against the sale for a deposit returned.</summary>
    public static long LineTotal(ProductKind kind, long priceCents, int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(priceCents);
        ArgumentOutOfRangeException.ThrowIfLessThan(quantity, Limits.MinQuantity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, Limits.MaxQuantity);
        return checked((kind == ProductKind.DepositReturn ? -1L : 1L) * priceCents * quantity);
    }

    /// <summary>
    /// Computes a sale from the versions of the list (<paramref name="version"/>: by its id; null when the list has no such version). The total the till sent has to
    /// be the same, the cash has to be enough; a total of zero or less is a payout without cash taken.
    /// </summary>
    public static SaleComputation Compute(SaleInput input, Func<Guid, ProductVersion?> version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(version);
        if (!IsWellFormed(input, now))
        {
            return SaleComputation.Refused(SaleErrors.Invalid);
        }

        var lines = new List<SaleLine>(input.Lines.Count);
        foreach (var line in input.Lines)
        {
            if (version(line.VersionId) is not { } v || v.ProductId != line.ProductId)
            {
                return SaleComputation.Refused(SaleErrors.ProductUnknown);
            }

            lines.Add(new SaleLine
            {
                ProductId = line.ProductId,
                VersionId = line.VersionId,
                Name = v.Name,
                Kind = v.Kind,
                PriceCents = v.PriceCents,
                TaxRate = v.TaxRate,
                Quantity = line.Quantity,
                TotalCents = LineTotal(v.Kind, v.PriceCents, line.Quantity),
            });
        }

        var total = lines.Sum(l => l.TotalCents);
        if (total != input.TotalCents)
        {
            return SaleComputation.Refused(SaleErrors.TotalMismatch);
        }

        if (total <= 0)
        {
            return new SaleComputation(null, lines, total, null, null);
        }

        return input.TenderedCents is { } tendered && tendered >= total && tendered <= Math.Max(Limits.MaxCashCents, total)
            ? new SaleComputation(null, lines, total, tendered, tendered - total)
            : SaleComputation.Refused(SaleErrors.InsufficientCash);
    }

    /// <summary>Whether a sale can be one at all: ids, lines, quantities, and a moment that is not more than a day ahead.</summary>
    public static bool IsWellFormed(SaleInput input, DateTimeOffset now)
        => input.Id != Guid.Empty && input.ListId != Guid.Empty && input.ShiftId != Guid.Empty
           && input.Lines is { Count: > 0 and <= Limits.SaleLines }
           && input.Lines.All(l => l is not null && l.Quantity is >= Limits.MinQuantity and <= Limits.MaxQuantity)
           && input.SoldAt > DateTimeOffset.UnixEpoch && input.SoldAt <= now + Limits.ClockAhead;

    /// <summary>The opposite sale that cancels <paramref name="original"/>: the same lines, every amount with the other sign, no cash taken.</summary>
    public static Sale Cancel(Sale original, Guid id, PersonName by, string device, Guid? shiftId, DateTimeOffset cancelledAt)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Kind != SaleKind.Sale)
        {
            throw new ArgumentException("Only a sale can be cancelled.", nameof(original));
        }

        return new Sale
        {
            Id = id,
            ListId = original.ListId,
            ShiftId = shiftId,
            Kind = SaleKind.Cancellation,
            OriginalId = original.Id,
            Seller = by,
            Device = device,
            SoldAt = Moments.Clean(cancelledAt),
            RecordedAt = Moments.Clean(cancelledAt),
            TotalCents = -original.TotalCents,
            Lines = [.. original.Lines.Select(l => l with { TotalCents = -l.TotalCents })],
        };
    }

    /// <summary>
    /// The shift a cancellation counts in: the original's while it is open (<paramref name="originalShift"/>), else the open shift of the person who cancels at that
    /// list, else none. A shift that was counted and closed stays as it was counted.
    /// </summary>
    public static Guid? ShiftOfCancellation(Shift? originalShift, Shift? ownOpenShift)
        => originalShift is { ClosedAt: null } ? originalShift.Id : ownOpenShift is { ClosedAt: null } ? ownOpenShift.Id : null;

    /// <summary>
    /// Whether a sale may name a shift: one of the same person at the same list that is open, or that was open when the sale was sold (the till was offline and the
    /// sale arrives after the shift was counted). A minute of grace: the till and the place where the shift was closed need not share one clock.
    /// </summary>
    public static bool FitsShift(Shift shift, Guid listId, string sellerId, DateTimeOffset soldAt)
    {
        ArgumentNullException.ThrowIfNull(shift);
        return shift.ListId == listId && shift.Seller.Id == sellerId
               && (shift.ClosedAt is not { } closed || (soldAt >= shift.OpenedAt - ShiftGrace && soldAt <= closed + ShiftGrace));
    }

    /// <summary>The grace of <see cref="FitsShift"/>.</summary>
    public static readonly TimeSpan ShiftGrace = TimeSpan.FromMinutes(1);
}
