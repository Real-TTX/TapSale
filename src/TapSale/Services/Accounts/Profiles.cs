using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services.Apps;

namespace TapSale.Services.Accounts;

/// <summary>What a person can change about themselves.</summary>
public sealed record Profile(string Email, string? UserName, string DisplayName, string Language, string TimeZone, string Scheme, bool HasPassword = true)
{
    public string SignInName => Email.Length > 0 ? Email : UserName ?? string.Empty;
}

/// <summary>The form of the profile as it comes from the page (not yet checked). <see cref="Email"/> counts only while the account has none.</summary>
public sealed record ProfileInput(string DisplayName, string Language, string TimeZone, string Scheme, string Email = "");

/// <summary>
/// The own account of a person: profile, theme, password. Every function takes the id of the person and touches only their own record (an administrator edits other accounts
/// through <see cref="UserAdmin"/>).
/// </summary>
public sealed class Profiles(AppDbContext db, PasswordService passwords, SessionService sessions, AppDeviceService devices)
{
    public Task<Profile?> GetAsync(long userId, CancellationToken ct = default)
        => db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new Profile(u.Email, u.UserName, u.DisplayName, u.Language, u.TimeZone, u.Scheme, u.PasswordHash != string.Empty))
            .FirstOrDefaultAsync(ct);

    /// <summary>Saves the profile. The errors name the field of the form; no profile and no errors means the account is gone.</summary>
    public async Task<(Profile? Saved, List<FieldError> Errors)> UpdateAsync(long userId, ProfileInput input, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return (null, []);
        }

        var errors = new List<FieldError>();
        var name = Domain.Selling.Limits.CleanName(input.DisplayName);
        if (name.Length == 0)
        {
            errors.Add(new FieldError(nameof(ProfileInput.DisplayName), Text.T("Account.Name.Required")));
        }

        if (!Dates.IsZone(input.TimeZone))
        {
            errors.Add(new FieldError(nameof(ProfileInput.TimeZone), Text.T("Settings.TimeZone.Invalid")));
        }

        // an account of before gets its address here; from then on it signs in with that, and the old user name is free
        var email = AccountService.Normalize(input.Email);
        if (user.Email.Length == 0 && email.Length > 0)
        {
            if (!AccountService.IsEmail(email))
            {
                errors.Add(new FieldError(nameof(ProfileInput.Email), Text.T("Account.Email.Invalid")));
            }
            else if (await db.Users.AnyAsync(u => u.Email == email, ct))
            {
                errors.Add(new FieldError(nameof(ProfileInput.Email), Text.T("Account.Email.Taken")));
            }
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        if (user.Email.Length == 0 && email.Length > 0)
        {
            user.Email = email;
            user.UserName = null;
        }

        user.DisplayName = name.Length > 120 ? name[..120] : name;
        user.Language = Languages.IsSupported(input.Language) ? Languages.Normalize(input.Language) : string.Empty;
        user.TimeZone = input.TimeZone;
        user.Scheme = input.Scheme is "paper" or "contrast" or "oled" ? input.Scheme : "standard";
        await db.SaveChangesAsync(ct);
        return (new Profile(user.Email, user.UserName, user.DisplayName, user.Language, user.TimeZone, user.Scheme), []);
    }

    /// <summary>The theme button of the menu (system, light, dark).</summary>
    public async Task<bool> SetThemeAsync(long userId, string theme, CancellationToken ct = default)
    {
        if (theme is not ("system" or "light" or "dark"))
        {
            return false;
        }

        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Theme, theme), ct);
        return true;
    }

    /// <summary>Checks the password of the person (before something that cannot be undone). Null when the account is gone.</summary>
    public async Task<bool?> CheckPasswordAsync(long userId, string password, CancellationToken ct = default)
    {
        var hash = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PasswordHash).FirstOrDefaultAsync(ct);
        return hash is null ? null : passwords.Verify(hash, password);
    }

    /// <summary>
    /// A new password: the current one first. Every app and every session of the person ends but the one in <paramref name="sessionId"/>. <c>null</c> = done; else the field and the message.
    /// </summary>
    public async Task<FieldError?> ChangePasswordAsync(long userId, string current, string next, string repeat, long? sessionId, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !passwords.Verify(user.PasswordHash, current))
        {
            return new FieldError("Current", Text.T("Password.Current.Wrong"));
        }

        if (PasswordService.Check(next, user.SignInName) is { } problem)
        {
            return new FieldError("New", problem);
        }

        if (next != repeat)
        {
            return new FieldError("Repeat", Text.T("Password.Mismatch"));
        }

        user.PasswordHash = passwords.Hash(next);
        await db.SaveChangesAsync(ct);
        await sessions.RevokeAllAsync(userId, sessionId);
        await devices.RevokeAllAsync(userId, ct);
        return null;
    }
}
