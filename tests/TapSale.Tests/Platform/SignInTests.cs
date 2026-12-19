using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;
using TapSale.Services.Apps;
using TapSale.Services;
using TapSale.Services.Auth;

namespace TapSale.Tests.Platform;

/// <summary>How a device gets its token (docs/APP-API.md "Device sign-in") and how it loses it.</summary>
public sealed class DeviceSignInTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private const string Api = "/api/apps/v1/";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private async Task<JsonElement> StartAsync(string client = "tapsale-ios", string device = "Annas iPhone")
    {
        var answer = await factory.Browser().PostAsync(Api + "device/start", Json(JsonSerializer.Serialize(new { client, deviceName = device })));
        return await answer.AsAsync<JsonElement>();
    }

    private Task<HttpResponseMessage> PollAsync(JsonElement start) => factory.Browser().PostAsync(Api + "device/poll", Json(JsonSerializer.Serialize(new { deviceCode = start.GetProperty("deviceCode").GetString() })));

    private static async Task DecideAsync(HttpClient browser, JsonElement start, string handler)
        => Assert.Equal(HttpStatusCode.Redirect, (await browser.SubmitAsync("/Account/Apps/Link?code=" + start.GetProperty("userCode").GetString(), [], handler)).StatusCode);

    [DbFact]
    public async Task A_device_waits_is_allowed_and_gets_its_token_once()
    {
        var start = await StartAsync();
        var code = start.GetProperty("userCode").GetString()!;
        Assert.Matches("^[A-Z]{4}-[0-9]{4}$", code);
        Assert.Equal((3, 600), (start.GetProperty("interval").GetInt32(), start.GetProperty("expiresIn").GetInt32()));
        Assert.EndsWith("/Account/Apps/Link?code=" + code, start.GetProperty("verificationUrl").GetString(), StringComparison.Ordinal);
        await (await PollAsync(start)).IsAsync(428, "authorization_pending");

        using var browser = await factory.SignedInAsync();
        var page = WebUtility.HtmlDecode(await browser.GetStringAsync("/Account/Apps/Link?code=" + code.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant()));
        Assert.Contains("Annas iPhone", page, StringComparison.Ordinal);
        await DecideAsync(browser, start, "Allow");

        var answer = await (await PollAsync(start)).AsAsync<JsonElement>();
        var token = answer.GetProperty("token").GetString()!;
        Assert.StartsWith("tps_", token, StringComparison.Ordinal);
        Assert.Equal("Administrator", answer.GetProperty("accountName").GetString());
        await (await PollAsync(start)).IsAsync(400, "expired_token");

        // only its hash is kept
        Assert.True(await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().AppDevices.AnyAsync(d => d.TokenHash == AppDeviceService.Hash(token))));
        Assert.Contains("Annas iPhone", WebUtility.HtmlDecode(await browser.GetStringAsync("/Account/Apps")), StringComparison.Ordinal);

        // and signing out on the device ends it
        using var device = factory.Browser();
        device.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await device.GetAsync(Api + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await device.PostAsync(Api + "device/logout", null)).StatusCode);
        await (await device.GetAsync(Api + "me")).IsAsync(401, "unauthorized");
    }

    [DbFact]
    public async Task A_code_that_is_denied_expired_or_unknown_gives_no_token()
    {
        using var browser = await factory.SignedInAsync();
        var denied = await StartAsync(device: "Denied");
        await DecideAsync(browser, denied, "Deny");
        await (await PollAsync(denied)).IsAsync(400, "access_denied");

        var late = await StartAsync(device: "Late");
        var code = late.GetProperty("userCode").GetString();
        await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().AppDeviceCodes.Where(c => c.UserCode == code).ExecuteUpdateAsync(x => x.SetProperty(c => c.ExpiresDate, DateTime.UtcNow.AddSeconds(-1))));
        await (await PollAsync(late)).IsAsync(400, "expired_token");
        Assert.DoesNotContain("handler=Allow", await browser.GetStringAsync("/Account/Apps/Link?code=" + code), StringComparison.Ordinal);

        await (await factory.Browser().PostAsync(Api + "device/poll", Json("""{"deviceCode":"nothing"}"""))).IsAsync(400, "expired_token");
        await (await factory.Browser().PostAsync(Api + "device/start", Json("{"))).IsAsync(400, "invalid_body");
        Assert.Equal(HttpStatusCode.Redirect, (await factory.Browser().GetAsync("/Account/Apps/Link?code=" + code)).StatusCode);
    }

    [DbFact]
    public async Task Disconnecting_on_the_page_ends_a_device_of_the_person_only()
    {
        var anna = await factory.PersonAsync("Anna" + Guid.NewGuid().ToString("N")[..6]);
        var ben = await factory.PersonAsync("Ben" + Guid.NewGuid().ToString("N")[..6]);
        var ids = await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().AppDevices.Where(d => d.UserId == anna.PersonId || d.UserId == ben.PersonId).ToDictionaryAsync(d => d.UserId, d => d.Id));
        using var browser = await factory.SignedInAsync(anna.Email);
        var form = PageForm.Read(await browser.GetStringAsync("/Account/Apps"), "handler=Disconnect");
        await browser.PostAsync($"/Account/Apps?handler=Disconnect&id={ids[ben.PersonId]}", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync("me")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.PostAsync($"/Account/Apps?handler=Disconnect&id={ids[anna.PersonId]}", new FormUrlEncodedContent(form))).StatusCode);
        await (await anna.GetAsync("me")).IsAsync(401, "unauthorized");
    }
}

/// <summary>With <c>MATIDENTITY_AUTHORITY</c>: straight on to MatIdentity, the local form stays a way in.</summary>
public sealed class IdentityFactory() : TapSaleFactory(withAdmin: true, authority: Authority)
{
    public const string Authority = "http://identity.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.PostConfigureAll<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(o =>
        {
            // MatIdentity as it describes itself, without a server
            o.Configuration = new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration { Issuer = Authority, AuthorizationEndpoint = Authority + "/connect/authorize", TokenEndpoint = Authority + "/connect/token" };
            o.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>(o.Configuration);
        }));
    }
}

public sealed class IdentitySignInTests(IdentityFactory factory) : IClassFixture<IdentityFactory>
{
    private Task<ExternalSignInResult> SignInAsync(string subject, string? email, string? role = null)
        => factory.WithAsync(s => s.GetRequiredService<ExternalSignInService>().SignInExternalAsync(new ExternalIdentity(subject, email, "Somebody", null, role)));

    [DbFact]
    public async Task The_sign_in_goes_to_MatIdentity_and_the_local_form_stays()
    {
        var answer = await factory.Browser().GetAsync("/Account/Login?returnUrl=%2FHistory");
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        var target = answer.Headers.Location!.OriginalString;
        Assert.StartsWith(IdentityFactory.Authority + "/connect/authorize", target, StringComparison.Ordinal);
        Assert.Contains("client_id=tapsale", target, StringComparison.Ordinal);
        Assert.Contains("code_challenge_method=S256", target, StringComparison.Ordinal);
        using var local = await factory.SignedInAsync();
        Assert.Equal(HttpStatusCode.OK, (await local.GetAsync("/Sale")).StatusCode);
    }

    /// <summary>An address that has an account here already is not taken over by whoever MatIdentity calls so: the person proves it with the password once.</summary>
    [DbFact]
    public async Task An_account_is_linked_by_its_password_not_by_its_address()
    {
        var found = await SignInAsync("sub-admin", TapSaleFactory.AdminEmail, "user");
        Assert.Null(found.User);
        Assert.NotNull(found.LinkUserId);
        var linked = await factory.WithAsync(s => s.GetRequiredService<ExternalSignInService>().LinkExternalAsync(found.LinkUserId!.Value, new ExternalIdentity("sub-admin", TapSaleFactory.AdminEmail, "Admin", null, "user")));
        Assert.NotNull(linked.User);
        var again = await SignInAsync("sub-admin", "another@example.com", "user");
        Assert.Equal(linked.User!.Id, again.User!.Id);
        Assert.Equal(UserRole.Admin, again.User.Role); // never the last administrator

        var newcomer = await SignInAsync("sub-new", "new@example.com");
        Assert.Equal((UserRole.User, "new@example.com"), (newcomer.User!.Role, newcomer.User.Email));
        Assert.Equal(UserRole.Admin, (await SignInAsync("sub-new", "new@example.com", "admin")).User!.Role);
        Assert.Equal(UserRole.User, (await SignInAsync("sub-new", "new@example.com", "user")).User!.Role);
    }
}

/// <summary>A headless install (<c>TAPSALE_ADMIN_PASSWORD</c>, as Mattiverse sets it).</summary>
public sealed class HeadlessFactory() : TapSaleFactory(withAdmin: false, adminPassword: "Generated-12345");

public sealed class HeadlessTests(HeadlessFactory factory) : IClassFixture<HeadlessFactory>
{
    [DbFact]
    public async Task The_administrator_is_there_without_a_setup()
    {
        using var browser = await factory.SignedInAsync(Database.SeededAdminEmail, "Generated-12345");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Admin/Users")).StatusCode);
    }
}
