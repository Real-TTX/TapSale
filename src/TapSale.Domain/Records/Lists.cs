namespace TapSale.Domain.Records;

/// <summary>A person as a record names them; the id is the host's (a string).</summary>
public sealed record PersonName
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}

/// <summary>A sale list as a person sees it: what is sold at one event or counter (docs/APP-API.md "List").</summary>
public sealed record SaleList
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>ISO 4217 (<see cref="Selling.Currencies"/>): the one currency of every amount of the list. It does not change any more once something was sold.</summary>
    public string Currency { get; set; } = Selling.Currencies.Default;

    public CategoryDisplayMode CategoryDisplayMode { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>What the person may do with it.</summary>
    public ListRole Role { get; set; } = ListRole.Owner;

    public PersonName Owner { get; set; } = new();

    /// <summary>The people it is shared with (the owner is not counted).</summary>
    public int MemberCount { get; set; }

    /// <summary>Whose sales the feed carries.</summary>
    public SaleScope Scope { get; set; } = SaleScope.All;

    public List<Category> Categories { get; set; } = [];

    public List<Product> Products { get; set; } = [];

    /// <summary>Counts every change of the list, its sales and its shifts.</summary>
    public long Revision { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A category of a list.</summary>
public sealed record Category
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Color { get; set; } = Selling.Limits.DefaultColor;

    public string Icon { get; set; } = Selling.ProductIcons.Default;

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>A product of a list, in its present version.</summary>
public sealed record Product
{
    public Guid Id { get; set; }

    /// <summary>The state of name, price and kind (<see cref="ProductVersion"/>): a new one whenever one of them changes.</summary>
    public Guid VersionId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The end price in the smallest unit of the list's currency, never negative (<see cref="ProductKind.DepositReturn"/> counts it against the sale).</summary>
    public long PriceCents { get; set; }

    public ProductKind Kind { get; set; }

    public Guid? CategoryId { get; set; }

    public string Color { get; set; } = Selling.Limits.DefaultColor;

    public string Icon { get; set; } = Selling.ProductIcons.Default;

    /// <summary>The picture (<c>GET images/{imageId}</c>); a new picture has a new id. The server's: a PUT of the product does not change it.</summary>
    public Guid? ImageId { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The version a sale of this product names now.</summary>
    public ProductVersion Version() => new() { Id = VersionId, ProductId = Id, Name = Name, PriceCents = PriceCents, Kind = Kind };
}

/// <summary>One state of name, price and kind of a product, kept for good: a sale names the one it was sold with.</summary>
public sealed record ProductVersion
{
    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public string Name { get; set; } = string.Empty;

    public long PriceCents { get; set; }

    public ProductKind Kind { get; set; }

    /// <summary>Whether another state of the product is the same version: name, price and kind are alike. Everything else keeps the version.</summary>
    public bool IsSameAs(string name, long priceCents, ProductKind kind) => Name == name && PriceCents == priceCents && Kind == kind;
}

/// <summary>Somebody a list is shared with, or its owner.</summary>
public sealed record ListMember
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public ListRole Role { get; set; }

    public bool IsYou { get; set; }
}
