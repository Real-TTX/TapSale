using System.Reflection;
using MatCloud.Modules;
using TapSale.Hosting;

namespace TapSale.CloudModule;

/// <summary>
/// MatCloud as TapSale's host (<see cref="ISaleHost"/>): the translation at the edge (MatDesign docs/PRODUCT-MODULES.md section 1a). MatCloud's <see cref="Actor"/> becomes
/// TapSale's <see cref="SaleActor"/> (the account id is the person id, a device keeps its name), its accounts answer who a list is shared with, its layout draws the pages
/// under <c>/TapSale</c>, its database carries the schema <c>tapsale</c>, its data volume the pictures, and its plans say how much room there is for them.
/// </summary>
public sealed class CloudSaleHost(ICloudAccounts accounts, IModuleShell shell, IModuleDatabase database, IModuleFiles files, ICloudStorage storage) : ISaleHost
{
    private static readonly string ModuleVersion = typeof(CloudSaleHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private CloudAccount? _account;

    public SaleActor? Actor => accounts.Current is { } actor
        ? new SaleActor(
            actor.UserId,
            _account?.DisplayName ?? string.Empty,
            _account?.SignInName ?? string.Empty,
            actor.IsAdmin,
            actor.DeviceId is null ? SaleChannel.Browser : SaleChannel.Device,
            actor.DeviceId is null ? SaleActor.Web : actor.DeviceName ?? string.Empty,
            shell.Language,
            shell.TimeZone.Id)
        : null;

    public async Task<SaleActor?> ActorAsync(CancellationToken ct = default)
    {
        if (accounts.Current is { } actor && _account?.Id != actor.UserId)
        {
            _account = await accounts.FindAsync(actor.UserId, ct);
        }

        return Actor;
    }

    public string ServerKind => "matcloud";

    /// <summary>The module's version: MatCloud's own is not the app's matter.</summary>
    public string Version => ModuleVersion;

    public string Layout => shell.Layout;

    public string ConnectionString => database.ConnectionString;

    public string FilesDirectory => files.DirectoryOf(SaleModule.Id);

    public async Task<SalePerson?> FindPersonAsync(string text, CancellationToken ct = default)
        => await accounts.FindToShareWithAsync(text ?? string.Empty, ct) is { } account ? new SalePerson(account.Id, account.DisplayName, account.SignInName, account.IsActive) : null;

    public Task<string?> StorageProblemAsync(long personId, long bytes, CancellationToken ct = default) => storage.ProblemAsync(personId, bytes, ct);
}
