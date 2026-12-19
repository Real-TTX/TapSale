using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Apps;

namespace TapSale.Api;

/// <summary>The bodies of the device sign-in.</summary>
public sealed record DeviceStartInput(string? Client, string? DeviceName);

/// <summary>The body of <c>device/poll</c>.</summary>
public sealed record DevicePollInput(string? DeviceCode);

/// <summary>
/// The sign-in of a device to the API for apps of the standalone TapSale (docs/APP-API.md "Device sign-in"): <c>device/start</c> and <c>device/poll</c> without a token, the
/// person allows the code on <c>/Account/Apps/Link</c>; <c>device/logout</c> with the token. How a device signs in is the host's, not TapSale.Web's.
/// </summary>
public static class DeviceSignInApi
{
    /// <summary>The rate limit of the sign-in (start and poll): per address.</summary>
    public const string SignInPolicy = "appsignin";

    /// <summary>The sign-in per address: 60 a minute (a start and a poll every 3 s, a few devices behind one address).</summary>
    public static void AddRateLimit(RateLimiterOptions options)
        => options.AddPolicy(SignInPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    public static void MapDeviceSignIn(this RouteGroupBuilder api)
    {
        api.MapPost("device/start", async (HttpContext http, AppDeviceService devices, InstanceService instance) =>
        {
            if (await BodyAsync<DeviceStartInput>(http) is not { } body)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_body", "Api.InvalidBody");
            }

            var url = (await instance.SettingsAsync()).PublicUrl ?? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}";
            return Results.Json(await devices.StartAsync(body.Client, body.DeviceName, url, http.RequestAborted));
        }).AllowAnonymous().RequireRateLimiting(SignInPolicy);

        api.MapPost("device/poll", async (HttpContext http, AppDeviceService devices) =>
        {
            if (await BodyAsync<DevicePollInput>(http) is not { } body)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_body", "Api.InvalidBody");
            }

            var poll = await devices.PollAsync(body.DeviceCode, http.RequestAborted);
            return poll.State switch
            {
                DevicePollState.Pending => Error(StatusCodes.Status428PreconditionRequired, "authorization_pending", "Apps.Api.Pending"),
                DevicePollState.Token => Results.Json(new { token = poll.Token, accountName = poll.AccountName }),
                DevicePollState.Denied => Error(StatusCodes.Status400BadRequest, "access_denied", "Apps.Api.Denied"),
                _ => Error(StatusCodes.Status400BadRequest, "expired_token", "Apps.Api.Expired"),
            };
        }).AllowAnonymous().RequireRateLimiting(SignInPolicy);

        api.MapPost("device/logout", async (HttpContext http, AppDeviceService devices) =>
        {
            await devices.LogoutAsync(http.Request.Headers.Authorization, http.RequestAborted);
            return Results.NoContent();
        }).RequireAuthorization(AppTokenHandler.Policy);
    }

    private static IResult Error(int status, string error, string text) => Results.Json(new { error, message = Text.T(text) }, statusCode: status);

    private static async Task<T?> BodyAsync<T>(HttpContext http)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(http.RequestAborted);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or BadHttpRequestException)
        {
            return null;
        }
    }
}
