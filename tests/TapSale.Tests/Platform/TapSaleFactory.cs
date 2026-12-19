using System.Net.Http.Headers;
using System.Security.Cryptography;
using MatPlatform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TapSale.Data;
using TapSale.Services;
using TapSale.Services.Apps;

// The factories hand their settings to Program through environment variables (Program reads them before the host is built), so the test classes run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TapSale.Tests.Platform;

/// <summary>
/// The whole app in memory on a database of its own on the server of <c>TAPSALE_TEST_DB</c> (the app creates and migrates it at the start, the factory drops it) and an
/// empty data folder, with the first account, the administrator. The background housekeeping stays off.
/// </summary>
public class TapSaleFactory : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-key-0123456789";
    public const string AdminEmail = "admin@example.com";
    public const string Password = "Start12345";

    private readonly string _database = "tapsale_t_" + Guid.NewGuid().ToString("N")[..12];
    private readonly bool _withAdmin;

    public TapSaleFactory()
        : this(withAdmin: true)
    {
    }

    protected TapSaleFactory(bool withAdmin, string? adminPassword = null, string? publicUrl = null, string? authority = null, int? signInsPerMinute = 10000, string environment = "Development")
    {
        _withAdmin = withAdmin;
        EnvironmentName = environment;
        Directory.CreateDirectory(DataFolder);
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", TestServer.ConnectionOf(_database));
        Environment.SetEnvironmentVariable("DataDirectory", DataFolder);
        Environment.SetEnvironmentVariable("SignIn__PerMinute", signInsPerMinute?.ToString());
        Environment.SetEnvironmentVariable(Database.AdminPasswordVariable, adminPassword);
        Environment.SetEnvironmentVariable(MatPlatformSettings.ApiKeyVariable, ApiKey);
        Environment.SetEnvironmentVariable(MatPlatformSettings.AuthorityVariable, authority);
        Environment.SetEnvironmentVariable(MatPlatformSettings.PublicUrlVariable, publicUrl);
    }

    private string EnvironmentName { get; }

    public string DataFolder { get; } = Path.Combine(Path.GetTempPath(), "tapsale-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.ConfigureTestServices(services =>
        {
            foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                services.Remove(worker);
            }
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        if (_withAdmin)
        {
            using var scope = host.Services.CreateScope();
            var (user, error) = scope.ServiceProvider.GetRequiredService<AccountService>().RegisterAsync(AdminEmail, "Administrator", Password).GetAwaiter().GetResult();
            Assert.True(user is not null, error?.Message);
        }

        return host;
    }

    /// <summary>Runs something with the services of a request.</summary>
    public async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    /// <summary>A person with an account and an app that is signed in as them.</summary>
    public async Task<AppClient> PersonAsync(string name, UserRole role = UserRole.User, string client = "tapsale", string? device = null)
    {
        var (id, token) = await WithAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var email = name.ToLowerInvariant() + "@example.com";
            var user = db.Users.FirstOrDefault(u => u.Email == email);
            if (user is null)
            {
                (user, var error) = await services.GetRequiredService<AccountService>().CreateAsync(email, name, Password, role);
                Assert.True(user is not null, error?.Message);
                user.Language = "en";
                await db.SaveChangesAsync();
            }

            var secret = AppDeviceService.TokenPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
            db.AppDevices.Add(new AppDevice { UserId = user.Id, Client = client, DeviceName = device ?? name + "-PC", TokenHash = AppDeviceService.Hash(secret) });
            await db.SaveChangesAsync();
            return (user.Id, secret);
        });
        var http = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new AppClient(http, id, name);
    }

    /// <summary>A browser without a sign-in (cookies are kept, no redirects followed).</summary>
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>A browser that is signed in.</summary>
    public async Task<HttpClient> SignedInAsync(string email = AdminEmail, string password = Password)
    {
        var browser = Browser();
        var answer = await browser.SubmitAsync("/Account/Login?local=1", new() { ["Email"] = email, ["Password"] = password, ["Remember"] = "true" });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, answer.StatusCode);
        return browser;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        NpgsqlConnection.ClearAllPools();
        TestServer.Drop(_database);
        try
        {
            Directory.Delete(DataFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file may still be open; the temp folder is cleaned by the system
        }
    }
}

/// <summary>A server nobody has set up yet.</summary>
public sealed class FreshFactory() : TapSaleFactory(withAdmin: false);

/// <summary>Tests that start the app need PostgreSQL: <c>TAPSALE_TEST_DB</c> is an administrator connection string. Without it they are skipped.</summary>
public static class TestServer
{
    public const string Variable = "TAPSALE_TEST_DB";

    public static string? Admin => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } value ? value : null;

    public static string? ConnectionOf(string database) => Admin is { } admin ? new NpgsqlConnectionStringBuilder(admin) { Database = database }.ConnectionString : null;

    public static void Drop(string database)
    {
        if (Admin is not { } admin)
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(admin);
            connection.Open();
            using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
            command.ExecuteNonQuery();
        }
        catch (NpgsqlException)
        {
            // the server is gone already
        }
    }
}

/// <summary>A test that needs PostgreSQL (<see cref="TestServer"/>); skipped without it.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute() => Skip = TestServer.Admin is null ? TestServer.Variable + " is not set (needs a PostgreSQL server)." : null;
}

/// <summary>A theory that needs PostgreSQL (<see cref="TestServer"/>); skipped without it.</summary>
public sealed class DbTheoryAttribute : TheoryAttribute
{
    public DbTheoryAttribute() => Skip = TestServer.Admin is null ? TestServer.Variable + " is not set (needs a PostgreSQL server)." : null;
}

/// <summary>Where the repository is, for the files the tests read.</summary>
public static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "TapSale.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("TapSale.slnx not found.");
    }
}
