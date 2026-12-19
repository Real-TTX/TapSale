using System.Globalization;
using System.Linq.Expressions;
using TapSale.Data;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>The rows as the records of the app API (TapSale.Domain), and back.</summary>
public static class Mapping
{
    /// <summary>The id of a person in the records: a string of the host.</summary>
    public static string IdOf(long personId) => personId.ToString(CultureInfo.InvariantCulture);

    public static bool TryPerson(string? id, out long personId) => long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out personId);

    /// <summary>The name of a person; somebody who is gone has none but "Deleted account".</summary>
    public static string NameOf(Person? person) => person is null || person.IsErased ? Text.T("People.Deleted") : person.DisplayName;

    public static PersonName NameRecord(Person? person, long id) => new() { Id = IdOf(id), Name = NameOf(person) };

    /// <summary>A moment for the database: UTC, whole milliseconds.</summary>
    public static DateTime Utc(DateTimeOffset moment) => Moments.Clean(moment).UtcDateTime;

    public static DateTimeOffset Moment(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    public static Category Record(CategoryRow c) => new() { Id = c.Id, Name = c.Name, Color = c.Color, Icon = c.Icon, SortOrder = c.SortOrder, IsActive = c.IsActive };

    public static Product Record(ProductRow p) => new()
    {
        Id = p.Id, VersionId = p.VersionId, Name = p.Name, PriceCents = p.PriceCents, Kind = p.Kind, TaxRate = p.TaxRate, Barcode = p.Barcode, CategoryId = p.CategoryId, Color = p.Color, Icon = p.Icon, ImageId = p.ImageId,
        SortOrder = p.SortOrder, IsActive = p.IsActive,
    };

    public static ProductVersion Record(VersionRow v) => new() { Id = v.Id, ProductId = v.ProductId, Name = v.Name, PriceCents = v.PriceCents, Kind = v.Kind, TaxRate = v.TaxRate };

    public static Shift Record(ShiftRow s) => new()
    {
        Id = s.Id, ListId = s.ListId, Seller = NameRecord(s.Seller, s.SellerId), Name = s.Name, OpeningCents = s.OpeningCents, OpenedAt = Moment(s.OpenedAt),
        ClosedAt = s.ClosedAt is { } closed ? Moment(closed) : null, CountedCents = s.CountedCents, Revision = s.Revision,
    };

    public static Sale Record(SaleRow s) => new()
    {
        Id = s.Id, ListId = s.ListId, ShiftId = s.ShiftId, Kind = s.Kind, OriginalId = s.OriginalId, Seller = NameRecord(s.Seller, s.SellerId), Device = s.Device,
        SoldAt = Moment(s.SoldAt), RecordedAt = Moment(s.RecordedAt), TotalCents = s.TotalCents, TenderedCents = s.TenderedCents, ChangeCents = s.ChangeCents, Revision = s.Revision,
        Fiscal = s.Stamp is null ? null : System.Text.Json.JsonSerializer.Deserialize<FiscalStamp>(s.Stamp, RecordFormat.Options),
        Lines = [.. s.Lines.OrderBy(l => l.Position).Select(l => new SaleLine
        {
            ProductId = l.ProductId, VersionId = l.VersionId, Name = l.Name, Kind = l.Kind, PriceCents = l.PriceCents, TaxRate = l.TaxRate, Quantity = l.Quantity, TotalCents = l.TotalCents,
        })],
    };

    /// <summary>The lines of a sale as rows, in their order.</summary>
    public static List<SaleLineRow> Rows(IEnumerable<SaleLine> lines) => [.. lines.Select((l, i) => new SaleLineRow
    {
        Position = i, ProductId = l.ProductId, VersionId = l.VersionId, Name = l.Name, Kind = l.Kind, PriceCents = l.PriceCents, TaxRate = l.TaxRate, Quantity = l.Quantity, TotalCents = l.TotalCents,
    })];
}

/// <summary>
/// Who sees what. Everything a person reads starts with one of these: the lists they own or are a member of; of the sales and shifts every one of the lists they own or
/// manage, and of the lists they sell at only their own – with the cancellations others made of them, or their drawer would not add up.
/// </summary>
public static class Visibility
{
    public static IQueryable<ListRow> ListsOf(this TapSaleDb db, long personId)
        => db.Lists.Where(l => l.OwnerId == personId || l.Members.Any(m => m.PersonId == personId));

    /// <summary>The lists whose sales a person sees all of.</summary>
    public static Expression<Func<ListRow, bool>> Manages(long personId)
        => l => l.OwnerId == personId || l.Members.Any(m => m.PersonId == personId && m.Role == ListRole.Manager);

    public static IQueryable<SaleRow> SalesOf(this TapSaleDb db, long personId)
        => db.Sales.Where(s => s.List!.OwnerId == personId
                               || s.List.Members.Any(m => m.PersonId == personId && (m.Role == ListRole.Manager || s.SellerId == personId
                                                                                    || s.Shift!.SellerId == personId || s.Original!.SellerId == personId)));

    public static IQueryable<ShiftRow> ShiftsOf(this TapSaleDb db, long personId)
        => db.Shifts.Where(s => s.List!.OwnerId == personId
                                || s.List.Members.Any(m => m.PersonId == personId && (m.Role == ListRole.Manager || s.SellerId == personId)));
}
