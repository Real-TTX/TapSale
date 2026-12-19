using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using TapSale.Api;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The till. Everything it does happens in the browser (js/till.js); the page brings the lists, the open shifts and the icons it starts with.</summary>
public sealed class SaleModel(ListService lists, SaleService sales, ISaleHost host) : SalePageModel
{
    /// <summary>The data as JSON for a script block: nothing in it can close the block (the default encoder writes <c>&lt;</c> as <c>\u003C</c>).</summary>
    private static readonly JsonSerializerOptions Json = new(RecordFormat.Options)
    {
        Encoder = JavaScriptEncoder.Default,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(RecordJsonContext.Default, new DefaultJsonTypeInfoResolver()),
    };

    public string Data { get; private set; } = "{}";

    public async Task OnGetAsync()
    {
        var answer = await lists.ListsAsync(Me.PersonId, Ct);
        Data = JsonSerializer.Serialize(new
        {
            at = DateTimeOffset.UtcNow,
            person = Mapping.IdOf(Me.PersonId),
            till = await TillApi.TillOfAsync(host, Me, Ct),
            state = answer.State,
            lists = answer.Lists.Where(l => l.IsActive),
            currencies = TillApi.CurrenciesOf(answer.Lists),
            shifts = await sales.OpenShiftsAsync(Me.PersonId, Ct),
            icons = ProductIcons.All.ToDictionary(i => i.Key, i => i.Symbol),
        }, Json);

        // the copy of the service worker is the only one that is kept
        Response.Headers.CacheControl = "no-store";
    }
}
