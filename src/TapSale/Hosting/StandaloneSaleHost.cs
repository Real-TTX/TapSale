using MatPlatform;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Services;

namespace TapSale.Shell;

/// <summary>
/// The standalone TapSale as the host of the product (<see cref="ISaleHost"/>, MatDesign docs/PRODUCT-MODULES.md section 1): the person of the cookie or of the token of a
/// device, its layout, its PostgreSQL, its data folder, and its accounts, found by the exact address.
/// </summary>
public sealed class StandaloneSaleHost(CurrentUser me, AppDbContext db, IConfiguration configuration) : ISaleHost
{
    public SaleActor? Actor => me.Snapshot is { } u
        ? new SaleActor(u.Id, u.DisplayName, u.Email, u.Role == UserRole.Admin, me.DeviceName is null ? SaleChannel.Browser : SaleChannel.Device, me.DeviceName ?? SaleActor.Web, u.Language, u.TimeZone)
        : null;

    public string ServerKind => "tapsale";

    public string Version => AppInfo.Version;

    public string Layout => "_Layout";

    public string ConnectionString => ConnectionOf(configuration);

    public string FilesDirectory => DataDirectoryOf(configuration);

    /// <summary>The connection string of the installation: appsettings.json fits the compose files, no variable is needed.</summary>
    public static string ConnectionOf(IConfiguration configuration)
        => configuration.GetConnectionString("Default") ?? "Host=db;Port=5432;Database=tapsale;Username=tapsale;Password=tapsale";

    /// <summary>The volume: the keys of the cookies, the pictures, the connections of MatPlatform.</summary>
    public static string DataDirectoryOf(IConfiguration configuration) => configuration["DataDirectory"] is { Length: > 0 } folder ? folder : "/data";

    public async Task<SalePerson?> FindPersonAsync(string text, CancellationToken ct = default)
    {
        var name = AccountService.Normalize(text);
        return name.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => (u.Email == name || u.UserName == name) && u.IsActive)
            .Select(u => new SalePerson(u.Id, u.DisplayName, u.Email != "" ? u.Email : u.UserName!, true)).FirstOrDefaultAsync(ct);
    }
}
