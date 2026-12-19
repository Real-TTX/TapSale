using System.Globalization;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>A summer fair: one list, its products (one with two prices), two people, three shifts and their sales – the data of the fixtures.</summary>
internal static class Sample
{
    public static readonly Guid List = Id(1);

    public static readonly PersonName Anna = new() { Id = "7", Name = "Anna" };

    public static readonly PersonName Ben = new() { Id = "12", Name = "Ben" };

    public static readonly ProductVersion Cola = Version(10, 110, "Cola 0,5 l", 250);

    /// <summary>The same product after its price went up.</summary>
    public static readonly ProductVersion ColaNew = Version(10, 111, "Cola 0,5 l", 300);

    public static readonly ProductVersion Sausage = Version(11, 120, "Bratwurst", 350);

    public static readonly ProductVersion Cup = Version(12, 130, "Becherpfand", 200, ProductKind.DepositCharge);

    public static readonly ProductVersion CupBack = Version(13, 140, "Becher zurück", 200, ProductKind.DepositReturn);

    public static readonly ProductVersion Free = Version(14, 150, "Leitungswasser", 0);

    public static readonly ProductVersion Nasty = Version(15, 160, "=1+1;\"Bier\"", 400);

    public static readonly ProductVersion[] Versions = [Cola, ColaNew, Sausage, Cup, CupBack, Free, Nasty];

    public static readonly Shift Evening = new()
    {
        Id = Id(201), ListId = List, Seller = Anna, Name = "Samstag, Abend", OpeningCents = 10000, OpenedAt = At("2026-06-20T15:00:00Z"), ClosedAt = At("2026-06-20T23:30:00Z"), CountedCents = 11200, Revision = 20,
    };

    public static readonly Shift BensShift = new() { Id = Id(202), ListId = List, Seller = Ben, OpeningCents = 5000, OpenedAt = At("2026-06-20T16:00:00Z"), Revision = 3 };

    public static readonly Shift Empty = new() { Id = Id(203), ListId = List, Seller = Anna, OpeningCents = 0, OpenedAt = At("2026-06-21T10:00:00Z"), ClosedAt = At("2026-06-21T10:05:00Z"), CountedCents = 0, Revision = 30 };

    public static readonly Shift[] Shifts = [Evening, BensShift, Empty];

    /// <summary>The sales in the order the server took them; one of them after midnight in Berlin and still the day before in UTC.</summary>
    public static readonly Sale[] Sales = MakeSales();

    public static Guid Id(int n) => Guid.Parse("00000000-0000-4000-8000-" + n.ToString("D12", CultureInfo.InvariantCulture));

    public static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    public static ProductVersion? VersionOf(Guid id) => Versions.FirstOrDefault(v => v.Id == id);

    public static SaleInput Input(int id, string soldAt, long total, long? tendered, Guid? shift, params (ProductVersion Version, int Quantity)[] lines) => new()
    {
        Id = Id(id),
        ListId = List,
        ShiftId = shift,
        SoldAt = At(soldAt),
        TotalCents = total,
        TenderedCents = tendered,
        Lines = [.. lines.Select(l => new SaleLineInput { ProductId = l.Version.ProductId, VersionId = l.Version.Id, Quantity = l.Quantity })],
    };

    public static Sale Sold(SaleInput input, PersonName seller, string device, long revision)
    {
        var result = SaleRules.Compute(input, VersionOf, input.SoldAt);
        Assert.Null(result.Error);
        return new Sale
        {
            Id = input.Id,
            ListId = input.ListId,
            ShiftId = input.ShiftId,
            Seller = seller,
            Device = device,
            SoldAt = input.SoldAt,
            RecordedAt = input.SoldAt.AddSeconds(2),
            TotalCents = result.TotalCents,
            TenderedCents = result.TenderedCents,
            ChangeCents = result.ChangeCents,
            Lines = [.. result.Lines],
            Revision = revision,
        };
    }

    private static Sale[] MakeSales()
    {
        var first = Sold(Input(301, "2026-06-20T15:10:00Z", 850, 1000, Evening.Id, (Cola, 2), (Sausage, 1)), Anna, "Kasse 1", 1);
        var withCup = Sold(Input(302, "2026-06-20T16:20:00Z", 450, 500, BensShift.Id, (Cola, 1), (Cup, 1)), Ben, "iPhone von Ben", 4);
        var dearer = Sold(Input(303, "2026-06-20T18:00:00Z", 300, 300, Evening.Id, (ColaNew, 1)), Anna, "Kasse 1", 5);
        var payout = Sold(Input(304, "2026-06-20T21:59:59.999Z", -200, null, Evening.Id, (CupBack, 1)), Anna, "Kasse 1", 6);
        var afterMidnight = Sold(Input(305, "2026-06-20T22:00:00Z", 700, 1000, Evening.Id, (Sausage, 2)), Anna, "Kasse 1", 7);
        var noShift = Sold(Input(306, "2026-06-21T11:00:00Z", 800, 800, null, (Nasty, 2), (Free, 3)), Ben, "iPhone von Ben", 9);
        var cancelled = SaleRules.Cancel(first, Id(307), Anna, "Web", SaleRules.ShiftOfCancellation(Evening, null), At("2026-06-21T12:00:00Z")) with { Revision = 10 };
        var cancelledInShift = SaleRules.Cancel(withCup, Id(308), Anna, "Web", SaleRules.ShiftOfCancellation(BensShift, null), At("2026-06-20T16:30:00Z")) with { Revision = 8 };
        return [first, withCup, cancelledInShift, dearer, payout, afterMidnight, noShift, cancelled];
    }

    private static ProductVersion Version(int product, int version, string name, long price, ProductKind kind = ProductKind.Product)
        => new() { Id = Id(version), ProductId = Id(product), Name = name, PriceCents = price, Kind = kind };
}
