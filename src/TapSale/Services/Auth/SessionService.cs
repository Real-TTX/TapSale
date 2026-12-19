using System.Security.Claims;
using TapSale.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace TapSale.Services;

/// <summary>
/// Sessions. A session is a row in <c>UserSession</c>; the cookie only carries its token (signed and encrypted by the data protection keys in the volume),
/// so a session survives a restart of the container and can be ended. Every request checks the session (cached for a few seconds).
/// </summary>
public sealed class SessionService(AppDbContext db, IMemoryCache cache)
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string SessionClaim = "sid";

    private static readonly TimeSpan ShortSession = TimeSpan.FromHours(12);
    /// <summary>A till stays signed in until somebody signs it out (a year and a month after its last use at the latest: no browser keeps a cookie longer).</summary>
    private static readonly TimeSpan LongSession = TimeSpan.FromDays(400);
    private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(5);
    private static int _generation;

    private sealed record Cached(UserSnapshot User, long SessionId, DateTime ExpiresDate, DateTime LastSeenDate, bool Remember);

    /// <summary>Forget what was cached about sessions and users (after a user or a session changed).</summary>
    public static void Invalidate() => Interlocked.Increment(ref _generation);

    internal static int Generation => Volatile.Read(ref _generation);

    public static UserSnapshot Snapshot(User u) => new(u.Id, u.SignInName, u.DisplayName, u.Role, u.Theme, u.Scheme, u.TimeZone, u.Language);

    /// <summary>
    /// Starts a session. After a sign-in through MatIdentity the session keeps its ID token (for the sign-out there) and the session of MatIdentity it started
    /// with (the claim <c>sid</c>, for the back-channel logout).
    /// </summary>
    public async Task SignInAsync(HttpContext http, User user, bool remember, string? identityToken = null, string? identitySessionId = null)
    {
        var now = DateTime.UtcNow;
        var session = new UserSession
        {
            UserId = user.Id,
            Token = Guid.NewGuid(),
            LastSeenDate = now,
            ExpiresDate = now + (remember ? LongSession : ShortSession),
            CreateUserId = user.Id,
            UserAgent = Trim(http.Request.Headers.UserAgent.ToString(), 300),
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            IdentityToken = string.IsNullOrEmpty(identityToken) ? null : identityToken,
            IdentitySessionId = Trim(identitySessionId, 200),
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();

        var identity = new ClaimsIdentity([new Claim(SessionClaim, session.Token.ToString()), new Claim("rem", remember ? "1" : "0")], Scheme);
        await http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties
        {
            IsPersistent = remember,
            ExpiresUtc = session.ExpiresDate,
            AllowRefresh = true,
        });
    }

    public async Task SignOutAsync(HttpContext http)
    {
        if (Guid.TryParse(http.User.FindFirstValue(SessionClaim), out var token))
        {
            await db.Sessions.Where(s => s.Token == token).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRevoked, true));
            Invalidate();
        }

        await http.SignOutAsync(Scheme);
    }

    /// <summary>Ends every session of a user, except one (the current one, after a change of the password).</summary>
    public async Task RevokeAllAsync(long userId, long? exceptSessionId = null)
    {
        await db.Sessions.Where(s => s.UserId == userId && s.Id != exceptSessionId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRevoked, true));
        Invalidate();
    }

    public static long? CurrentSessionId(HttpContext http) => http.Items["TapSale.SessionId"] as long?;

    /// <summary>The ID token of MatIdentity the current session started with; null for a local sign-in.</summary>
    public async Task<string?> IdentityTokenAsync(HttpContext http)
        => CurrentSessionId(http) is { } id
            ? await db.Sessions.AsNoTracking().Where(s => s.Id == id).Select(s => s.IdentityToken).FirstOrDefaultAsync()
            : null;

    /// <summary>
    /// The back-channel logout of MatIdentity: with <paramref name="identitySessionId"/> the sessions that started with that session of MatIdentity end (only those
    /// of the person of <paramref name="subject"/> when it is named too); with <paramref name="subject"/> alone every session of the account linked with it.
    /// An unknown subject or session ends nothing. The next request of an ended session is signed out (<see cref="ValidateAsync"/>). Answers how many ended.
    /// </summary>
    public async Task<int> EndIdentitySessionsAsync(string? subject, string? identitySessionId, CancellationToken ct = default)
    {
        var sessions = db.Sessions.Where(s => !s.IsRevoked);
        if (!string.IsNullOrEmpty(identitySessionId))
        {
            sessions = sessions.Where(s => s.IdentitySessionId == identitySessionId);
            if (!string.IsNullOrEmpty(subject))
            {
                sessions = sessions.Where(s => s.User!.ExternalSubject == subject);
            }
        }
        else if (!string.IsNullOrEmpty(subject))
        {
            sessions = sessions.Where(s => s.User!.ExternalSubject == subject);
        }
        else
        {
            return 0;
        }

        var ended = await sessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRevoked, true), ct);
        Invalidate();
        return ended;
    }

    /// <summary>Runs for every request with a cookie: accepts it only while its session is valid and the user is active.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var http = context.HttpContext;
        var token = context.Principal?.FindFirstValue(SessionClaim);
        var service = http.RequestServices.GetRequiredService<SessionService>();
        var found = Guid.TryParse(token, out var guid) ? await service.LoadAsync(guid) : null;
        if (found is null)
        {
            context.RejectPrincipal();
            await http.SignOutAsync(Scheme);
            return;
        }

        http.Items[CurrentUser.ItemKey] = found.User;
        http.Items["TapSale.SessionId"] = found.SessionId;

        var claims = new List<Claim>
        {
            new(SessionClaim, guid.ToString()),
            new("rem", found.Remember ? "1" : "0"),
            new(ClaimTypes.NameIdentifier, found.User.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, found.User.Email),
            new(ClaimTypes.Role, found.User.Role.ToString()),
        };
        context.ReplacePrincipal(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)));
    }

    private async Task<Cached?> LoadAsync(Guid token)
    {
        var key = $"session:{_generation}:{token}";
        if (!cache.TryGetValue(key, out Cached? cached))
        {
            var row = await db.Sessions.AsNoTracking()
                .Where(s => s.Token == token)
                .Select(s => new { s.Id, s.IsRevoked, s.ExpiresDate, s.LastSeenDate, s.User })
                .FirstOrDefaultAsync();
            if (row is null || row.IsRevoked || row.User is null || !row.User.IsActive)
            {
                return null;
            }

            var remember = row.ExpiresDate - row.LastSeenDate > ShortSession + TimeSpan.FromMinutes(1);
            cached = new Cached(Snapshot(row.User), row.Id, row.ExpiresDate, row.LastSeenDate, remember);
            cache.Set(key, cached, TimeSpan.FromSeconds(20));
        }

        if (cached is null || cached.ExpiresDate < DateTime.UtcNow)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        if (now - cached.LastSeenDate < TouchEvery)
        {
            return cached;
        }

        var expires = now + (cached.Remember ? LongSession : ShortSession);
        await db.Sessions.Where(s => s.Id == cached.SessionId).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenDate, now).SetProperty(x => x.ExpiresDate, expires));
        var touched = cached with { LastSeenDate = now, ExpiresDate = expires };
        cache.Set(key, touched, TimeSpan.FromSeconds(20));
        return touched;
    }

    private static string? Trim(string? text, int max) => string.IsNullOrEmpty(text) ? null : text.Length <= max ? text : text[..max];
}
