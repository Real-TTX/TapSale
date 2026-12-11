using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TapSale.Web.Data;
using TapSale.Web.Models;
using TapSale.Web.Services;

namespace TapSale.Tests;

public sealed class SaleServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private AppDbContext _db = null!;
    private AppUser _seller = null!;
    private AppUser _other = null!;
    private SaleList _list = null!;
    private Product _beer = null!;
    private Product _deposit = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();

        _seller = new AppUser { UserName = "seller", DisplayName = "Seller", PasswordHash = "x", Role = UserRole.User };
        _other = new AppUser { UserName = "other", DisplayName = "Other", PasswordHash = "x", Role = UserRole.User };
        _list = new SaleList { Name = "Bar" };
        _db.AddRange(_seller, _other, _list);
        await _db.SaveChangesAsync();

        _db.UserSaleList.Add(new UserSaleList { UserId = _seller.Id, SaleListId = _list.Id });
        _beer = new Product { SaleListId = _list.Id, Name = "Beer", UnitPriceCents = 350, Kind = ProductKind.Product };
        _deposit = new Product { SaleListId = _list.Id, Name = "Deposit back", UnitPriceCents = 200, Kind = ProductKind.DepositReturn };
        _db.AddRange(_beer, _deposit);
        await _db.SaveChangesAsync();

        _db.ProductPriceVersion.AddRange(
            new ProductPriceVersion { ProductId = _beer.Id, Version = 1, Name = "Beer", UnitPriceCents = 350, Kind = ProductKind.Product },
            new ProductPriceVersion { ProductId = _deposit.Id, Version = 1, Name = "Deposit back", UnitPriceCents = 200, Kind = ProductKind.DepositReturn });
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private SaleService ServiceFor(AppUser user, Guid? session = null)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim("session", (session ?? Guid.NewGuid()).ToString())
        ], "Test");
        var accessor = new FixedAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        return new SaleService(_db, new CurrentUser(accessor));
    }

    /// <summary>One user per service: <see cref="HttpContextAccessor"/> keeps its context in a static AsyncLocal, so a second one would replace the first one's user.</summary>
    private sealed class FixedAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private SaleInput SaleOf(long? tendered, params (long ProductId, int Quantity)[] lines) => new(
        Guid.NewGuid(), Guid.NewGuid(), _list.Id, DateTimeOffset.UtcNow, tendered,
        lines.Select(l => new SaleLineInput(l.ProductId, 1, l.Quantity)).ToList());

    [Fact]
    public async Task Sync_stores_a_sale_with_total_and_change()
    {
        var input = SaleOf(1000, (_beer.Id, 2));

        var result = await ServiceFor(_seller).SyncAsync([input]);

        Assert.True(result.IsOk);
        Assert.Equal(new[] { input.Token }, result.Value!);
        var sale = await _db.Sale.Include(x => x.Lines).SingleAsync();
        Assert.Equal(700, sale.TotalCents);
        Assert.Equal(300, sale.ChangeCents);
        Assert.Equal(_seller.Id, sale.UserId);
        Assert.Equal("Beer", sale.Lines.Single().ProductName);
    }

    [Fact]
    public async Task Sync_takes_a_sale_that_is_already_stored_only_once()
    {
        var input = SaleOf(1000, (_beer.Id, 1));
        var service = ServiceFor(_seller);

        await service.SyncAsync([input]);
        var again = await service.SyncAsync([input]);

        Assert.True(again.IsOk);
        Assert.Equal(new[] { input.Token }, again.Value!);
        Assert.Equal(1, await _db.Sale.CountAsync());
    }

    [Fact]
    public async Task Sync_refuses_not_enough_cash_but_a_deposit_return_needs_none()
    {
        var service = ServiceFor(_seller);

        var short_ = await service.SyncAsync([SaleOf(300, (_beer.Id, 1))]);
        var refund = await service.SyncAsync([SaleOf(null, (_deposit.Id, 1))]);

        Assert.Equal(SaleOutcome.BadRequest, short_.Outcome);
        Assert.Equal("Insufficient cash.", short_.Error);
        Assert.True(refund.IsOk);
        var stored = await _db.Sale.SingleAsync();
        Assert.Equal(-200, stored.TotalCents);
        Assert.Null(stored.TenderedCents);
        Assert.Null(stored.ChangeCents);
    }

    [Fact]
    public async Task Sync_refuses_bad_lines_unknown_versions_and_too_many_sales()
    {
        var service = ServiceFor(_seller);

        Assert.Equal("Invalid lines.", (await service.SyncAsync([SaleOf(1000, (_beer.Id, 0))])).Error);
        Assert.Equal("Invalid lines.", (await service.SyncAsync([SaleOf(1000)])).Error);

        var unknown = SaleOf(1000, (_beer.Id, 1)) with { Lines = [new SaleLineInput(_beer.Id, 9, 1)] };
        Assert.Equal("Unknown product version.", (await service.SyncAsync([unknown])).Error);

        var many = Enumerable.Range(0, SaleService.MaxSalesPerSync + 1).Select(_ => SaleOf(1000, (_beer.Id, 1))).ToList();
        Assert.Equal("Too many sales.", (await service.SyncAsync(many)).Error);
        Assert.Equal(0, await _db.Sale.CountAsync());
    }

    [Fact]
    public async Task Sync_refuses_a_list_the_user_may_not_use_and_stops_at_the_first_refusal()
    {
        var good = SaleOf(1000, (_beer.Id, 1));

        var foreign = await ServiceFor(_other).SyncAsync([SaleOf(1000, (_beer.Id, 1))]);
        var mixed = await ServiceFor(_seller).SyncAsync([good, SaleOf(100, (_beer.Id, 1))]);

        Assert.Equal(SaleOutcome.Forbidden, foreign.Outcome);
        Assert.Equal(SaleOutcome.BadRequest, mixed.Outcome);
        Assert.Equal(new[] { good.Token }, await _db.Sale.Select(x => x.Token).ToListAsync());
    }

    [Fact]
    public async Task Sync_books_the_sale_into_the_open_shift_and_notes_the_sync_on_the_session()
    {
        var session = Guid.NewGuid();
        _db.UserSession.Add(new UserSession { UserId = _seller.Id, Token = session, LastSeenDate = DateTimeOffset.UtcNow });
        await _db.SaveChangesAsync();
        var service = ServiceFor(_seller, session);
        var shift = await service.OpenShiftAsync(_list.Id, 5000);

        await service.SyncAsync([SaleOf(1000, (_beer.Id, 1))]);

        var sale = await _db.Sale.SingleAsync();
        Assert.Equal((await _db.CashShift.SingleAsync()).Id, sale.CashShiftId);
        Assert.True(shift.IsOk);
        Assert.NotNull((await _db.UserSession.SingleAsync()).LastSyncDate);
    }

    [Fact]
    public async Task Cancel_books_the_opposite_sale_once()
    {
        var service = ServiceFor(_seller);
        await service.SyncAsync([SaleOf(1000, (_beer.Id, 2))]);
        var original = await _db.Sale.SingleAsync();

        var first = await service.CancelAsync(original.Id);
        var second = await service.CancelAsync(original.Id);

        Assert.True(first.IsOk);
        var cancellation = await _db.Sale.Include(x => x.Lines).SingleAsync(x => x.Id == first.Value);
        Assert.Equal(SaleKind.Cancellation, cancellation.Kind);
        Assert.Equal(original.Id, cancellation.OriginalSaleId);
        Assert.Equal(-700, cancellation.TotalCents);
        Assert.Equal(-700, cancellation.Lines.Single().LineTotalCents);
        Assert.Equal(SaleOutcome.Conflict, second.Outcome);
        Assert.Equal("Already cancelled.", second.Error);
        Assert.Equal(SaleOutcome.Conflict, (await service.CancelAsync(first.Value)).Outcome);
    }

    [Fact]
    public async Task Cancel_knows_unknown_sales_and_refuses_other_users_lists_but_not_to_an_admin()
    {
        await ServiceFor(_seller).SyncAsync([SaleOf(1000, (_beer.Id, 1))]);
        var sale = await _db.Sale.SingleAsync();
        var admin = new AppUser { UserName = "boss", DisplayName = "Boss", PasswordHash = "x", Role = UserRole.Admin };
        _db.Add(admin);
        await _db.SaveChangesAsync();

        Assert.Equal(SaleOutcome.NotFound, (await ServiceFor(_seller).CancelAsync(9999)).Outcome);
        Assert.Equal(SaleOutcome.Forbidden, (await ServiceFor(_other).CancelAsync(sale.Id)).Outcome);
        Assert.True((await ServiceFor(admin).CancelAsync(sale.Id)).IsOk);
    }

    [Fact]
    public async Task A_shift_is_opened_once_per_list_and_closed_with_a_trimmed_name()
    {
        var service = ServiceFor(_seller);

        var opened = await service.OpenShiftAsync(_list.Id, 5000);
        var again = await service.OpenShiftAsync(_list.Id, 5000);
        var foreign = await ServiceFor(_other).OpenShiftAsync(_list.Id, 5000);
        var closed = await service.CloseShiftAsync(opened.Value, 5600, "  Saturday  ");
        var closedTwice = await service.CloseShiftAsync(opened.Value, 5600, null);

        Assert.True(opened.IsOk);
        Assert.Equal(SaleOutcome.Conflict, again.Outcome);
        Assert.Null(again.Error);
        Assert.Equal(SaleOutcome.Forbidden, foreign.Outcome);
        Assert.True(closed.IsOk);
        var shift = await _db.CashShift.SingleAsync();
        Assert.Equal("Saturday", shift.Name);
        Assert.Equal(5600, shift.CountedClosingCents);
        Assert.NotNull(shift.ClosedDate);
        Assert.Equal(SaleOutcome.NotFound, closedTwice.Outcome);
    }

    [Fact]
    public async Task A_shift_of_somebody_else_cannot_be_closed()
    {
        var opened = await ServiceFor(_seller).OpenShiftAsync(_list.Id, 0);

        var result = await ServiceFor(_other).CloseShiftAsync(opened.Value, 0, null);

        Assert.Equal(SaleOutcome.NotFound, result.Outcome);
    }
}
