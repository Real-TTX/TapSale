namespace TapSale.Data;

/// <summary>What every record of the shell has: an Id (BIGINT) and who wrote it when (filled by <see cref="AppDbContext"/>).</summary>
public abstract class AccountEntity : Audited
{
    public long Id { get; set; }
}

public enum UserRole
{
    Admin = 1,
    User = 2,
}

/// <summary>An account of the standalone TapSale. The product knows it as a <see cref="Person"/> with the same id.</summary>
public sealed class User : AccountEntity
{
    /// <summary>The address to sign in with; unique, lower case. Empty only for an account of before that has not named one yet (<see cref="UserName"/>).</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>The user name of the TapSale of before: signs in until the account has an address, then it is gone.</summary>
    public string? UserName { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Read on every request, never kept in the cookie: who is no administrator any more is none from the next click on.</summary>
    public UserRole Role { get; set; } = UserRole.User;

    public bool IsActive { get; set; } = true;

    /// <summary>The IANA time zone dates are shown in and a day is counted in.</summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>The language of the interface: en or de; empty = the language of the browser.</summary>
    public string Language { get; set; } = string.Empty;

    public int FailedLogins { get; set; }

    public DateTime? LockoutUntil { get; set; }

    public DateTime? LastLoginDate { get; set; }

    /// <summary>system, light or dark.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>standard, paper, contrast or oled.</summary>
    public string Scheme { get; set; } = "standard";

    /// <summary>The person of MatIdentity (the claim <c>sub</c>) this account is linked with; null = a local account only.</summary>
    public string? ExternalSubject { get; set; }

    /// <summary>What the person signs in with: the address, or the user name of before.</summary>
    public string SignInName => Email.Length > 0 ? Email : UserName ?? string.Empty;
}

/// <summary>A signed-in browser. The cookie carries the <see cref="Token"/>; the session lives in the database.</summary>
public sealed class UserSession : AccountEntity
{
    public Guid Token { get; set; } = Guid.NewGuid();

    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>Written at most every five minutes.</summary>
    public DateTime LastSeenDate { get; set; }

    public DateTime ExpiresDate { get; set; }

    public bool IsRevoked { get; set; }

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    /// <summary>The ID token of a sign-in through MatIdentity (for the sign-out there); null for a local sign-in. A secret: never exported.</summary>
    public string? IdentityToken { get; set; }

    /// <summary>The session of MatIdentity (the claim <c>sid</c>) this session started with: the back-channel logout ends it by this.</summary>
    public string? IdentitySessionId { get; set; }
}

/// <summary>A device that signed in to the API for apps: TapSale on a computer, a phone or a tablet.</summary>
public sealed class AppDevice : AccountEntity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>The app: <c>tapsale</c> (Windows, macOS) or <c>tapsale-ios</c> (iPhone, iPad).</summary>
    public string Client { get; set; } = string.Empty;

    /// <summary>The name the device gave itself ("KASSE-1", "Annas iPad"): what its sales name as their till.</summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>SHA-256 of the token (hex, lower case). The token itself is handed to the device once and never kept. A secret: never exported.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTime? LastUsedDate { get; set; }

    public string? LastIpAddress { get; set; }
}

/// <summary>Where a device sign-in stands: waiting for the person, allowed, or denied.</summary>
public enum AppDeviceCodeState
{
    Pending = 0,
    Allowed = 1,
    Denied = 2,
}

/// <summary>
/// A device sign-in that runs (RFC 8628 in short): the device polls with its secret device code (only its SHA-256 is kept), the person allows or denies the code they
/// see (<see cref="UserCode"/>, <c>WXYZ-1234</c>) on <c>/Account/Apps/Link</c>. Allowed, the device fetches its token once (<see cref="FetchedDate"/>). The
/// housekeeping removes it a day after it expired.
/// </summary>
public sealed class AppDeviceCode : AccountEntity
{
    /// <summary>SHA-256 of the device code (hex). A secret: never exported.</summary>
    public string DeviceCodeHash { get; set; } = string.Empty;

    public string UserCode { get; set; } = string.Empty;

    public string Client { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public DateTime ExpiresDate { get; set; }

    public AppDeviceCodeState State { get; set; } = AppDeviceCodeState.Pending;

    /// <summary>The person who allowed or denied it.</summary>
    public long? UserId { get; set; }

    /// <summary>When the device fetched its token (only once).</summary>
    public DateTime? FetchedDate { get; set; }
}

/// <summary>The settings of the whole installation (one row, Id 1).</summary>
public sealed class SystemSetting : AccountEntity
{
    /// <summary>Whether anyone may create an account. The first account of an installation can always be made and becomes the administrator; after it administrators make them.</summary>
    public bool RegistrationOpen { get; set; }

    /// <summary>The address the server is reached at from outside (the sign-in of apps shows it); empty = the address of the request.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>The look of MatUi for everybody (<c>data-look</c>): <c>airy</c>, <c>depth</c> or <c>standard</c>.</summary>
    public string Look { get; set; } = Services.AppearanceService.DefaultLook;

    /// <summary>The accent of the installation, <c>#RRGGBB</c>; empty = TapSale's.</summary>
    public string? AccentColor { get; set; }
}
