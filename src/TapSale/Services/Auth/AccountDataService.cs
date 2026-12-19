using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services.Auth;

/// <summary>
/// The data of a person under the GDPR: the export of everything that is about them (Art. 15 and 20, a JSON file), and the erasure of the account (Art. 17). The account
/// (settings, apps, sessions) is the shell's; lists, sales and shifts come from the product (<see cref="PeopleService"/>). No secret: no password hash, no token.
/// </summary>
public sealed class AccountDataService(AppDbContext db, PeopleService people)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The export as JSON (UTF-8).</summary>
    public async Task<byte[]> ExportAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            Format = "TapSale export 1",
            ExportedAt = DateTime.UtcNow,
            Account = new
            {
                user.Email, user.UserName, user.DisplayName, user.Role, user.TimeZone, user.Language, user.Theme, user.Scheme, user.CreateDate, user.LastLoginDate,
                LinkedWithMatIdentity = user.ExternalSubject != null,
            },
            TapSale = await people.ExportAsync(userId, ct),
            Apps = await db.AppDevices.AsNoTracking().Where(d => d.UserId == userId).Select(d => new { d.Client, d.DeviceName, d.CreateDate, d.LastUsedDate, d.LastIpAddress }).ToListAsync(ct),
            Sessions = await db.Sessions.AsNoTracking().Where(s => s.UserId == userId)
                .Select(s => new { s.CreateDate, s.LastSeenDate, s.ExpiresDate, s.IsRevoked, s.UserAgent, s.IpAddress }).ToListAsync(ct),
        }, Json);
    }

    /// <summary>
    /// Erases the account for good, unless it is the last active administrator (false): first the person's data in TapSale (<see cref="PeopleService.EraseAsync"/>),
    /// then the account with its sessions and apps.
    /// </summary>
    public async Task<bool> EraseAsync(long userId, CancellationToken ct = default)
    {
        var gone = await AccountLock.RunAsync(db, async () =>
        {
            if (await AccountLock.IsLastAdminAsync(db, userId, ct))
            {
                return false;
            }

            // the data first: should it fail, the account is still there to try again with
            await people.EraseAsync(userId, ct);
            await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
            return true;
        }, ct);
        SessionService.Invalidate();
        Apps.AppDeviceService.Invalidate();

        return gone;
    }
}
