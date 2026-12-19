using System.Security.Claims;
using System.Text.Encodings.Web;
using MatCloud.Modules;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TapSale.Hosting;

namespace TapSale.CloudModule.Tests;

/// <summary>
/// MatCloud's host services as the contract describes them, in memory: the accounts, the app switch, the shell, the database, the files, the plans, the device routes.
/// A request says who it is by a header: <c>X-User: 7</c> is the browser of account 7, with <c>X-Device: ANNA-PC</c> and <c>X-App: tapsale</c> a device of theirs.
/// </summary>
public sealed class FakeCloud(string connectionString, string dataDirectory, IHttpContextAccessor accessor) : ICloudAccounts, ICloudAppSwitch, IModuleShell, IModuleDatabase, IModuleFiles, ICloudStorage, IDeviceRoutes
{
    public Dictionary<long, CloudAccount> Accounts { get; } = [];

    public bool Enabled { get; set; } = true;

    /// <summary>How many bytes every plan has left; null: any number.</summary>
    public long? Left { get; set; }

    public Actor? Current
    {
        get
        {
            var headers = accessor.HttpContext?.Request.Headers;
            if (headers is null || !long.TryParse(headers["X-User"], out var id))
            {
                return null;
            }

            var device = headers["X-Device"].ToString();
            return device.Length == 0 ? new Actor(id, false) : new Actor(id, false, 55, device, headers["X-App"]);
        }
    }

    public string ConnectionString { get; } = connectionString;

    public string Layout => "_Layout";

    public string Language => "de";

    public TimeZoneInfo TimeZone => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default) => Task.FromResult<string?>("https://cloud.example.com");

    public Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default) => Task.FromResult(Accounts.GetValueOrDefault(id));

    public Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<long, CloudAccount>>(ids.Where(Accounts.ContainsKey).Distinct().ToDictionary(id => id, id => Accounts[id]));

    public Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default) => FindToShareWithAsync(signInName, ct);

    public Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default)
        => Task.FromResult(Accounts.Values.FirstOrDefault(a => a.IsActive && string.Equals(a.SignInName, typed.Trim(), StringComparison.OrdinalIgnoreCase)));

    public Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default) => Task.FromResult(Enabled);

    public string SwitchedOffText(string appId) => "Die App ist ausgeschaltet.";

    public Task<CloudStorage> OfAsync(long userId, CancellationToken ct = default) => Task.FromResult(new CloudStorage(0, Left, "Free"));

    public Task<string?> ProblemAsync(long userId, long bytes, CancellationToken ct = default) => Task.FromResult(Left is { } left && bytes > left ? "Dein Speicher ist voll." : null);

    public string DirectoryOf(string appId)
    {
        var folder = Path.Combine(dataDirectory, appId);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The guard of MatCloud in short: 401 without a device, 403 for a device of another app or while the app is off.</summary>
    public RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false)
    {
        var group = routes.MapGroup(string.Empty).AllowAnonymous();
        group.AddEndpointFilter(async (context, next) =>
            Current is not { DeviceId: not null } device ? Results.StatusCode(StatusCodes.Status401Unauthorized)
            : device.App != appId || !Enabled ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : await next(context));
        return group;
    }

    public Actor ActorOf(HttpContext http) => Current ?? throw new InvalidOperationException("no device");

    public CloudAccount Add(long id, string name)
    {
        var account = new CloudAccount(id, name.ToLowerInvariant() + "@example.com", name, false, true);
        Accounts[id] = account;
        return account;
    }

    /// <summary>MatCloud with the module installed, in memory: the host services, the module's services, its migrations, its pages and endpoints.</summary>
    public static async Task<(WebApplication App, FakeCloud Cloud)> StartAsync(string connection, string data)
    {
        ICloudModule module = new SaleModule();
        var accessor = new HttpContextAccessor();
        var cloud = new FakeCloud(connection, data, accessor);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", ApplicationName = typeof(FakeCloud).Assembly.GetName().Name });
        builder.WebHost.UseTestServer();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton<IHttpContextAccessor>(accessor);
        builder.Services.AddSingleton<ICloudAccounts>(cloud).AddSingleton<ICloudAppSwitch>(cloud).AddSingleton<IModuleShell>(cloud).AddSingleton<IModuleDatabase>(cloud)
            .AddSingleton<IModuleFiles>(cloud).AddSingleton<ICloudStorage>(cloud).AddSingleton<IDeviceRoutes>(cloud).AddSingleton(cloud);
        builder.Services.AddAuthentication("fake").AddScheme<AuthenticationSchemeOptions, FakeAuth>("fake", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddRazorPages(o =>
            {
                o.Conventions.AuthorizeFolder("/");
                module.ConfigurePages(o.Conventions);
            })
            .AddApplicationPart(typeof(FakeCloud).Assembly).AddApplicationPart(typeof(TapSaleWeb).Assembly).AddApplicationPart(typeof(SaleModule).Assembly).AddApplicationPart(typeof(MatUi.Razor.UiAssets).Assembly);
        module.AddServices(builder.Services);

        // the host's limits come after the module's services, as in MatCloud's Program
        builder.Services.AddRateLimiter(o => o.OnRejected = (_, _) => ValueTask.CompletedTask);
        var app = builder.Build();
        using (var scope = app.Services.CreateScope())
        {
            foreach (var type in module.DbContexts)
            {
                await ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Database.MigrateAsync();
            }
        }

        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapRazorPages();
        module.MapEndpoints(app);
        await app.StartAsync();
        return (app, cloud);
    }

    private sealed class FakeAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, FakeCloud cloud)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(cloud.Current is { DeviceId: null } actor
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture))], "fake")), "fake"))
                : AuthenticateResult.NoResult());
    }
}

/// <summary>Databases of their own on the server of <c>TAPSALE_TEST_DB</c>.</summary>
public static class TestDb
{
    public static string? Admin => Environment.GetEnvironmentVariable("TAPSALE_TEST_DB") is { Length: > 0 } v ? v : null;

    public static async Task<string> CreateAsync()
    {
        var database = "tapsale_m_" + Guid.NewGuid().ToString("N")[..12];
        await ExecuteAsync($"CREATE DATABASE \"{database}\"");
        return new NpgsqlConnectionStringBuilder(Admin!) { Database = database }.ConnectionString;
    }

    public static async Task DropAsync(string connection)
    {
        NpgsqlConnection.ClearAllPools();
        await ExecuteAsync($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(connection).Database}\" WITH (FORCE)");
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Admin!);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute() => Skip = TestDb.Admin is null ? "TAPSALE_TEST_DB is not set (needs a PostgreSQL server)." : null;
}
