using TapSale.Data;

namespace TapSale.Hosting;

/// <summary>How a person reaches TapSale in a request: a page of a browser, or a device through the API for apps.</summary>
public enum SaleChannel
{
    Browser = 0,
    Device = 1,
}

/// <summary>
/// Who acts: TapSale's own picture of the person of a request, made by the host at its edge (the standalone TapSale from its cookie or the token of a device, MatCloud's
/// adapter from MatCloud's actor). The business layer only ever sees this, never the host's user, actor or <c>HttpContext</c> (MatDesign docs/PRODUCT-MODULES.md section 1a).
/// </summary>
/// <param name="PersonId">The host's account id = the id of the <see cref="Person"/>.</param>
/// <param name="DisplayName">The name of the person.</param>
/// <param name="Email">The sign-in name or address, lower case.</param>
/// <param name="IsAdmin">An administrator of the host: manages accounts, and sees no list of others.</param>
/// <param name="Channel">A browser or a device.</param>
/// <param name="Device">What a sale names as its till: the name of the device, "Web" in a browser.</param>
/// <param name="Language">de or en; empty = the language of the request.</param>
/// <param name="TimeZone">The IANA zone a day is counted in.</param>
public sealed record SaleActor(
    long PersonId,
    string DisplayName,
    string Email,
    bool IsAdmin = false,
    SaleChannel Channel = SaleChannel.Browser,
    string Device = SaleActor.Web,
    string Language = "",
    string TimeZone = "Europe/Berlin")
{
    public const string Web = "Web";
}

/// <summary>A person as the host knows them: the one a list is shared with.</summary>
public sealed record SalePerson(long Id, string DisplayName, string Email, bool IsActive = true);

/// <summary>
/// The seam between TapSale and the one who hosts it: the standalone TapSale (<c>src/TapSale</c>) and MatCloud (through <c>TapSale.CloudModule</c>) implement it once, as a
/// scoped service. TapSale.Web knows nothing of its host beyond these answers and <see cref="SaleOptions"/> (MatDesign docs/PRODUCT-MODULES.md sections 1 and 1a).
/// </summary>
public interface ISaleHost
{
    /// <summary>Who acts in this request; null outside a request and without a sign-in. The name and address may be missing (<see cref="ActorAsync"/>).</summary>
    SaleActor? Actor { get; }

    /// <summary>Who acts, with the name and address of the person (a host that has to look them up answers them here).</summary>
    Task<SaleActor?> ActorAsync(CancellationToken ct = default) => Task.FromResult(Actor);

    /// <summary>What <c>GET me</c> calls the server: <c>tapsale</c> or <c>matcloud</c>.</summary>
    string ServerKind { get; }

    /// <summary>The version of the server for <c>GET me</c>.</summary>
    string Version { get; }

    /// <summary>The layout of the host that TapSale's pages are drawn in (its menu, its bar, its brand).</summary>
    string Layout { get; }

    /// <summary>The connection to the host's PostgreSQL: TapSale's tables are there in the schema <c>tapsale</c>.</summary>
    string ConnectionString { get; }

    /// <summary>The folder of TapSale's files (the pictures of the products) in the host's data volume.</summary>
    string FilesDirectory { get; }

    /// <summary>
    /// The one person a list is shared with, by exactly what was typed (never a list of all accounts): the standalone TapSale by the address, MatCloud by its own rule.
    /// Null when there is no such active account.
    /// </summary>
    Task<SalePerson?> FindPersonAsync(string text, CancellationToken ct = default);

    /// <summary>Why <paramref name="bytes"/> more do not fit into the space of a person, in their language; null when they do (a host without plans: always).</summary>
    Task<string?> StorageProblemAsync(long personId, long bytes, CancellationToken ct = default) => Task.FromResult<string?>(null);
}

/// <summary>
/// Where TapSale lives in its host (a singleton the host fills in <see cref="TapSaleWeb.AddTapSaleWeb"/>; the defaults are the standalone TapSale's). Pages link through
/// <c>asp-page</c> and <c>Url.Page</c>; scripts read the base path and the address of the browser API from the shell (<c>#ts-shell</c>).
/// </summary>
public sealed class SaleOptions
{
    private string _base = string.Empty;

    /// <summary>The path the pages live under, without a slash at the end: empty in the standalone TapSale, <c>/TapSale</c> in MatCloud.</summary>
    public string BasePath
    {
        get => _base;
        set => _base = string.IsNullOrWhiteSpace(value) || value == "/" ? string.Empty : "/" + value.Trim().Trim('/');
    }

    /// <summary>The API of TapSale's own pages (the cookie of the host, anti-forgery): <c>/api/app</c>; MatCloud: <c>/live/tapsale</c>.</summary>
    public string BrowserApi { get; set; } = "/api/app";

    /// <summary>The API for apps (docs/APP-API.md): <c>/api/apps/v1</c>; MatCloud: <c>/api/v1/tapsale</c>.</summary>
    public string AppApi { get; set; } = "/api/apps/v1";
}

/// <summary>The person of the request for TapSale's pages and endpoints, made from the host's <see cref="ISaleHost.Actor"/>.</summary>
public sealed class CurrentPerson(ISaleHost host) : ICurrentActor
{
    private SaleActor? _actor;

    /// <summary>The actor with name and address, once the edge asked the host for them (<see cref="ResolveAsync"/>).</summary>
    public SaleActor? Actor => _actor ?? host.Actor;

    public long? PersonId => Actor?.PersonId;

    /// <summary>The actor; throws when there is none (only call it behind the host's sign-in).</summary>
    public SaleActor Required => Actor ?? throw new InvalidOperationException("No signed-in person.");

    public TimeZoneInfo Zone => Domain.Reports.Days.Zone(Actor?.TimeZone);

    public async Task<SaleActor?> ResolveAsync(CancellationToken ct) => _actor = await host.ActorAsync(ct);
}
