using System.Text.RegularExpressions;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Services;
using TapSale.Services.Takeover;

namespace TapSale;

/// <summary>
/// Docker <c>HEALTHCHECK</c> without curl: the app asks its own <c>/api/health</c> (platform contract: 200 for ok and degraded, 503 for down, so a degraded app is not
/// restarted) and answers with an exit code.
/// </summary>
public static partial class HealthCheck
{
    [GeneratedRegex(@":(\d+)")]
    private static partial Regex PortRegex();

    public static async Task<int> RunAsync()
    {
        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        var match = PortRegex().Match(urls ?? string.Empty);
        var port = match.Success ? match.Groups[1].Value : "9262";

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await http.GetAsync($"http://localhost:{port}/api/health");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}

public static class Database
{
    /// <summary>The variable whose value seeds the first administrator (<see cref="SeedAdminAsync(WebApplication)"/>).</summary>
    public const string AdminPasswordVariable = "TAPSALE_ADMIN_PASSWORD";

    /// <summary>The address the seeded administrator signs in with (the local form, <c>/Account/Login?local=1</c>).</summary>
    public const string SeededAdminEmail = "admin@tapsale.local";

    /// <summary>
    /// A headless install (Mattiverse sets <c>TAPSALE_ADMIN_PASSWORD</c> to a generated value): while there is no user at all, the administrator
    /// <see cref="SeededAdminEmail"/> is created with that password. Then nobody has to register first, and the registration is closed from the start. Without the variable nothing changes; the password of an existing account is never changed from here.
    /// </summary>
    public static async Task SeedAdminAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        await SeedAdminAsync(scope.ServiceProvider.GetRequiredService<AccountService>(), app.Configuration[AdminPasswordVariable], app.Logger);
    }

    /// <summary>The work of <see cref="SeedAdminAsync(WebApplication)"/>; true when the administrator was created.</summary>
    public static async Task<bool> SeedAdminAsync(AccountService accounts, string? password, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(password) || await accounts.AnyUserAsync())
        {
            return false;
        }

        var (user, error) = await accounts.CreateAsync(SeededAdminEmail, "Administrator", password, UserRole.Admin);
        if (user is null)
        {
            logger.LogError("The administrator of {Variable} was not created: {Error}", AdminPasswordVariable, error);
            return false;
        }

        logger.LogInformation("Administrator {Email} created from {Variable}.", SeededAdminEmail, AdminPasswordVariable);
        return true;
    }

    /// <summary>Creates and updates the tables. The database container may still be starting: try again for a while before giving up.</summary>
    public static async Task MigrateWithRetryAsync(WebApplication app)
    {
        const int attempts = 30;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.MigrateAsync();
                app.Logger.LogInformation("The database is up to date.");
                return;
            }
            catch (Exception ex) when (attempt < attempts)
            {
                app.Logger.LogWarning("The database is not ready yet (attempt {Attempt}/{Attempts}): {Message}", attempt, attempts, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// Once, on a server without an account that finds the database of the TapSale of before in its data folder: everything in it moves in (<see cref="TakeoverService"/>).
    /// A takeover that fails leaves the new database empty and the old file as it is, and the server does not start: it would be set up anew over the old data.
    /// </summary>
    public static async Task TakeOverAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        if (await scope.ServiceProvider.GetRequiredService<TakeoverService>().RunAsync() is { } taken)
        {
            app.Logger.LogInformation("The old TapSale moved in: {People} people, {Lists} sale lists, {Products} products, {Sales} sales, {Shifts} shifts, {Pictures} pictures.",
                taken.People, taken.Lists, taken.Products, taken.Sales, taken.Shifts, taken.Pictures);
        }
    }
}

/// <summary>
/// Headers every response carries: no inline script or style (the toolkit needs none), nothing from another site, no guessing of types, no frame but a shell that is
/// configured (<c>MAT_FRAME_ANCESTORS</c>, MatPlatform).
/// </summary>
public sealed class SecurityHeaders(RequestDelegate next)
{
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; worker-src 'self'; manifest-src 'self'; " +
        "frame-src 'none'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "SAMEORIGIN";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        return next(context);
    }
}

/// <summary>The housekeeping that runs by itself: old sessions and sign-ins of devices go, and files of pictures nobody names.</summary>
public sealed class MaintenanceService(IServiceScopeFactory scopes, ILogger<MaintenanceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The housekeeping failed; it tries again later.");
                }

                await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the app stops
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<InstanceService>().CleanUpAsync(ct);
        logger.LogInformation("Housekeeping: {Sessions} old sessions, {Codes} sign-ins of devices, {Files} files removed.", result.Sessions, result.Codes, result.Files);
    }
}

/// <summary>
/// A text that is posted empty is an empty string, not <c>null</c>: the properties of the page models are not nullable, so the code never meets a null in a text.
/// </summary>
public sealed class EmptyStringBinderProvider : Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinderProvider
{
    public Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinder? GetBinder(Microsoft.AspNetCore.Mvc.ModelBinding.ModelBinderProviderContext context)
        => context.Metadata.ModelType == typeof(string) ? new EmptyStringBinder() : null;

    private sealed class EmptyStringBinder : Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinder
    {
        public Task BindModelAsync(Microsoft.AspNetCore.Mvc.ModelBinding.ModelBindingContext bindingContext)
        {
            var result = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
            if (result == Microsoft.AspNetCore.Mvc.ModelBinding.ValueProviderResult.None)
            {
                return Task.CompletedTask;
            }

            bindingContext.ModelState.SetModelValue(bindingContext.ModelName, result);
            bindingContext.Result = Microsoft.AspNetCore.Mvc.ModelBinding.ModelBindingResult.Success(result.FirstValue ?? string.Empty);
            return Task.CompletedTask;
        }
    }
}
