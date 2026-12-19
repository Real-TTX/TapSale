using System.Globalization;
using System.Reflection;
using System.Threading.RateLimiting;
using MatPlatform;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using TapSale;
using TapSale.Api;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Platform;
using TapSale.Services;
using TapSale.Services.Accounts;
using TapSale.Services.Apps;
using TapSale.Services.Auth;
using TapSale.Services.Takeover;
using TapSale.Shell;

if (args.Contains("--healthcheck"))
{
    return await HealthCheck.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

// ---- the database (PostgreSQL): the connection string of appsettings.json fits the compose files, no variable is needed ----
var connection = StandaloneSaleHost.ConnectionOf(builder.Configuration);
builder.Services.AddDbContext<AppDbContext>(o => AppDbContext.Use(o, connection));

// The keys that protect the cookie are in the volume: a session survives a restart of the container.
var dataDir = StandaloneSaleHost.DataDirectoryOf(builder.Configuration);
var keys = Path.Combine(dataDir, "keys");
Directory.CreateDirectory(keys);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys)).SetApplicationName("TapSale");

builder.Services.AddMemoryCache();
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "RequestVerificationToken";
    o.Cookie.Name = "tapsale.antiforgery";
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Assets>();
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<AppearanceService>();
TextCatalog.AddAssembly(typeof(Program).Assembly);
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<ExternalSignInService>();
builder.Services.AddScoped<AccountDataService>();
builder.Services.AddScoped<Profiles>();
builder.Services.AddScoped<UserAdmin>();
builder.Services.AddScoped<AppDeviceService>();
builder.Services.AddScoped<InstanceService>();
builder.Services.AddScoped<TakeoverService>();
builder.Services.AddHostedService<MaintenanceService>();

// The product (TapSale.Web, MatDesign docs/PRODUCT-MODULES.md): lists, sales, shifts, reports, the till, the API for apps; this shell is its host (ISaleHost), at the root.
builder.Services.AddTapSaleWeb();
builder.Services.AddScoped<ISaleHost, StandaloneSaleHost>();

// The Mat platform contract (MatDesign docs/PLATFORM.md, contract 2): /api, /api/health, /api/state, /api/configure, /api/actions with MAT_API_KEY or a token of
// MatIdentity. The package MatPlatform (a copy in MatPlatform/) serves the endpoints; TapSalePlatform describes TapSale and supplies the values through the services.
// MAT_PUBLIC_URL fixes the public address.
var publicUrl = MatPlatformSettings.From(builder.Configuration, TapSalePlatform.AppId).AppPublicUrl;
var platform = builder.AddMatPlatform<TapSalePlatform>(o => TapSalePlatform.Describe(o, publicUrl), o =>
{
    o.DefaultLanguage = Languages.Default;
    o.DataDirectory = dataDir;
    o.ConnectionsAccess = http => Task.FromResult(http.User.IsInRole(nameof(UserRole.Admin)));
});

// The interface speaks English and German (TapSale.Localization); every localizer reads the one catalog of JSON texts.
builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory, CatalogLocalizerFactory>();
builder.Services.AddSingleton(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>), typeof(CatalogLocalizer<>));
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, Languages.UiCulture(Languages.Default));
    options.SupportedCultures = [CultureInfo.InvariantCulture];
    options.SupportedUICultures = [.. Languages.Codes.Select(Languages.UiCulture)];
    options.RequestCultureProviders = [new AccountLanguageProvider(), new AcceptLanguageHeaderRequestCultureProvider()];
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "tapsale.session";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Cookie.IsEssential = true;
        o.ExpireTimeSpan = TimeSpan.FromDays(400);
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Error?code=403";
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = SessionService.ValidateAsync;
        o.Events.OnRedirectToLogin = context =>
        {
            // a script or an API call gets a status, not the sign-in page
            if (context.Request.Path.StartsWithSegments("/api") || context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new { error = "unauthorized", message = Text.T("Apps.Api.SignedOut") }, statusCode: StatusCodes.Status401Unauthorized).ExecuteAsync(context.HttpContext);
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    })

    // The API for apps: the token of a device (device/start, /Account/Apps/Link), never the cookie.
    .AddScheme<AuthenticationSchemeOptions, AppTokenHandler>(AppTokenHandler.SchemeName, null)

    // Sign-in through MatIdentity, only when MATIDENTITY_AUTHORITY is set (nothing changes without it); with it also the back-channel logout.
    .AddMatIdentitySignIn<TapSaleIdentityUsers>(platform, o =>
    {
        o.CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/Login?local=1&denied=1";
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(nameof(UserRole.Admin)));
    options.AddPolicy(AppTokenHandler.Policy, policy => policy.AddAuthenticationSchemes(AppTokenHandler.SchemeName).RequireAuthenticatedUser());
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AllowAnonymousToPage("/Index");
    options.Conventions.AllowAnonymousToPage("/Error");
    options.Conventions.AllowAnonymousToPage("/Account/Login");
    options.Conventions.AllowAnonymousToPage("/Account/Register");
    options.Conventions.AuthorizeFolder("/Admin", "AdminOnly");
}).AddMvcOptions(o =>
{
    o.ModelBinderProviders.Insert(0, new EmptyStringBinderProvider());
    o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
});

// The sign-in form: so many attempts a minute per address (10 unless SignIn:PerMinute says otherwise); an account locks itself after eight failures besides.
var signIns = Math.Max(1, builder.Configuration.GetValue("SignIn:PerMinute", 10));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("signin", http => HttpMethods.IsPost(http.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = signIns, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
        : RateLimitPartition.GetNoLimiter("read"));
    o.AddTapSaleRateLimits();
    DeviceSignInApi.AddRateLimit(o);
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // behind a reverse proxy (Caddy, nginx, Traefik) the address and the scheme of the visitor are in the headers
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

await Database.MigrateWithRetryAsync(app);
await app.Services.MigrateTapSaleAsync();
await Database.TakeOverAsync(app);
await Database.SeedAdminAsync(app);

app.UseForwardedHeaders();
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Error");
}

app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
app.UseMiddleware<SecurityHeaders>();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
        // files are versioned with ?v= (asp-append-version): they can be kept for a long time; without it the browser asks again
        ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Query.ContainsKey("v") ? "public,max-age=31536000,immutable" : "no-cache",
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseRequestLocalization();
app.UseAuthorization();

// The language switch (EN / DE): the cookie for the pages without an account, and the account of a signed-in person.
app.MapPost("/language", async (HttpContext http, CurrentUser me, AppDbContext db, IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(http);
    var form = await http.Request.ReadFormAsync();
    var code = Languages.Normalize(form["language"].ToString());
    Languages.SetCookie(http.Response, code, http.Request.IsHttps);
    if (me.Id is { } id)
    {
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, code));
        SessionService.Invalidate();
    }

    var back = form["returnUrl"].ToString();
    return Results.LocalRedirect(back.StartsWith('/') && !back.StartsWith("//", StringComparison.Ordinal) && !back.StartsWith("/\\", StringComparison.Ordinal) ? back : "/");
}).AllowAnonymous().DisableAntiforgery();

app.MapGet("/health", async (InstanceService instance) => await instance.CanConnectAsync() ? Results.Ok("ok") : Results.StatusCode(503)).AllowAnonymous();

// The accent of the installation (Administration → Appearance), a stylesheet of its own: the policy of the pages allows no inline style.
app.MapGet("/appearance.css", async (HttpContext http, AppearanceService appearance) =>
{
    http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public,max-age=31536000,immutable" : "no-cache";
    return Results.Text(AppearanceService.Stylesheet(await appearance.GetAsync()), "text/css", System.Text.Encoding.UTF8);
}).AllowAnonymous();

// The till of before registered its worker here: the same script takes its place, so a browser that still has the old one gets the new till.
app.MapGet("/service-worker.js", (HttpContext http, SaleOptions where) => TillApi.Worker(http, where)).AllowAnonymous();

app.MapTapSaleWeb();
var apps = app.TapSaleAppsGroup();
apps.MapDeviceSignIn();
apps.MapTapSaleAppsApi(group => group.RequireAuthorization(AppTokenHandler.Policy));
app.MapMatPlatform();
app.MapRazorPages();

app.Run();
return 0;

/// <summary>The build: <c>1.0.42-20261219</c> (release), <c>nightly-42-20261219</c> (development) or <c>local-20261219</c>.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "local";
}

public partial class Program;
