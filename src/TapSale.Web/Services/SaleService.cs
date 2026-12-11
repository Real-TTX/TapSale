using Microsoft.EntityFrameworkCore;
using TapSale.Web.Data;
using TapSale.Web.Models;

namespace TapSale.Web.Services;

/// <summary>What the till sends for one sale. <paramref name="Token"/> identifies it, so a sale that arrives twice is stored once.</summary>
public sealed record SaleInput(Guid Token, Guid DeviceToken, long SaleListId, DateTimeOffset SoldDate, long? TenderedCents, List<SaleLineInput> Lines);

/// <summary>One line of a sale: the product in the price version the till showed, and how many.</summary>
public sealed record SaleLineInput(long ProductId, int Version, int Quantity);

public enum SaleOutcome { Ok, BadRequest, Forbidden, NotFound, Conflict }

/// <summary>How a sale operation ended. <see cref="Error"/> is an English text for the client; only a refusal has one.</summary>
public record SaleResult(SaleOutcome Outcome, string? Error = null)
{
    public bool IsOk => Outcome == SaleOutcome.Ok;

    public static SaleResult Success() => new(SaleOutcome.Ok);
}

/// <summary>A <see cref="SaleResult"/> with what the operation produced when it went through.</summary>
public sealed record SaleResult<T>(SaleOutcome Outcome, string? Error, T? Value) : SaleResult(Outcome, Error)
{
    public static SaleResult<T> Success(T value) => new(SaleOutcome.Ok, null, value);

    public static SaleResult<T> Fail(SaleOutcome outcome, string? error = null) => new(outcome, error, default);
}

/// <summary>
/// Selling: taking in the sales the tills send, cancelling a sale, and opening and closing a cash shift. The signed-in user is the one
/// who sells; whether they may use a sale list is decided here, not by the caller.
/// </summary>
public sealed class SaleService(AppDbContext db, CurrentUser current)
{
    /// <summary>The most sales one sync takes; a till that has more sends the rest with the next one.</summary>
    public const int MaxSalesPerSync = 100;

    /// <summary>
    /// Stores the sales a till sends, one after the other. Returns the tokens of the sales that are now stored (those that were already
    /// there count too). The first sale that cannot be taken ends the run: what came before it is stored, nothing after it.
    /// </summary>
    public async Task<SaleResult<List<Guid>>> SyncAsync(IReadOnlyList<SaleInput> sales)
    {
        if (sales.Count > MaxSalesPerSync) return SaleResult<List<Guid>>.Fail(SaleOutcome.BadRequest, "Too many sales.");
        var accepted = new List<Guid>();
        foreach (var input in sales)
        {
            if (await db.Sale.AnyAsync(x => x.Token == input.Token)) { accepted.Add(input.Token); continue; }
            if (!await CanUseListAsync(input.SaleListId)) return SaleResult<List<Guid>>.Fail(SaleOutcome.Forbidden);
            if (input.Lines.Count == 0 || input.Lines.Any(x => x.Quantity <= 0 || x.Quantity > 999)) return SaleResult<List<Guid>>.Fail(SaleOutcome.BadRequest, "Invalid lines.");
            var keys = input.Lines.Select(x => new { x.ProductId, x.Version }).ToList();
            var productIds = keys.Select(x => x.ProductId).Distinct().ToList();
            var versions = await db.ProductPriceVersion.Where(x => productIds.Contains(x.ProductId)).ToListAsync();
            var soldDate = input.SoldDate.ToUniversalTime();
            var sale = new Models.Sale
            {
                Token = input.Token, DeviceToken = input.DeviceToken, UserId = current.Id, SaleListId = input.SaleListId,
                SoldDate = soldDate, SoldDateUnixMilliseconds = soldDate.ToUnixTimeMilliseconds(), Kind = SaleKind.Sale, TenderedCents = input.TenderedCents,
                CashShiftId = await db.CashShift.Where(x => x.UserId == current.Id && x.SaleListId == input.SaleListId && x.ClosedDate == null).Select(x => (long?)x.Id).FirstOrDefaultAsync(),
                CreateUserId = current.Id, UpdateUserId = current.Id
            };
            foreach (var line in input.Lines)
            {
                var version = versions.SingleOrDefault(x => x.ProductId == line.ProductId && x.Version == line.Version);
                if (version is null) return SaleResult<List<Guid>>.Fail(SaleOutcome.BadRequest, "Unknown product version.");
                var total = SaleCalculator.LineTotal(version.Kind, version.UnitPriceCents, line.Quantity);
                sale.Lines.Add(new SaleLine { ProductId = line.ProductId, ProductName = version.Name, ProductKind = version.Kind, ProductVersion = version.Version, UnitPriceCents = version.UnitPriceCents, Quantity = line.Quantity, LineTotalCents = total, CreateUserId = current.Id, UpdateUserId = current.Id });
            }
            sale.TotalCents = sale.Lines.Sum(x => x.LineTotalCents);
            if (sale.TotalCents > 0)
            {
                if (sale.TenderedCents is null || sale.TenderedCents < sale.TotalCents) return SaleResult<List<Guid>>.Fail(SaleOutcome.BadRequest, "Insufficient cash.");
                sale.ChangeCents = SaleCalculator.Change(sale.TotalCents, sale.TenderedCents.Value);
            }
            else { sale.TenderedCents = null; sale.ChangeCents = null; }
            db.Sale.Add(sale); await db.SaveChangesAsync(); accepted.Add(input.Token);
        }
        var session = await db.UserSession.SingleOrDefaultAsync(x => x.Token == current.SessionToken);
        if (session is not null) { session.LastSyncDate = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
        return SaleResult<List<Guid>>.Success(accepted);
    }

    /// <summary>Cancels a sale by booking the opposite sale. A sale can be cancelled once. Returns the id of the cancellation.</summary>
    public async Task<SaleResult<long>> CancelAsync(long id)
    {
        var original = await db.Sale.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id);
        if (original is null) return SaleResult<long>.Fail(SaleOutcome.NotFound);
        if (!current.IsAdmin && !await CanUseListAsync(original.SaleListId)) return SaleResult<long>.Fail(SaleOutcome.Forbidden);
        if (original.Kind == SaleKind.Cancellation || await db.Sale.AnyAsync(x => x.OriginalSaleId == id)) return SaleResult<long>.Fail(SaleOutcome.Conflict, "Already cancelled.");
        var cancellationDate = DateTimeOffset.UtcNow;
        var cancellation = new Models.Sale
        {
            Token = Guid.NewGuid(), DeviceToken = current.SessionToken, UserId = current.Id, SaleListId = original.SaleListId, CashShiftId = original.CashShiftId, Kind = SaleKind.Cancellation,
            OriginalSaleId = original.Id, SoldDate = cancellationDate, SoldDateUnixMilliseconds = cancellationDate.ToUnixTimeMilliseconds(), TotalCents = -original.TotalCents, CreateUserId = current.Id, UpdateUserId = current.Id,
            Lines = original.Lines.Select(x => new SaleLine { ProductId = x.ProductId, ProductName = x.ProductName, ProductKind = x.ProductKind, ProductVersion = x.ProductVersion, UnitPriceCents = x.UnitPriceCents, Quantity = x.Quantity, LineTotalCents = -x.LineTotalCents, CreateUserId = current.Id, UpdateUserId = current.Id }).ToList()
        };
        db.Sale.Add(cancellation); await db.SaveChangesAsync();
        return SaleResult<long>.Success(cancellation.Id);
    }

    /// <summary>Opens a cash shift for the user on a sale list. A user has at most one open shift per list. Returns the token of the shift.</summary>
    public async Task<SaleResult<Guid>> OpenShiftAsync(long saleListId, long openingCents)
    {
        if (!await CanUseListAsync(saleListId)) return SaleResult<Guid>.Fail(SaleOutcome.Forbidden);
        if (await db.CashShift.AnyAsync(x => x.UserId == current.Id && x.SaleListId == saleListId && x.ClosedDate == null)) return SaleResult<Guid>.Fail(SaleOutcome.Conflict);
        var shift = new CashShift { Token = Guid.NewGuid(), UserId = current.Id, SaleListId = saleListId, OpeningCents = openingCents, OpenedDate = DateTimeOffset.UtcNow, CreateUserId = current.Id, UpdateUserId = current.Id };
        db.CashShift.Add(shift); await db.SaveChangesAsync();
        return SaleResult<Guid>.Success(shift.Token);
    }

    /// <summary>Closes the user's open shift with the counted cash and an optional name.</summary>
    public async Task<SaleResult> CloseShiftAsync(Guid token, long countedCents, string? name)
    {
        var shift = await db.CashShift.SingleOrDefaultAsync(x => x.Token == token && x.UserId == current.Id && x.ClosedDate == null);
        if (shift is null) return new SaleResult(SaleOutcome.NotFound);
        shift.Name = NormalizeShiftName(name);
        shift.CountedClosingCents = countedCents; shift.ClosedDate = DateTimeOffset.UtcNow; shift.UpdateUserId = current.Id;
        await db.SaveChangesAsync();
        return SaleResult.Success();
    }

    private Task<bool> CanUseListAsync(long listId) => current.IsAdmin
        ? db.SaleList.AnyAsync(x => x.Id == listId && x.IsActive)
        : db.UserSaleList.AnyAsync(x => x.UserId == current.Id && x.SaleListId == listId && x.SaleList.IsActive);

    private static string? NormalizeShiftName(string? name)
    {
        var value = name?.Trim();
        return string.IsNullOrEmpty(value) ? null : value[..Math.Min(value.Length, 120)];
    }
}
