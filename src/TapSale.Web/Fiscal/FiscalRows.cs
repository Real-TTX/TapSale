using TapSale.Data;

namespace TapSale.Fiscal;

/// <summary>
/// Who sells, for the tax office: the business of the owner of sale lists (a club, a company), with the key to its security device (TSE). One per account; its lists say
/// whether they use it (<see cref="ListRow.IsFiscal"/>).
/// </summary>
public sealed class BusinessRow : Audited
{
    public long OwnerId { get; set; }

    public Person? Owner { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Street { get; set; } = string.Empty;

    public string PostalCode { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;

    public string? TaxNumber { get; set; }

    public string? VatId { get; set; }

    public string? ExemptNote { get; set; }

    /// <summary>The key of the provider, encrypted (<see cref="FiscalSecrets"/>).</summary>
    public string? ApiKey { get; set; }

    public string? ApiSecret { get; set; }

    /// <summary>The environment of the key: receipts of a test device say that they are none.</summary>
    public bool IsTest { get; set; } = true;

    /// <summary>The device in use.</summary>
    public Guid? DeviceId { get; set; }
}

public enum TseState
{
    /// <summary>Asked for; the next steps go on from where they stopped.</summary>
    Created = 0,
    Deployed = 1,
    PinSet = 2,
    Ready = 3,

    /// <summary>Another one took its place. What it signed stays, and can be exported.</summary>
    Retired = 4,
}

/// <summary>A security device (a "TSS" at fiskaly; the id is the one the provider knows).</summary>
public sealed class TseRow : Audited
{
    public Guid Id { get; set; }

    public long OwnerId { get; set; }

    public TseState State { get; set; }

    public bool IsTest { get; set; }

    public string Serial { get; set; } = string.Empty;

    public string PublicKey { get; set; } = string.Empty;

    public string Certificate { get; set; } = string.Empty;

    public string Algorithm { get; set; } = string.Empty;

    public string TimeFormat { get; set; } = string.Empty;

    public string Encoding { get; set; } = string.Empty;

    /// <summary>The number of its certificate at the BSI, which the tax office asks for.</summary>
    public string? CertificationId { get; set; }

    /// <summary>Encrypted.</summary>
    public string? AdminPuk { get; set; }

    /// <summary>Encrypted.</summary>
    public string? AdminPin { get; set; }

    public DateTime? ReadyAt { get; set; }

    public DateTime? RetiredAt { get; set; }
}

/// <summary>A till at a device: one app on one machine, or one browser. The tax office wants to hear of each (§ 146a (4) AO).</summary>
public sealed class TillRow : Audited
{
    /// <summary>The "client" at the provider.</summary>
    public Guid Id { get; set; }

    public Guid DeviceId { get; set; }

    public TseRow? Device { get; set; }

    /// <summary>What the app calls itself (<c>tillId</c>).</summary>
    public Guid AppId { get; set; }

    /// <summary>The serial number on the receipts: never used twice.</summary>
    public string Serial { get; set; } = string.Empty;

    /// <summary>The name of the machine, as it was called last.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The device knows it since.</summary>
    public DateTime? RegisteredAt { get; set; }

    /// <summary>The number of its last receipt; raised in the transaction that writes the receipt, so there is no gap.</summary>
    public long LastReceipt { get; set; }

    public int LastClosing { get; set; }
}

public enum FiscalKind
{
    Sale = 0,
    Cancellation = 1,

    /// <summary>An order that was begun and given up.</summary>
    Abort = 2,

    /// <summary>The change put into the drawer when a shift begins.</summary>
    CashIn = 3,

    /// <summary>What was counted and taken out when it ends.</summary>
    CashOut = 4,

    /// <summary>What was counted too much or is missing.</summary>
    Difference = 5,
}

public enum FiscalState
{
    /// <summary>Begun, or written down and about to be signed.</summary>
    Open = 0,
    Signed = 1,

    /// <summary>The device did not answer. It stays so: nothing is signed afterwards.</summary>
    Failed = 2,
}

/// <summary>
/// One record for the tax office: a sale, a cancellation, an order given up, cash put in or taken out – with all it says, so that it stays when its list is deleted (it has to
/// be kept for years). Written once; only the answer of the device and the closing are added.
/// </summary>
public sealed class FiscalRow : Audited
{
    public Guid Id { get; set; }

    public Guid TillId { get; set; }

    public TillRow? Till { get; set; }

    /// <summary>The order or sale the tills know it by; null for cash.</summary>
    public Guid? SaleId { get; set; }

    public Guid? ListId { get; set; }

    public string ListName { get; set; } = string.Empty;

    public FiscalKind Kind { get; set; }

    public FiscalState State { get; set; }

    /// <summary>The number of the receipt at its till; null while an order is open.</summary>
    public long? Number { get; set; }

    /// <summary>By the clock of the till.</summary>
    public DateTime StartedAt { get; set; }

    public DateTime? EndedAt { get; set; }

    public string SellerId { get; set; } = string.Empty;

    public string SellerName { get; set; } = string.Empty;

    public long TotalCents { get; set; }

    /// <summary>The lines (<see cref="SaleLine"/>) as JSON.</summary>
    public string Lines { get; set; } = "[]";

    /// <summary>The sale a cancellation takes back.</summary>
    public Guid? OriginalSaleId { get; set; }

    // ---- what the device said ----

    /// <summary>A transaction of this record is open at the device: it has to be ended there, also when nothing came of it here.</summary>
    public bool IsPending { get; set; }

    public string? ProcessData { get; set; }

    public long? Transaction { get; set; }

    public long? Counter { get; set; }

    public DateTime? Start { get; set; }

    public DateTime? End { get; set; }

    public string? Signature { get; set; }

    public string? Code { get; set; }

    public string? Error { get; set; }

    public Guid? ClosingId { get; set; }

    public ClosingRow? Closing { get; set; }
}

/// <summary>A closing of a till (the Z of a cash register): everything since the one before, with who the business, the till and the device were then.</summary>
public sealed class ClosingRow : Audited
{
    public Guid Id { get; set; }

    public Guid TillId { get; set; }

    public TillRow? Till { get; set; }

    public int Number { get; set; }

    public DateTime ClosedAt { get; set; }

    /// <summary><see cref="ClosingMaster"/> as JSON.</summary>
    public string Master { get; set; } = "{}";
}

/// <summary>A time the device was not reached (AEAO on § 146a no. 1.14.1 wants it written down).</summary>
public sealed class OutageRow
{
    public long Id { get; set; }

    public Guid DeviceId { get; set; }

    public DateTime From { get; set; }

    public DateTime? To { get; set; }

    public string Reason { get; set; } = string.Empty;
}

/// <summary>The master data of a closing: a change of them makes a new closing first (DSFinV-K 3.2).</summary>
public sealed record ClosingMaster(
    string Name, string Street, string PostalCode, string City, string? TaxNumber, string? VatId, string TillSerial, string TillName, string Version,
    string DeviceSerial, string Algorithm, string TimeFormat, string Encoding, string PublicKey, string Certificate, bool IsTest, string TimeZone);
