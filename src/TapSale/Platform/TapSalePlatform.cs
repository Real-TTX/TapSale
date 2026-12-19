using System.Text.Json;
using MatPlatform;
using TapSale.Services;

namespace TapSale.Platform;

/// <summary>
/// TapSale as an app of the platform contract (MatDesign docs/PLATFORM.md, contract 2) on the shared package MatPlatform (the folder <c>MatPlatform/</c>, a copy): how a
/// consumer such as Mattiverse shows TapSale (<see cref="Describe(MatPlatformBuilder, string)"/>: tiles, the two settings, buttons), what it consumes (the sign-in through
/// MatIdentity, set by its variables), what it adds to a shell (the launcher with quick actions, two widgets for administrators), its values and what its buttons do. The
/// numbers say how much there is, never what was sold or for how much: an administrator does not see the lists of others.
/// </summary>
public sealed class TapSalePlatform(InstanceService instance, MatPlatformSettings settings, ILogger<TapSalePlatform> log)
    : IMatPlatformState, IMatPlatformConfiguration, IMatPlatformActions, IMatPlatformHealth
{
    /// <summary>The id of TapSale in the platform (and the default client id at MatIdentity).</summary>
    public const string AppId = "tapsale";

    public static void Describe(MatPlatformBuilder o) => Describe(o, null);

    /// <summary>
    /// The MatApiDefinition of TapSale (<c>GET /api</c>); <c>auth</c> and <c>endpoints</c> are set by MatPlatform. <paramref name="publicUrl"/> is the value of
    /// <c>MAT_PUBLIC_URL</c>: while it is set, the field <c>publicUrl</c> is fixed.
    /// </summary>
    public static void Describe(MatPlatformBuilder o, string? publicUrl)
    {
        var T = o.T;
        const string mark = "/img/logo/tapsale-mark.svg";

        o.App(AppId, "TapSale", T("Die Kasse für Vereine und Feste, auch ohne Netz", "The till for clubs and events, also without a network"), AppInfo.Version, mark, Ui.Accent, "/Sale");

        o.Consumes(MatCapabilities.IdentityOidc, optional: true);

        o.Launcher("till", "TapSale", mark, "/Sale");
        o.QuickAction("till", T("Verkaufen", "Sell"), "calculator", url: "/Sale");
        o.QuickAction("till", T("Kassenschicht", "Cash shift"), "clock", url: "/Sale/Shift");
        o.QuickAction("till", T("Historie", "History"), "list", url: "/History");
        o.QuickAction("till", T("Auswertung", "Report"), "bar-chart", url: "/Reports");
        o.Widget(new MatWidget("sales", T("Verkäufe in 7 Tagen", "Sales in 7 days"), MatWidgetKinds.Stat)
        {
            Items = ["sales7"], Icon = "calculator", Url = "/Admin/System", Audience = MatAudience.Admin,
        });
        o.Widget(new MatWidget("users", T("Aktive Benutzer", "Active users"), MatWidgetKinds.Stat)
        {
            Items = ["users"], Icon = "users", Url = "/Admin/Users", Audience = MatAudience.Admin,
        });

        o.Page("overview", T("Übersicht", "Overview"), "dashboard",
            MatSection.Tiles("users", "lists", "products", "sales7", "openShifts", "apps", "registration", "lastSale"),
            MatSection.Actions("openApp", "openUsers", "openConnections", "openSystem", "cleanUp"));
        o.Page("settings", T("Einstellungen", "Settings"), "settings", MatSection.Form(T("Allgemein", "General"), "registrationOpen", "publicUrl"));

        o.Tile("users", T("Aktive Benutzer", "Active users"), icon: "users");
        o.Tile("lists", T("Verkaufslisten", "Sale lists"), icon: "list");
        o.Tile("products", T("Produkte", "Products"), icon: "tag");
        o.Tile("sales7", T("Verkäufe in 7 Tagen", "Sales in 7 days"), icon: "calculator");
        o.Tile("openShifts", T("Offene Schichten", "Open shifts"), icon: "clock");
        o.Tile("apps", T("Verbundene Apps", "Connected apps"), icon: "smartphone");
        o.Tile("registration", T("Registrierung", "Sign-up"), "status", icon: "user");
        o.Tile("lastSale", T("Letzter Verkauf", "Last sale"), "time", icon: "activity");

        o.Field(new MatField("registrationOpen", T("Registrierung offen", "Open sign-up"), "bool")
        {
            Hint = T("Aus: nur Administratoren legen Konten an.", "Off: only administrators create accounts."),
        });
        var address = new MatField("publicUrl", T("Öffentliche Adresse", "Public address"), "url")
        {
            Max = 300,
            Placeholder = "https://kasse.example.com",
            Hint = T("Für die Anmeldung der Apps; leer: die Adresse des Aufrufs.", "For the sign-in of the apps; empty: the address of the request."),
        };
        o.Field(publicUrl is null ? address : address with
        {
            Fixed = true,
            Hint = T("Festgelegt durch MAT_PUBLIC_URL (Mattiverse); hier lässt sie sich nicht ändern.", "Set by MAT_PUBLIC_URL (Mattiverse); it cannot be changed here."),
        });

        o.LinkAction("openApp", T("Öffnen", "Open"), "external", "/Sale");
        o.LinkAction("openUsers", T("Benutzer", "Users"), "users", "/Admin/Users");
        o.LinkAction("openConnections", T("Verbindungen", "Connections"), "plug", "/Admin/Connections");
        o.LinkAction("openSystem", T("System", "System"), "settings", "/Admin/System");
        o.PostAction("cleanUp", T("Aufräumen", "Clean up"), "broom",
            T("Beendete Sitzungen und abgelaufene Anmeldungen von Geräten jetzt entfernen?", "Remove ended sessions and expired sign-ins of devices now?"));

        o.Role("admin", T("Administrator", "Administrator"));
        o.Role("user", T("Benutzer", "User"));
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
    {
        if (!await instance.CanConnectAsync(ct))
        {
            return [new MatHealthCheck("database", "down", call.T("Die Datenbank ist nicht erreichbar.", "The database cannot be reached."))];
        }

        var checks = new List<MatHealthCheck>
        {
            new("database", "ok"),
            instance.CanWriteFiles() ? new("files", "ok") : new("files", "down", call.T("Der Datenordner ist nicht beschreibbar.", "The data folder cannot be written.")),
        };
        if (await instance.AnyUserAsync() && (await instance.SnapshotAsync(ct)).Admins == 0)
        {
            checks.Add(new MatHealthCheck("administrators", "degraded", call.T("Kein aktiver Administrator.", "No active administrator.")));
        }

        return checks;
    }

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        var s = await instance.SnapshotAsync(ct);
        var (open, _) = await instance.SettingsAsync();
        return new Dictionary<string, MatStateValue>
        {
            ["users"] = new(s.Users),
            ["lists"] = new(s.Lists),
            ["products"] = new(s.Products),
            ["sales7"] = new(s.SalesLast7Days),
            ["openShifts"] = new(s.OpenShifts),
            ["apps"] = new(s.Apps),
            ["registration"] = open ? new MatStateValue("info", Text: call.T("Offen", "Open")) : new MatStateValue("ok", Text: call.T("Geschlossen", "Closed")),
            ["lastSale"] = new(s.LastSaleUtc is { } last ? new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null),
        };
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetConfigurationAsync(MatPlatformCall call, CancellationToken ct)
    {
        var (open, url) = await instance.SettingsAsync();
        return new Dictionary<string, object?> { ["registrationOpen"] = open, ["publicUrl"] = url ?? string.Empty };
    }

    /// <summary>The values are checked against the definition already (MatPlatform); the address is checked once more like on the page System.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ConfigureAsync(IReadOnlyDictionary<string, JsonElement> values, MatPlatformCall call, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        bool? open = null;
        string? url = null;
        foreach (var (key, value) in values)
        {
            switch (key)
            {
                case "registrationOpen" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    open = value.GetBoolean();
                    break;
                case "publicUrl" when settings.AppPublicUrl is not null:
                    errors[key] = call.T("Festgelegt durch MAT_PUBLIC_URL.", "Set by MAT_PUBLIC_URL.");
                    break;
                case "publicUrl" when value.ValueKind is JsonValueKind.String:
                    url = value.GetString()!;
                    break;
                case "publicUrl" when value.ValueKind is JsonValueKind.Null:
                    url = string.Empty;
                    break;
                default:
                    errors[key] = call.T("Dieser Wert passt nicht.", "This value does not fit.");
                    break;
            }
        }

        if (InstanceService.NormalizePublicUrl(url) is { } normalized && !InstanceService.IsPublicUrl(normalized))
        {
            errors["publicUrl"] = call.T("Eine vollständige Adresse mit http:// oder https://.", "A complete address with http:// or https://.");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        await instance.SaveSettingsAsync(open, url);
        log.LogInformation("Settings changed through the platform API by {Caller}: {Keys}", call.Caller, string.Join(", ", values.Keys));
        return errors;
    }

    public async Task<MatActionResult?> RunActionAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        if (id != "cleanUp")
        {
            return null;
        }

        var result = await instance.CleanUpAsync(ct);
        log.LogInformation("Clean-up through the platform API by {Caller}: {Sessions} sessions, {Codes} sign-ins of devices, {Files} files", call.Caller, result.Sessions, result.Codes, result.Files);
        return new MatActionResult(true, call.T(
            $"Aufgeräumt: {result.Sessions} Sitzungen, {result.Codes} Anmeldungen von Geräten, {result.Files} Dateien.",
            $"Cleaned up: {result.Sessions} sessions, {result.Codes} sign-ins of devices, {result.Files} files."));
    }
}
