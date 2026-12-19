using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services.Auth;

namespace TapSale.Services.Accounts;

public sealed record UserRow(long Id, string DisplayName, string SignInName, UserRole Role, bool IsActive, bool Locked, DateTime? LastLogin, DateTime Created, int Apps);

/// <summary>What the list of accounts shows and in which order (as it comes from the toolbar).</summary>
public sealed record UserCriteria(string? Search, string? Role, string? State, string Sort, bool Descending, int Page, int PageSize);

public sealed record UserList(List<UserRow> Items, int Total, int Matching);

public sealed record UserDetail(long Id, string DisplayName, string Email, string? UserName, UserRole Role, bool IsActive);

/// <summary>The form of an account as it comes from the page (not yet checked).</summary>
public sealed record UserInput(string DisplayName, string Email, UserRole Role, bool IsActive, string Password);

/// <summary>The outcome of saving an account: the errors by field, or that it is saved.</summary>
public sealed record UserSaved(List<FieldError> Errors, bool Found = true)
{
    public bool Ok => Found && Errors.Count == 0;
}

public enum UserDeleted
{
    Done,
    NotFound,

    /// <summary>The own account (that goes through the person's own settings), or the last active administrator.</summary>
    CannotDelete,
}

/// <summary>
/// The accounts of the installation, for administrators. Every function checks first that the actor is an active administrator, whatever the page did before. The last
/// active administrator cannot lose the role, be switched off or be deleted – decided under the lock of the accounts. An administrator never sees the lists of others.
/// </summary>
public sealed class UserAdmin(AppDbContext db, AccountService accounts, PasswordService passwords, SessionService sessions, Apps.AppDeviceService devices, AccountDataService data)
{
    public Task<bool> IsAdminAsync(long actorId, CancellationToken ct = default) => db.Users.AnyAsync(u => u.Id == actorId && u.Role == UserRole.Admin && u.IsActive, ct);

    /// <summary><c>null</c> = the actor is no administrator.</summary>
    public async Task<UserList?> ListAsync(long actorId, UserCriteria criteria, CancellationToken ct = default)
    {
        if (!await IsAdminAsync(actorId, ct))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        var query = db.Users.AsNoTracking();
        if (criteria.Search is not null)
        {
            var s = criteria.Search.ToLower();
            query = query.Where(u => u.DisplayName.ToLower().Contains(s) || u.Email.Contains(s) || (u.UserName != null && u.UserName.Contains(s)));
        }

        query = criteria.Role switch
        {
            "admin" => query.Where(u => u.Role == UserRole.Admin),
            "user" => query.Where(u => u.Role == UserRole.User),
            _ => query,
        };
        query = criteria.State switch
        {
            "active" => query.Where(u => u.IsActive),
            "disabled" => query.Where(u => !u.IsActive),
            _ => query,
        };
        query = (criteria.Sort, criteria.Descending) switch
        {
            ("email", false) => query.OrderBy(u => u.Email),
            ("email", true) => query.OrderByDescending(u => u.Email),
            ("login", false) => query.OrderBy(u => u.LastLoginDate),
            ("login", true) => query.OrderByDescending(u => u.LastLoginDate),
            ("created", false) => query.OrderBy(u => u.CreateDate),
            ("created", true) => query.OrderByDescending(u => u.CreateDate),
            (_, true) => query.OrderByDescending(u => u.DisplayName),
            _ => query.OrderBy(u => u.DisplayName),
        };

        var total = await db.Users.CountAsync(ct);
        var matching = await query.CountAsync(ct);
        var rows = await query.Skip((criteria.Page - 1) * criteria.PageSize).Take(criteria.PageSize)
            .Select(u => new { u.Id, u.DisplayName, u.Email, u.UserName, u.Role, u.IsActive, u.LockoutUntil, u.LastLoginDate, u.CreateDate, Apps = db.AppDevices.Count(d => d.UserId == u.Id) })
            .ToListAsync(ct);
        return new UserList(
            [.. rows.Select(u => new UserRow(u.Id, u.DisplayName, u.Email.Length > 0 ? u.Email : u.UserName ?? string.Empty, u.Role, u.IsActive, u.LockoutUntil > now, u.LastLoginDate, u.CreateDate, u.Apps))],
            total, matching);
    }

    /// <summary><c>null</c> = no such account, or the actor is no administrator.</summary>
    public async Task<UserDetail?> GetAsync(long actorId, long id, CancellationToken ct = default)
        => await IsAdminAsync(actorId, ct)
            ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => new UserDetail(u.Id, u.DisplayName, u.Email, u.UserName, u.Role, u.IsActive)).FirstOrDefaultAsync(ct)
            : null;

    public async Task<(User? Created, List<FieldError> Errors)> CreateAsync(long actorId, UserInput input, string? timeZone, CancellationToken ct = default)
    {
        if (!await IsAdminAsync(actorId, ct))
        {
            return (null, [new FieldError(string.Empty, Text.T("Common.NotAllowed"))]);
        }

        var (created, error) = await accounts.CreateAsync(input.Email, input.DisplayName, input.Password, Enum.IsDefined(input.Role) ? input.Role : UserRole.User, timeZone);
        if (created is null)
        {
            return (null, [error!]);
        }

        if (!input.IsActive)
        {
            created.IsActive = false;
            await db.SaveChangesAsync(ct);
        }

        return (created, []);
    }

    /// <summary>
    /// Saves an account. A new password, and switching it off, ends every session and app of the person (the session <paramref name="currentSessionId"/> of who does it to
    /// themselves stays). Another role counts from the next request on.
    /// </summary>
    public async Task<UserSaved> UpdateAsync(long actorId, long id, UserInput input, long? currentSessionId, CancellationToken ct = default)
    {
        var signOut = false;
        var saved = await AccountLock.RunAsync(db, async () =>
        {
            if (!await IsAdminAsync(actorId, ct) || await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) is not { } user)
            {
                return new UserSaved([], Found: false);
            }

            var errors = new List<FieldError>();
            var email = AccountService.Normalize(input.Email);
            if (email.Length == 0 && user.UserName is not null)
            {
                // an account of before may stay without an address for now
            }
            else if (!AccountService.IsEmail(email))
            {
                errors.Add(new FieldError(nameof(UserInput.Email), Text.T("Account.Email.Invalid")));
            }
            else if (await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id, ct))
            {
                errors.Add(new FieldError(nameof(UserInput.Email), Text.T("Account.Email.Taken")));
            }

            var name = Domain.Selling.Limits.CleanName(input.DisplayName);
            if (name.Length == 0)
            {
                errors.Add(new FieldError(nameof(UserInput.DisplayName), Text.T("Account.Name.Required")));
            }

            if ((input.Role != UserRole.Admin || !input.IsActive) && await AccountLock.IsLastAdminAsync(db, user.Id, ct))
            {
                errors.Add(new FieldError(nameof(UserInput.Role), Text.T("Users.LastAdmin")));
            }

            if (!string.IsNullOrEmpty(input.Password) && PasswordService.Check(input.Password, email) is { } problem)
            {
                errors.Add(new FieldError(nameof(UserInput.Password), problem));
            }

            if (errors.Count > 0)
            {
                return new UserSaved(errors);
            }

            user.DisplayName = name.Length > 120 ? name[..120] : name;
            if (email.Length > 0)
            {
                user.Email = email;
                user.UserName = null;
            }

            user.Role = Enum.IsDefined(input.Role) ? input.Role : UserRole.User;
            user.IsActive = input.IsActive;
            if (!string.IsNullOrEmpty(input.Password))
            {
                user.PasswordHash = passwords.Hash(input.Password);
                user.LockoutUntil = null;
                user.FailedLogins = 0;
            }

            await db.SaveChangesAsync(ct);
            signOut = !input.IsActive || !string.IsNullOrEmpty(input.Password);
            return new UserSaved([]);
        }, ct);

        if (signOut)
        {
            await sessions.RevokeAllAsync(id, actorId == id ? currentSessionId : null);
            await devices.RevokeAllAsync(id, ct);
        }

        SessionService.Invalidate();
        return saved;
    }

    /// <summary>Deletes an account for good, as when the person deletes it themselves: their lists go, their sales at the lists of others stay without a name.</summary>
    public async Task<UserDeleted> DeleteAsync(long actorId, long id, CancellationToken ct = default)
    {
        if (!await IsAdminAsync(actorId, ct) || !await db.Users.AnyAsync(u => u.Id == id, ct))
        {
            return UserDeleted.NotFound;
        }

        return id != actorId && await data.EraseAsync(id, ct) ? UserDeleted.Done : UserDeleted.CannotDelete;
    }
}
