using TapSale.Data;

namespace TapSale.Services;

/// <summary>What the pages need to know about the signed-in person, read once per request from the session (no query of its own).</summary>
public sealed record UserSnapshot(long Id, string Email, string DisplayName, UserRole Role, string Theme, string Scheme, string TimeZone, string Language);

/// <summary>The signed-in person of the request: a browser with its session, or a device with its token. Background work has none.</summary>
public sealed class CurrentUser(IHttpContextAccessor accessor)
{
    public const string ItemKey = "TapSale.User";

    /// <summary>The name of the device of a request of the API for apps (<see cref="Apps.AppTokenHandler"/>).</summary>
    public const string DeviceNameKey = "TapSale.DeviceName";

    /// <summary>The name of the device that signed in with a token; null for a browser.</summary>
    public string? DeviceName => accessor.HttpContext?.Items[DeviceNameKey] as string;

    public UserSnapshot? Snapshot => accessor.HttpContext?.Items[ItemKey] as UserSnapshot;

    public bool IsAuthenticated => Snapshot is not null;

    public long? Id => Snapshot?.Id;

    /// <summary>The id of the signed-in person; throws when there is none (only call it behind the sign-in).</summary>
    public long RequiredId => Snapshot?.Id ?? throw new InvalidOperationException("No signed-in user.");

    public bool IsAdmin => Snapshot?.Role == UserRole.Admin;

    public string DisplayName => Snapshot?.DisplayName ?? string.Empty;

    public string TimeZone => Snapshot?.TimeZone ?? "Europe/Berlin";

    public string RoleName => Localization.Text.T(Snapshot?.Role == UserRole.Admin ? "Common.Role.Admin" : "Common.Role.User");
}
