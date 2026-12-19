using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TapSale.Tests.Platform;

/// <summary>An app that is signed in as a person, as TapSale for Windows or iPhone calls the API (docs/APP-API.md).</summary>
public sealed class AppClient(HttpClient http, long personId, string name)
{
    public const string Base = "/api/apps/v1/";

    public HttpClient Http { get; } = http;

    public long PersonId { get; } = personId;

    public string Id => PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Name { get; } = name;

    public string Email => Name.ToLowerInvariant() + "@example.com";

    public Task<HttpResponseMessage> GetAsync(string path) => Http.GetAsync(Base + path);

    public Task<HttpResponseMessage> PutAsync<T>(string path, T body) => Http.PutAsync(Base + path, JsonContent.Create(body, options: RecordFormat.Options));

    public Task<HttpResponseMessage> PostAsync<T>(string path, T body) => Http.PostAsync(Base + path, JsonContent.Create(body, options: RecordFormat.Options));

    public Task<HttpResponseMessage> PutBytesAsync(string path, byte[] bytes) => Http.PutAsync(Base + path, new ByteArrayContent(bytes));

    public Task<HttpResponseMessage> DeleteAsync(string path) => Http.DeleteAsync(Base + path);

    public async Task<T> ReadAsync<T>(string path) => await (await GetAsync(path)).AsAsync<T>();

    // ---- the usual ways ------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>A new list with a cola (2.50) and a deposit returned (2.00).</summary>
    public async Task<SaleList> ListAsync(string title = "Summer fair")
    {
        var id = Guid.NewGuid();
        await (await PutAsync($"lists/{id}", new ListInput { Name = title })).AsAsync<SaleList>(HttpStatusCode.Created);
        await ProductAsync(id, "Cola", 250);
        await ProductAsync(id, "Cup back", 200, ProductKind.DepositReturn);
        return (await ReadAsync<ListsAnswer>("lists")).Lists.Single(l => l.Id == id);
    }

    public async Task<Product> ProductAsync(Guid list, string title, long cents, ProductKind kind = ProductKind.Product, Guid? category = null)
    {
        var product = new Product { Id = Guid.NewGuid(), VersionId = Guid.NewGuid(), Name = title, PriceCents = cents, Kind = kind, CategoryId = category };
        return await (await PutAsync($"lists/{list}/products/{product.Id}", product)).AsAsync<Product>();
    }

    public static SaleInput Sale(SaleList list, int quantity = 1, Guid? shift = null, DateTimeOffset? at = null, string product = "Cola")
    {
        var p = list.Products.First(x => x.Name == product);
        var total = SaleRules.LineTotal(p.Kind, p.PriceCents, quantity);
        return new SaleInput
        {
            Id = Guid.NewGuid(), ListId = list.Id, ShiftId = shift, SoldAt = at ?? DateTimeOffset.UtcNow, TotalCents = total, TenderedCents = total > 0 ? total : null,
            Lines = [new SaleLineInput { ProductId = p.Id, VersionId = p.VersionId, Quantity = quantity }],
        };
    }

    public async Task<List<SaleResult>> SellAsync(params SaleInput[] sales) => (await (await PostAsync("sales", new SalesInput { Sales = [.. sales] })).AsAsync<SalesAnswer>()).Results;

    public Task<FeedAnswer> FeedAsync(Guid list, long after = 0, int limit = 500) => ReadAsync<FeedAnswer>($"lists/{list}/feed?after={after}&limit={limit}");

    public async Task<ListMember> ShareAsync(Guid list, AppClient with, ListRole role)
        => await (await PostAsync($"lists/{list}/members", new MemberInput { Person = with.Email, Role = role })).AsAsync<ListMember>(HttpStatusCode.Created);

    public async Task<Shift> OpenShiftAsync(Guid list, long opening = 10000, DateTimeOffset? at = null)
        => await (await PutAsync($"shifts/{Guid.NewGuid()}", new ShiftInput { ListId = list, OpeningCents = opening, OpenedAt = at })).AsAsync<Shift>(HttpStatusCode.Created);
}

public static class Answers
{
    /// <summary>The record of an answer; the status has to be the expected one.</summary>
    public static async Task<T> AsAsync<T>(this HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} instead of {(int)status}: {text[..Math.Min(text.Length, 600)]}");
        return typeof(T) == typeof(JsonElement) ? JsonSerializer.Deserialize<T>(text)! : JsonSerializer.Deserialize<T>(text, RecordFormat.Options)!;
    }

    /// <summary>The answer is this error of the API, with a message.</summary>
    public static async Task IsAsync(this HttpResponseMessage response, int status, string error, string? field = null)
    {
        var answer = await response.AsAsync<ApiError>((HttpStatusCode)status);
        Assert.Equal(error, answer.Error);
        Assert.NotEmpty(answer.Message);
        Assert.Equal(field, answer.Field);
    }
}
