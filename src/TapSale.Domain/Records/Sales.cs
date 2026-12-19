namespace TapSale.Domain.Records;

/// <summary>A shift of one person at one list: the cash at its start, its sales, the cash counted at its end.</summary>
public sealed record Shift
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public PersonName Seller { get; set; } = new();

    public string? Name { get; set; }

    public long OpeningCents { get; set; }

    public DateTimeOffset OpenedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public long? CountedCents { get; set; }

    public long Revision { get; set; }
}

/// <summary>A sale, or the cancellation of one. Never changed, never deleted; it keeps the names and prices it was sold with.</summary>
public sealed record Sale
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public Guid? ShiftId { get; set; }

    public SaleKind Kind { get; set; }

    /// <summary>The sale a cancellation cancels.</summary>
    public Guid? OriginalId { get; set; }

    public PersonName Seller { get; set; } = new();

    /// <summary>The till it was sold at.</summary>
    public string Device { get; set; } = string.Empty;

    public DateTimeOffset SoldAt { get; set; }

    /// <summary>When the server took it.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    public long TotalCents { get; set; }

    public long? TenderedCents { get; set; }

    public long? ChangeCents { get; set; }

    public List<SaleLine> Lines { get; set; } = [];

    /// <summary>What the security device (TSE) of the list said; null: the list had none.</summary>
    public FiscalStamp? Fiscal { get; set; }

    public long Revision { get; set; }
}

/// <summary>One line of a sale.</summary>
public sealed record SaleLine
{
    public Guid ProductId { get; set; }

    public Guid VersionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public ProductKind Kind { get; set; }

    /// <summary>The price of one, never negative.</summary>
    public long PriceCents { get; set; }

    /// <summary>The rate it was sold with, in hundredths of a percent; null: none was given.</summary>
    public int? TaxRate { get; set; }

    public int Quantity { get; set; }

    /// <summary>Negative for a deposit returned and in a cancellation.</summary>
    public long TotalCents { get; set; }
}

/// <summary>What a till sends for one sale: which versions of which products, how many, and what it took. The server computes the rest.</summary>
public sealed record SaleInput
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public Guid? ShiftId { get; set; }

    public DateTimeOffset SoldAt { get; set; }

    /// <summary>The total the till showed: a sale that comes to another one is refused.</summary>
    public long TotalCents { get; set; }

    public long? TenderedCents { get; set; }

    /// <summary>The till (<see cref="FiscalStartInput.TillId"/>), at a list with a security device.</summary>
    public Guid? TillId { get; set; }

    /// <summary>When the order was begun.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>The till waited for the signature and went on without: the customer has a receipt that says so, and the sale is not signed any more.</summary>
    public string? TseError { get; set; }

    public List<SaleLineInput> Lines { get; set; } = [];
}

/// <summary>One line of a <see cref="SaleInput"/>.</summary>
public sealed record SaleLineInput
{
    public Guid ProductId { get; set; }

    public Guid VersionId { get; set; }

    public int Quantity { get; set; }
}
