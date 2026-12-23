namespace TapSale.Data;

/// <summary>When and by whom a row was written (filled by <see cref="TapSaleDb"/>).</summary>
public abstract class Audited
{
    public DateTime CreateDate { get; set; }

    public long? CreateUserId { get; set; }

    public DateTime UpdateDate { get; set; }

    public long? UpdateUserId { get; set; }
}

/// <summary>
/// A person of TapSale: the account of the host (its id is the key) with the name and address copied from it. A negative id is somebody whose account is gone or whose
/// data was deleted: their sales at the lists of others stay, without a name.
/// </summary>
public sealed class Person : Audited
{
    public long Id { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The sign-in name or address of the host, lower case.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Nobody any more (<see cref="Services.PeopleService.EraseAsync"/>): shown as "Deleted account".</summary>
    public bool IsErased { get; set; }
}

/// <summary>A sale list: what is sold at one event or counter. The id is made by the client.</summary>
public sealed class ListRow : Audited
{
    public Guid Id { get; set; }

    public long OwnerId { get; set; }

    public Person? Owner { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Currency { get; set; } = "EUR";

    /// <summary>The head of a receipt, its lines apart by a line feed; null: the name of the list.</summary>
    public string? ReceiptHeader { get; set; }

    public string? ReceiptFooter { get; set; }

    /// <summary>Its sales go through the certified security device (TSE) of its owner (<see cref="Fiscal.BusinessRow"/>).</summary>
    public bool IsFiscal { get; set; }

    public CategoryDisplayMode CategoryDisplayMode { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Counts every change of the list, its sales, its shifts and its members. Raised only under the lock of the list (<see cref="Services.ListLock"/>), and a sale or shift
    /// takes the number of its change: the feed reads them in this order without a gap.
    /// </summary>
    public long Revision { get; set; }

    public List<MemberRow> Members { get; set; } = [];

    public List<CategoryRow> Categories { get; set; } = [];

    public List<ProductRow> Products { get; set; } = [];
}

/// <summary>Somebody a list is shared with (never its owner).</summary>
public sealed class MemberRow : Audited
{
    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public long PersonId { get; set; }

    public Person? Person { get; set; }

    /// <summary><see cref="ListRole.Manager"/> or <see cref="ListRole.Seller"/>.</summary>
    public ListRole Role { get; set; }
}

public sealed class CategoryRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Color { get; set; } = Limits.DefaultColor;

    public string Icon { get; set; } = ProductIcons.Default;

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>A product in its present state; <see cref="VersionId"/> names the version with the same name, price, kind and tax rate.</summary>
public sealed class ProductRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public Guid VersionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public long PriceCents { get; set; }

    public ProductKind Kind { get; set; }

    /// <summary>In hundredths of a percent; null: none.</summary>
    public int? TaxRate { get; set; }

    public string? Barcode { get; set; }

    public Guid? CategoryId { get; set; }

    public CategoryRow? Category { get; set; }

    public string Color { get; set; } = Limits.DefaultColor;

    public string Icon { get; set; } = ProductIcons.Default;

    public Guid? ImageId { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// One state of name, price, kind and tax rate of a product, kept for good: a sale names the one it was sold with. It belongs to the list and stays when its product is
/// deleted: a till that had no network then still brings sales of it.
/// </summary>
public sealed class VersionRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    /// <summary>The product it is a state of; there may be no such product any more.</summary>
    public Guid ProductId { get; set; }

    public string Name { get; set; } = string.Empty;

    public long PriceCents { get; set; }

    public ProductKind Kind { get; set; }

    public int? TaxRate { get; set; }
}

/// <summary>A picture of a product: what it is; its bytes are a file of the same name (<see cref="Services.PictureStore"/>). A new picture is a new row.</summary>
public sealed class PictureRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }
}

/// <summary>A shift of one person at one list. A person has at most one open shift per list (a partial unique index).</summary>
public sealed class ShiftRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public long SellerId { get; set; }

    public Person? Seller { get; set; }

    public string? Name { get; set; }

    public long OpeningCents { get; set; }

    public DateTime OpenedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public long? CountedCents { get; set; }

    public long Revision { get; set; }
}

/// <summary>A sale or a cancellation: written once, never changed, deleted only with its list. A sale has at most one cancellation (a unique index).</summary>
public sealed class SaleRow : Audited
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public ListRow? List { get; set; }

    public Guid? ShiftId { get; set; }

    public ShiftRow? Shift { get; set; }

    public SaleKind Kind { get; set; }

    public Guid? OriginalId { get; set; }

    public SaleRow? Original { get; set; }

    public long SellerId { get; set; }

    public Person? Seller { get; set; }

    public string Device { get; set; } = string.Empty;

    public DateTime SoldAt { get; set; }

    public DateTime RecordedAt { get; set; }

    public long TotalCents { get; set; }

    public long? TenderedCents { get; set; }

    public long? ChangeCents { get; set; }

    /// <summary>What the security device said (<see cref="FiscalStamp"/> as JSON), for the receipt; the record for the tax office is <see cref="Fiscal.FiscalRow"/>.</summary>
    public string? Stamp { get; set; }

    public long Revision { get; set; }

    public List<SaleLineRow> Lines { get; set; } = [];
}

/// <summary>One line of a sale, with the name, price and tax rate it was sold with.</summary>
public sealed class SaleLineRow
{
    public long Id { get; set; }

    public Guid SaleId { get; set; }

    public SaleRow? Sale { get; set; }

    public int Position { get; set; }

    public Guid ProductId { get; set; }

    public Guid VersionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public ProductKind Kind { get; set; }

    public long PriceCents { get; set; }

    public int? TaxRate { get; set; }

    public int Quantity { get; set; }

    public long TotalCents { get; set; }
}

/// <summary>What a key of the old TapSale (SQLite, numbers) became.</summary>
public enum LegacyKind
{
    /// <summary><see cref="LegacyId.Old"/> = the id of the sale list.</summary>
    List = 1,

    /// <summary><see cref="LegacyId.Old"/> = the id of the product, <see cref="LegacyId.OldVersion"/> its version (1, 2, …): the new id is that of the version.</summary>
    Version = 2,
}

/// <summary>The keys of before the takeover of an old installation: a till that was offline over it still sends sales that name them.</summary>
public sealed class LegacyId
{
    public LegacyKind Kind { get; set; }

    public long Old { get; set; }

    public int OldVersion { get; set; }

    public Guid NewId { get; set; }
}
