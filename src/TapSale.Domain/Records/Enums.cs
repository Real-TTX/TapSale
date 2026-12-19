using System.Text.Json.Serialization;

namespace TapSale.Domain.Records;

/// <summary>What a product does to the amount of a sale.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductKind>))]
public enum ProductKind
{
    /// <summary>Something sold.</summary>
    [JsonStringEnumMemberName("product")] Product = 0,

    /// <summary>A deposit the customer pays (a cup).</summary>
    [JsonStringEnumMemberName("depositCharge")] DepositCharge = 1,

    /// <summary>A deposit the customer gets back: its price counts against the sale.</summary>
    [JsonStringEnumMemberName("depositReturn")] DepositReturn = 2,
}

/// <summary>A sale, or the opposite sale that cancels one.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SaleKind>))]
public enum SaleKind
{
    [JsonStringEnumMemberName("sale")] Sale = 0,
    [JsonStringEnumMemberName("cancellation")] Cancellation = 1,
}

/// <summary>How the till shows the categories of a list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CategoryDisplayMode>))]
public enum CategoryDisplayMode
{
    /// <summary>Chips above the products that filter them.</summary>
    [JsonStringEnumMemberName("filter")] Filter = 0,

    /// <summary>Every category a section with its products.</summary>
    [JsonStringEnumMemberName("sections")] Sections = 1,

    /// <summary>First the categories, then the products of one.</summary>
    [JsonStringEnumMemberName("drilldown")] Drilldown = 2,
}

/// <summary>What a person may do with a list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ListRole>))]
public enum ListRole
{
    /// <summary>Sells, sees their own sales and shifts.</summary>
    [JsonStringEnumMemberName("seller")] Seller = 0,

    /// <summary>Changes products too, cancels, sees every sale.</summary>
    [JsonStringEnumMemberName("manager")] Manager = 1,

    /// <summary>The person the list belongs to: shares and deletes it too.</summary>
    [JsonStringEnumMemberName("owner")] Owner = 2,
}

/// <summary>Whose sales the feed of a list carries.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SaleScope>))]
public enum SaleScope
{
    /// <summary>The person's own.</summary>
    [JsonStringEnumMemberName("own")] Own = 0,

    /// <summary>Everybody's.</summary>
    [JsonStringEnumMemberName("all")] All = 1,
}

/// <summary>What became of one sale of a batch.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SaleState>))]
public enum SaleState
{
    [JsonStringEnumMemberName("accepted")] Accepted = 0,

    /// <summary>It was there already: the client may forget it as after <see cref="Accepted"/>.</summary>
    [JsonStringEnumMemberName("duplicate")] Duplicate = 1,

    /// <summary>The server cannot take it: the client keeps it and shows the message.</summary>
    [JsonStringEnumMemberName("refused")] Refused = 2,
}
