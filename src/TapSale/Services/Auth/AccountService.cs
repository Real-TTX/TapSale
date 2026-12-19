using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Localization;

namespace TapSale.Services;

public sealed record SignInResult(User? User, string? Error);

/// <summary>A message for one field of a form.</summary>
public sealed record FieldError(string Field, string Message);

/// <summary>
/// The lock of the accounts: who is the first one, and whether an administrator is the last one, is decided alone – two first visitors do not both become administrator, two
/// administrators do not demote each other.
/// </summary>
public static class AccountLock
{
    private const int Space = 0x54415053;

    public static async Task<T> RunAsync<T>(AppDbContext db, Func<Task<T>> work, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await TakeAsync(db, ct);
            return await work();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await TakeAsync(db, ct);
        var result = await work();
        await transaction.CommitAsync(ct);
        return result;
    }

    private static Task TakeAsync(AppDbContext db, CancellationToken ct) => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({Space}, 0)", ct);

    /// <summary>Is this the last active administrator, who must not go (call it under the lock)?</summary>
    public static async Task<bool> IsLastAdminAsync(AppDbContext db, long id, CancellationToken ct = default)
        => await db.Users.AnyAsync(u => u.Id == id && u.Role == UserRole.Admin && u.IsActive, ct)
           && !await db.Users.AnyAsync(u => u.Id != id && u.Role == UserRole.Admin && u.IsActive, ct);
}

/// <summary>Accounts: making one (the first is the administrator), and signing in with a lockout after failed attempts.</summary>
public sealed class AccountService(AppDbContext db, PasswordService passwords)
{
    /// <summary>The failed attempts in a row that lock an account.</summary>
    public const int MaxFailures = 8;

    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(10);

    public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsEmail(string? email)
        => !string.IsNullOrWhiteSpace(email) && email.Length <= 254 && email.Contains('@', StringComparison.Ordinal) && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email.Trim();

    public Task<bool> AnyUserAsync() => db.Users.AnyAsync();

    /// <summary>Whether an account of before still signs in with its user name.</summary>
    public Task<bool> AnyUserNameAsync(CancellationToken ct = default) => db.Users.AnyAsync(u => u.UserName != null, ct);

    /// <summary>Whether a person has an account: any but the administrator a headless install seeds (<see cref="Database.SeedAdminAsync(WebApplication)"/>).</summary>
    public Task<bool> AnyPersonAsync() => db.Users.AnyAsync(u => u.Email != Database.SeededAdminEmail);

    public Task<SystemSetting> SettingsAsync() => SettingsStore.LoadAsync(db);

    /// <summary>
    /// Somebody makes their own account: the very first one is the administrator, later ones only while the registration is open. Asked under the lock of the accounts, so
    /// there is one first person.
    /// </summary>
    public Task<(User? User, FieldError? Error)> RegisterAsync(string email, string displayName, string password, string? timeZone = null, string? language = null)
        => AccountLock.RunAsync(db, async () =>
        {
            var first = !await AnyUserAsync();
            return first || (await SettingsAsync()).RegistrationOpen
                ? await AddAsync(email, displayName, password, first ? UserRole.Admin : UserRole.User, timeZone, language)
                : (null, new FieldError(string.Empty, Text.T("Account.Register.Closed")));
        });

    /// <summary>Makes an account with a role (an administrator, the set-up).</summary>
    public Task<(User? User, FieldError? Error)> CreateAsync(string email, string displayName, string password, UserRole role, string? timeZone = null, string? language = null)
        => AccountLock.RunAsync(db, () => AddAsync(email, displayName, password, role, timeZone, language));

    private async Task<(User? User, FieldError? Error)> AddAsync(string email, string displayName, string password, UserRole role, string? timeZone, string? language)
    {
        email = Normalize(email);
        if (!IsEmail(email))
        {
            return (null, new FieldError("Email", Text.T("Account.Email.Invalid")));
        }

        if (PasswordService.Check(password, email) is { } problem)
        {
            return (null, new FieldError("Password", problem));
        }

        if (await db.Users.AnyAsync(u => u.Email == email))
        {
            return (null, new FieldError("Email", Text.T("Account.Email.Taken")));
        }

        var name = Domain.Selling.Limits.CleanName(displayName);
        var user = new User
        {
            Email = email,
            DisplayName = name.Length == 0 ? email.Split('@')[0] : name.Length > 120 ? name[..120] : name,
            PasswordHash = passwords.Hash(password),
            Role = role,
            TimeZone = Dates.IsZone(timeZone) ? timeZone! : "Europe/Berlin",
            Language = Languages.IsSupported(language) ? Languages.Normalize(language) : string.Empty,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        await ProvisionAsync(user);
        return (user, null);
    }

    /// <summary>What a new account needs after it was saved: it is its own creator (the audit column could not name it before it had an id).</summary>
    public async Task ProvisionAsync(User user)
    {
        user.CreateUserId ??= user.Id;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Signs in with the address (or the user name of before, while the account has no address) and the password. After <see cref="MaxFailures"/> failures in a row the
    /// account is locked for <see cref="Lockout"/>; the failures are counted in the database, so attempts at the same moment all count.
    /// </summary>
    public async Task<SignInResult> SignInAsync(string name, string password)
    {
        name = Normalize(name);
        var user = name.Length == 0 ? null : await db.Users.FirstOrDefaultAsync(u => u.Email == name || u.UserName == name);
        if (user is null)
        {
            passwords.SpendTime(password);
            return new SignInResult(null, Text.T("Account.Login.Wrong"));
        }

        var now = DateTime.UtcNow;
        if (user.LockoutUntil is { } until && until > now)
        {
            return new SignInResult(null, Text.T("Account.LockedOut"));
        }

        if (!passwords.Verify(user.PasswordHash, password))
        {
            var end = now + Lockout;
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LockoutUntil, u => u.FailedLogins + 1 >= MaxFailures ? (DateTime?)end : u.LockoutUntil)
                .SetProperty(u => u.FailedLogins, u => u.FailedLogins + 1 >= MaxFailures ? 0 : u.FailedLogins + 1));
            return new SignInResult(null, Text.T("Account.Login.Wrong"));
        }

        if (!user.IsActive)
        {
            return new SignInResult(null, Text.T("Account.Login.Inactive"));
        }

        user.FailedLogins = 0;
        user.LockoutUntil = null;
        user.LastLoginDate = now;
        await db.SaveChangesAsync();
        return new SignInResult(user, null);
    }
}
