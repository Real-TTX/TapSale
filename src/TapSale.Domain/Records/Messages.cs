namespace TapSale.Domain.Records;

/// <summary>The bodies and answers of the app API (docs/APP-API.md "Calls") besides the records themselves.</summary>
public sealed record MeAnswer
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    /// <summary><c>de</c> or <c>en</c>.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>The IANA time zone of the person: a day of a report is a day there.</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary><c>tapsale</c> or <c>matcloud</c>.</summary>
    public string Server { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public MeLimits Limits { get; set; } = new();

    /// <summary><c>share</c>, <c>images</c>, <c>wait</c>, <c>currency</c> (a list may have another one than the euro), <c>tax</c>, <c>barcode</c> (of a product), <c>receipt</c> (the head and foot of the receipts of a list).</summary>
    public List<string> Features { get; set; } = [];
}

public sealed record MeLimits
{
    public int SalesPerBatch { get; set; } = Selling.Limits.SalesPerBatch;

    public long ImageBytes { get; set; } = Selling.Limits.ImageBytes;
}

/// <summary><c>GET lists</c>.</summary>
public sealed record ListsAnswer
{
    /// <summary>Another one as soon as a list, a sale, a shift or a share of the person changed; also the ETag.</summary>
    public string State { get; set; } = string.Empty;

    public List<SaleList> Lists { get; set; } = [];
}

/// <summary><c>GET wait</c>.</summary>
public sealed record WaitAnswer
{
    public string State { get; set; } = string.Empty;
}

/// <summary>The body of <c>PUT lists/{id}</c>; what is left out stays as it is.</summary>
public sealed record ListInput
{
    public string? Name { get; set; }

    /// <summary>ISO 4217; a new list that names none is in euros.</summary>
    public string? Currency { get; set; }

    public CategoryDisplayMode? CategoryDisplayMode { get; set; }

    public bool? IsActive { get; set; }

    /// <summary>An empty text takes it away.</summary>
    public string? ReceiptHeader { get; set; }

    /// <summary>An empty text takes it away.</summary>
    public string? ReceiptFooter { get; set; }
}

/// <summary>The body of <c>PUT lists/{id}/order</c>: the ids in their order; one that is left out stays behind them.</summary>
public sealed record OrderInput
{
    public List<Guid> Categories { get; set; } = [];

    public List<Guid> Products { get; set; } = [];
}

/// <summary>The body of <c>POST sales</c>.</summary>
public sealed record SalesInput
{
    /// <summary>The clock of the till when it sent them: how long ago a sale was made shows also when that clock is wrong.</summary>
    public DateTimeOffset? SentAt { get; set; }

    public List<SaleInput> Sales { get; set; } = [];
}

/// <summary>The answer of <c>POST sales</c>: one result per sale, in the order sent.</summary>
public sealed record SalesAnswer
{
    public List<SaleResult> Results { get; set; } = [];
}

public sealed record SaleResult
{
    public Guid Id { get; set; }

    public SaleState State { get; set; }

    /// <summary>Why it was refused (<see cref="Selling.SaleErrors"/>).</summary>
    public string? Error { get; set; }

    /// <summary>The same in a sentence, in the language of the person.</summary>
    public string? Message { get; set; }

    /// <summary>What the security device said to the sale, at a list with one.</summary>
    public FiscalStamp? Fiscal { get; set; }
}

/// <summary>The body of <c>POST sales/{id}/cancel</c>: the id is that of the cancellation.</summary>
public sealed record CancelInput
{
    public Guid Id { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? TillId { get; set; }

    /// <summary>The clock of the till when it sends this (<see cref="SalesInput.SentAt"/>).</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>The body of <c>PUT shifts/{id}</c>.</summary>
public sealed record ShiftInput
{
    public Guid ListId { get; set; }

    public long OpeningCents { get; set; }

    public DateTimeOffset? OpenedAt { get; set; }

    public Guid? TillId { get; set; }

    /// <summary>The clock of the till when it sends this (<see cref="SalesInput.SentAt"/>).</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>The body of <c>POST shifts/{id}/close</c>.</summary>
public sealed record ShiftCloseInput
{
    public long CountedCents { get; set; }

    public string? Name { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public Guid? TillId { get; set; }

    /// <summary>The clock of the till when it sends this (<see cref="SalesInput.SentAt"/>).</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary><c>GET lists/{id}/feed</c>.</summary>
public sealed record FeedAnswer
{
    public List<Sale> Sales { get; set; } = [];

    public List<Shift> Shifts { get; set; } = [];

    /// <summary>What to ask after next.</summary>
    public long Next { get; set; }

    public bool HasMore { get; set; }
}

/// <summary>The body of <c>POST lists/{id}/members</c>.</summary>
public sealed record MemberInput
{
    /// <summary>The sign-in name or the e-mail, exact.</summary>
    public string? Person { get; set; }

    public ListRole? Role { get; set; }
}

/// <summary>An error of the API.</summary>
public sealed record ApiError
{
    public string Error { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? Field { get; set; }
}
