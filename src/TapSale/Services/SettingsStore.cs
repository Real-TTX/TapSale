using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>The one row of the settings of the installation (Id 1): read it, and make it the first time (two requests at the same moment both end with the same row).</summary>
public static class SettingsStore
{
    public static async Task<SystemSetting> LoadAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (await db.SystemSettings.FirstOrDefaultAsync(x => x.Id == 1, ct) is { } there)
        {
            return there;
        }

        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public."SystemSetting" ("Id", "RegistrationOpen", "Look", "CreateDate", "UpdateDate") VALUES (1, FALSE, {AppearanceService.DefaultLook}, {now}, {now})
            ON CONFLICT ("Id") DO NOTHING
            """, ct);
        return await db.SystemSettings.FirstAsync(x => x.Id == 1, ct);
    }
}
