using MatPlatform;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Domain.Records;
using TapSale.Localization;

namespace TapSale.Services;

/// <summary>The numbers of the installation (the platform tiles, the page System): how many, never what or how much money.</summary>
public sealed record InstanceSnapshot(int Users, int Admins, int Lists, int Products, int SalesLast7Days, int OpenShifts, int Apps, DateTime? LastSaleUtc);

/// <summary>What the housekeeping removed.</summary>
public sealed record CleanUpResult(int Sessions, int Codes, int Files);

/// <summary>
/// The installation as a whole: its numbers, its settings (registration, public address), the state of the database and the housekeeping. The page System, the platform
/// contract (<c>Platform/TapSalePlatform</c>) and the background housekeeping go through it. A broker such as Mattiverse may set the public address
/// (<c>MAT_PUBLIC_URL</c>): then that wins, and the stored value stays as it is.
/// </summary>
public sealed class InstanceService(AppDbContext db, TapSaleDb sales, AccountService accounts, PeopleService people, PictureStore pictures, MatPlatformSettings platform)
{
    /// <summary>The public address in force: <c>MAT_PUBLIC_URL</c>, else the stored one; null = the address of the request.</summary>
    public static string? PublicUrlOf(SystemSetting s, MatPlatformSettings platform) => platform.AppPublicUrl ?? NormalizePublicUrl(s.PublicUrl);

    public bool PublicUrlFixed => platform.AppPublicUrl is not null;

    public async Task<bool> CanConnectAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    public bool CanWriteFiles() => pictures.CanWrite();

    public async Task<InstanceSnapshot> SnapshotAsync(CancellationToken ct = default)
    {
        var week = DateTime.UtcNow.AddDays(-7);
        return new InstanceSnapshot(
            Users: await db.Users.CountAsync(u => u.IsActive, ct),
            Admins: await db.Users.CountAsync(u => u.IsActive && u.Role == UserRole.Admin, ct),
            Lists: await sales.Lists.CountAsync(l => l.IsActive, ct),
            Products: await sales.Products.CountAsync(p => p.IsActive, ct),
            SalesLast7Days: await sales.Sales.CountAsync(s => s.Kind == SaleKind.Sale && s.SoldAt >= week, ct),
            OpenShifts: await sales.Shifts.CountAsync(s => s.ClosedAt == null, ct),
            Apps: await db.AppDevices.CountAsync(ct),
            LastSaleUtc: await sales.Sales.MaxAsync(s => (DateTime?)s.SoldAt, ct));
    }

    public Task<bool> AnyUserAsync() => accounts.AnyUserAsync();

    /// <summary>Where the data is: <c>PostgreSQL host:port/database</c> (for the page System; never in the platform API).</summary>
    public string DatabaseName()
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        return $"PostgreSQL {cs.Host}:{cs.Port}/{cs.Database}";
    }

    /// <summary>Whether sign-up is open and the public address in force (null = the address of the request).</summary>
    public async Task<(bool RegistrationOpen, string? PublicUrl)> SettingsAsync()
    {
        var s = await accounts.SettingsAsync();
        return (s.RegistrationOpen, PublicUrlOf(s, platform));
    }

    /// <summary>Saves the settings; a <c>null</c> leaves a value as it is, an empty address clears it. An address a variable sets stays. Null = done, else the wrong field.</summary>
    public async Task<FieldError?> SaveSettingsAsync(bool? registrationOpen, string? publicUrl)
    {
        publicUrl = PublicUrlFixed ? null : publicUrl;
        var url = NormalizePublicUrl(publicUrl);
        if (url is not null && !IsPublicUrl(url))
        {
            return new FieldError("PublicUrl", Text.T("System.PublicUrl.Invalid"));
        }

        var s = await accounts.SettingsAsync();
        s.RegistrationOpen = registrationOpen ?? s.RegistrationOpen;
        s.PublicUrl = publicUrl is null ? s.PublicUrl : url;
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>The address without spaces and the last slash; <c>null</c> when empty.</summary>
    public static string? NormalizePublicUrl(string? url)
    {
        var trimmed = (url ?? string.Empty).Trim().TrimEnd('/');
        return trimmed.Length == 0 ? null : trimmed;
    }

    public static bool IsPublicUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>The housekeeping: ended sessions and expired sign-ins of devices go, and files of pictures nobody names.</summary>
    public async Task<CleanUpResult> CleanUpAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var sessions = await db.Sessions.Where(x => x.IsRevoked || x.ExpiresDate < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        var codes = await Apps.AppDeviceService.CleanUpAsync(db, now, ct);
        return new CleanUpResult(sessions, codes, await people.CleanUpAsync(ct));
    }
}
