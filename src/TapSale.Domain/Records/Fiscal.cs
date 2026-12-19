namespace TapSale.Domain.Records;

/// <summary>
/// Who sells at a list that is protected by a certified security device (TSE, § 146a AO): what has to stand at the top of every receipt. A list without one has none of it.
/// </summary>
public sealed record FiscalSeller
{
    public string Name { get; set; } = string.Empty;

    public string Street { get; set; } = string.Empty;

    public string PostalCode { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;

    public string? TaxNumber { get; set; }

    public string? VatId { get; set; }

    /// <summary>Why a product without a tax rate carries none ("Steuerfrei nach § 19 UStG"): it stands on every receipt with one.</summary>
    public string? ExemptNote { get; set; }

    /// <summary>The device is one for tests: every receipt says that it is none.</summary>
    public bool IsTest { get; set; }
}

/// <summary>What the security device said to a sale, or why it said nothing. A sale that was sold without one has no stamp.</summary>
public sealed record FiscalStamp
{
    /// <summary>The serial number of the till (the electronic recording system) the sale was made at.</summary>
    public string Till { get; set; } = string.Empty;

    /// <summary>The number of the receipt at this till, counted without a gap; missing when the server was not reached.</summary>
    public long? Number { get; set; }

    /// <summary>The serial number of the security device.</summary>
    public string? Device { get; set; }

    public long? Transaction { get; set; }

    /// <summary>The signature counter at the end of the transaction.</summary>
    public long? Counter { get; set; }

    /// <summary>The beginning of the transaction by the clock of the device.</summary>
    public DateTimeOffset? Start { get; set; }

    public DateTimeOffset? End { get; set; }

    /// <summary>The signature (base64), as the device gave it.</summary>
    public string? Signature { get; set; }

    /// <summary>The text of the QR code (DSFinV-K, annex I no. 2).</summary>
    public string? Code { get; set; }

    /// <summary>Why there is no signature: the device was not reached. A sale is never signed afterwards.</summary>
    public string? Error { get; set; }

    public bool IsTest { get; set; }

    /// <summary>Signed, so that a receipt may name the transaction.</summary>
    public bool IsSigned() => Error is null && Signature is { Length: > 0 };
}

/// <summary>The body of <c>POST tse/{id}/start</c>: an order is begun. The id is the one its sale will have.</summary>
public sealed record FiscalStartInput
{
    public Guid ListId { get; set; }

    /// <summary>The till: an id the app made when it was installed (the browser: once).</summary>
    public Guid TillId { get; set; }

    public DateTimeOffset StartedAt { get; set; }
}

/// <summary>The body of <c>POST tse/{id}/abort</c>: an order was begun and nothing was sold.</summary>
public sealed record FiscalAbortInput
{
    public Guid ListId { get; set; }

    public Guid TillId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset EndedAt { get; set; }

    /// <summary>The clock of the till when it sends this: an order given up long ago and never begun at the device is not signed any more.</summary>
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>What stood in the order when it was emptied.</summary>
    public List<SaleLineInput> Lines { get; set; } = [];
}

/// <summary>The answer to both: the stamp so far.</summary>
public sealed record FiscalAnswer
{
    public Guid Id { get; set; }

    public FiscalStamp? Fiscal { get; set; }
}
