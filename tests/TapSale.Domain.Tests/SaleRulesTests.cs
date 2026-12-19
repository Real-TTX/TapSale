using System.Text.Json.Nodes;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>What a sale comes to, why it is refused, its cancellation, the shift it counts in, what a drawer should hold.</summary>
public sealed class SaleRulesTests
{
    private const string Noon = "2026-06-20T17:00:00Z";

    private static readonly DateTimeOffset Now = Sample.At("2026-06-20T18:00:00Z");

    private static SaleComputation Compute(SaleInput input) => SaleRules.Compute(input, Sample.VersionOf, Now);

    [Fact]
    public void A_sale_takes_names_and_prices_from_the_versions()
    {
        var sale = Compute(Sample.Input(1, Noon, 1250, 2000, null, (Sample.Cola, 1), (Sample.ColaNew, 1), (Sample.Sausage, 2), (Sample.Cup, 1), (Sample.CupBack, 1), (Sample.Free, 5)));

        Assert.True(sale.Ok);
        Assert.Equal(1250, sale.TotalCents);
        Assert.Equal(750, sale.ChangeCents);
        Assert.Equal([250, 300, 700, 200, -200, 0], sale.Lines.Select(l => l.TotalCents));
        Assert.Equal("Bratwurst", sale.Lines[2].Name);
        Assert.All(sale.Lines, l => Assert.True(l.PriceCents >= 0));
    }

    [Fact]
    public void A_payout_takes_no_cash()
    {
        var sale = Compute(Sample.Input(1, Noon, -400, 5000, null, (Sample.CupBack, 2)));
        Assert.True(sale.Ok);
        Assert.Null(sale.TenderedCents);
        Assert.Null(sale.ChangeCents);
    }

    [Theory]
    [InlineData(250, 250L, SaleErrors.TotalMismatch)]
    [InlineData(350, null, SaleErrors.InsufficientCash)]
    [InlineData(350, 349L, SaleErrors.InsufficientCash)]
    [InlineData(350, 350L, null)]
    public void The_total_and_the_cash_have_to_fit(long total, long? tendered, string? error)
        => Assert.Equal(error, Compute(Sample.Input(1, Noon, total, tendered, null, (Sample.Sausage, 1))).Error);

    [Fact]
    public void A_sale_that_cannot_be_one_is_invalid()
    {
        var good = Sample.Input(1, Noon, 350, 350, null, (Sample.Sausage, 1));
        Assert.Null(Compute(good).Error);
        Assert.Equal(SaleErrors.Invalid, Compute(good with { Id = Guid.Empty }).Error);
        Assert.Equal(SaleErrors.Invalid, Compute(good with { Lines = [] }).Error);
        Assert.Equal(SaleErrors.Invalid, Compute(good with { Lines = [good.Lines[0] with { Quantity = 0 }] }).Error);
        Assert.Equal(SaleErrors.Invalid, Compute(good with { Lines = [good.Lines[0] with { Quantity = 1000 }] }).Error);
        Assert.Equal(SaleErrors.Invalid, Compute(good with { SoldAt = Now.AddDays(1).AddSeconds(1) }).Error);
        Assert.Null(Compute(good with { SoldAt = Now.AddDays(1) }).Error);
        Assert.Null(Compute(good with { SoldAt = Now.AddYears(-3) }).Error);
        Assert.Equal(SaleErrors.ProductUnknown, Compute(good with { Lines = [good.Lines[0] with { VersionId = Sample.Cola.Id }] }).Error);
    }

    [Fact]
    public void A_cancellation_is_the_opposite_sale()
    {
        var sale = Sample.Sales[0];
        var cancellation = SaleRules.Cancel(sale, Sample.Id(99), Sample.Ben, "Web", null, Now);
        Assert.Equal(-sale.TotalCents, cancellation.TotalCents);
        Assert.Equal(sale.Id, cancellation.OriginalId);
        Assert.Equal(sale.Lines.Select(l => -l.TotalCents), cancellation.Lines.Select(l => l.TotalCents));
        Assert.Equal(sale.Lines.Select(l => l.Quantity), cancellation.Lines.Select(l => l.Quantity));
        Assert.Null(cancellation.TenderedCents);
        Assert.Throws<ArgumentException>(() => SaleRules.Cancel(cancellation, Sample.Id(98), Sample.Ben, "Web", null, Now));
    }

    /// <summary>REVIEW 7: the cancellation of a sale of a counted shift changed what that shift had expected.</summary>
    [Fact]
    public void A_cancellation_leaves_a_closed_shift_alone()
    {
        var closed = Sample.Evening;
        var open = Sample.BensShift;
        Assert.Equal(open.Id, SaleRules.ShiftOfCancellation(open, null));
        Assert.Equal(open.Id, SaleRules.ShiftOfCancellation(open, closed));
        Assert.Equal(open.Id, SaleRules.ShiftOfCancellation(closed, open));
        Assert.Null(SaleRules.ShiftOfCancellation(closed, null));
        Assert.Null(SaleRules.ShiftOfCancellation(closed, closed));
        Assert.Equal(open.Id, SaleRules.ShiftOfCancellation(null, open));
        Assert.Null(SaleRules.ShiftOfCancellation(null, null));
    }

    /// <summary>REVIEW 4: an offline sale belongs to the shift it was sold in, also when that one is closed by the time it arrives.</summary>
    [Fact]
    public void A_sale_may_name_a_closed_shift_it_was_sold_in()
    {
        static bool Fits(string at, string seller = "7", int list = 1) => SaleRules.FitsShift(Sample.Evening, Sample.Id(list), seller, Sample.At(at));
        Assert.True(Fits("2026-06-20T20:00:00Z"));
        Assert.True(Fits("2026-06-20T23:30:30Z"));
        Assert.False(Fits("2026-06-20T23:32:00Z"));
        Assert.False(Fits("2026-06-20T14:00:00Z"));
        Assert.False(Fits("2026-06-20T20:00:00Z", seller: "12"));
        Assert.False(Fits("2026-06-20T20:00:00Z", list: 2));
        Assert.True(SaleRules.FitsShift(Sample.BensShift, Sample.List, "12", Sample.At("2026-06-25T00:00:00Z")));
    }

    [Fact]
    public void A_drawer_holds_the_opening_cash_and_every_sale_of_the_shift()
    {
        Assert.Equal(10000 + 850 + 300 - 200 + 700, ShiftRules.Expected(Sample.Evening, Sample.Sales));
        Assert.Equal(5000, ShiftRules.Expected(Sample.BensShift, Sample.Sales));
        Assert.Equal(-450, ShiftRules.Difference(Sample.Evening.CountedCents, ShiftRules.Expected(Sample.Evening, Sample.Sales)));
        Assert.Null(ShiftRules.Difference(null, 1));
    }

    private static readonly (string Name, SaleInput Input)[] Cases =
    [
        ("two colas and a sausage, ten euros given", Sample.Input(1, Noon, 850, 1000, null, (Sample.Cola, 2), (Sample.Sausage, 1))),
        ("the same product in two versions", Sample.Input(2, Noon, 550, 550, null, (Sample.Cola, 1), (Sample.ColaNew, 1))),
        ("a deposit charged and one returned", Sample.Input(3, Noon, 250, 300, null, (Sample.Cola, 1), (Sample.Cup, 1), (Sample.CupBack, 1))),
        ("more deposit returned than bought: a payout, the cash sent is dropped", Sample.Input(4, Noon, -150, 1000, null, (Sample.Cola, 1), (Sample.CupBack, 2))),
        ("a total of zero takes no cash", Sample.Input(5, Noon, 0, null, null, (Sample.Free, 3))),
        ("999 of one", Sample.Input(6, Noon, 349650, 349650, null, (Sample.Sausage, 999))),
        ("a sale of a shift", Sample.Input(7, Noon, 350, 350, Sample.Evening.Id, (Sample.Sausage, 1))),
        ("a moment a day ahead", Sample.Input(8, "2026-06-21T18:00:00Z", 350, 350, null, (Sample.Sausage, 1))),
        ("more than a day ahead", Sample.Input(9, "2026-06-21T18:00:00.001Z", 350, 350, null, (Sample.Sausage, 1))),
        ("an empty id", Sample.Input(0, Noon, 350, 350, null, (Sample.Sausage, 1)) with { Id = Guid.Empty }),
        ("no lines", Sample.Input(10, Noon, 0, null, null)),
        ("a quantity of zero", Sample.Input(11, Noon, 0, null, null, (Sample.Sausage, 0))),
        ("a quantity below zero", Sample.Input(12, Noon, -350, null, null, (Sample.Sausage, -1))),
        ("a quantity of 1000", Sample.Input(13, Noon, 350000, 350000, null, (Sample.Sausage, 1000))),
        ("a version nobody knows", Sample.Input(14, Noon, 350, 350, null, (Sample.Sausage with { Id = Sample.Id(999) }, 1))),
        ("the version of another product", Sample.Input(15, Noon, 350, 350, null, (Sample.Sausage with { ProductId = Sample.Cola.ProductId }, 1))),
        ("another total than the prices come to", Sample.Input(16, Noon, 300, 350, null, (Sample.Sausage, 1))),
        ("less cash than the total", Sample.Input(17, Noon, 350, 349, null, (Sample.Sausage, 1))),
        ("no cash for a sale that costs something", Sample.Input(18, Noon, 350, null, null, (Sample.Sausage, 1))),
    ];

    private static readonly (string Name, Guid List, string Seller, string SoldAt, Shift Shift)[] ShiftCases =
    [
        ("in the open shift", Sample.List, "12", Noon, Sample.BensShift),
        ("an open shift takes a sale of any moment", Sample.List, "12", "2026-06-20T10:00:00Z", Sample.BensShift),
        ("sold while the shift was open, sent after it was closed", Sample.List, "7", "2026-06-20T22:00:00Z", Sample.Evening),
        ("sold after it was closed", Sample.List, "7", "2026-06-21T09:00:00Z", Sample.Evening),
        ("a minute of grace", Sample.List, "7", "2026-06-20T23:31:00Z", Sample.Evening),
        ("sold before it was opened", Sample.List, "7", "2026-06-20T14:00:00Z", Sample.Evening),
        ("the shift of somebody else", Sample.List, "12", "2026-06-20T22:00:00Z", Sample.Evening),
        ("the shift of another list", Sample.Id(2), "7", "2026-06-20T22:00:00Z", Sample.Evening),
    ];

    private static readonly (string Name, Shift? Original, Shift? Own)[] CancellationCases =
    [
        ("the shift of the sale is open", Sample.BensShift, null),
        ("the shift of the sale is open, the person has one too", Sample.BensShift, Sample.BensShift with { Id = Sample.Id(250), Seller = Sample.Anna }),
        ("the shift of the sale is closed, the person has an open one", Sample.Evening, Sample.BensShift),
        ("the shift of the sale is closed, the person has none", Sample.Evening, null),
        ("the sale had no shift, the person has an open one", null, Sample.BensShift),
        ("no shift at all", null, null),
    ];

    [Fact]
    public void Fixture_totals() => Fixture.Check("totals", new JsonObject
    {
        ["about"] = "What a sale comes to (TapSale.Domain SaleRules, ShiftRules). \"versions\": the versions of the list; \"now\": the clock of who computes. \"sales\": a SaleInput and " +
                    "the answer: \"error\" (docs/APP-API.md, Refusals), or lines, total, cash taken (none when the total is 0 or less) and change. \"shifts\": whether a sale may name a " +
                    "shift (a minute of grace at a closed one). \"cancellations\": the opposite sale. \"cancellationShifts\": the shift a cancellation counts in, from the shift of the " +
                    "sale and the open one of the person who cancels. \"expected\": the cash of a drawer from the opening cash and the totals of its sales, and counted minus expected. " +
                    "Written by TapSale's tests; every port must give the same answers.",
        ["now"] = Moments.Write(Now),
        ["versions"] = Fixture.Array(Sample.Versions, Fixture.Json),
        ["sales"] = Fixture.Array(Cases, c => new JsonObject { ["name"] = c.Name, ["input"] = Fixture.Json(c.Input), ["expect"] = Answer(Compute(c.Input)) }),
        ["shifts"] = Fixture.Array(ShiftCases, c => new JsonObject
        {
            ["name"] = c.Name, ["shift"] = Fixture.Json(c.Shift), ["listId"] = c.List, ["sellerId"] = c.Seller, ["soldAt"] = Moments.Write(Sample.At(c.SoldAt)),
            ["fits"] = SaleRules.FitsShift(c.Shift, c.List, c.Seller, Sample.At(c.SoldAt)),
        }),
        ["cancellations"] = Fixture.Array(Sample.Sales.Where(s => s.Kind == SaleKind.Sale).Take(4), s => new JsonObject
        {
            ["original"] = Fixture.Json(s), ["id"] = Sample.Id(400), ["by"] = Fixture.Json(Sample.Ben), ["device"] = "Web", ["cancelledAt"] = Moments.Write(Now),
            ["expect"] = Fixture.Json(SaleRules.Cancel(s, Sample.Id(400), Sample.Ben, "Web", null, Now)),
        }),
        ["cancellationShifts"] = Fixture.Array(CancellationCases, c => new JsonObject
        {
            ["name"] = c.Name, ["originalShift"] = c.Original is null ? null : Fixture.Json(c.Original), ["ownOpenShift"] = c.Own is null ? null : Fixture.Json(c.Own),
            ["expect"] = SaleRules.ShiftOfCancellation(c.Original, c.Own),
        }),
        ["expected"] = new JsonArray(
            Drawer(10000, [850, 300, -200, 700], 11200), Drawer(0, [], 0), Drawer(5000, [450, -450], null), Drawer(5000, [-6000], -1000)),
    });

    private static JsonObject Answer(SaleComputation result) => result.Error is { } error
        ? new JsonObject { ["error"] = error }
        : new JsonObject
        {
            ["lines"] = Fixture.Array(result.Lines, Fixture.Json), ["totalCents"] = result.TotalCents, ["tenderedCents"] = result.TenderedCents, ["changeCents"] = result.ChangeCents,
        };

    private static JsonObject Drawer(long opening, long[] totals, long? counted)
    {
        var expected = ShiftRules.Expected(opening, totals);
        return new JsonObject
        {
            ["openingCents"] = opening, ["totals"] = Fixture.Array(totals, t => JsonValue.Create(t)), ["expectedCents"] = expected, ["countedCents"] = counted,
            ["differenceCents"] = ShiftRules.Difference(counted, expected),
        };
    }
}
