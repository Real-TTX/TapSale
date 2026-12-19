using System.Globalization;
using Microsoft.AspNetCore.Html;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>The look of the installation as the layouts draw it.</summary>
public sealed record Appearance(string Look, string? Accent);

/// <summary>
/// How the installation looks for everybody (Administration → Appearance): one of MatUi's looks, and an accent of its own – the colours of the club. Held in memory by one
/// instance (<see cref="Current"/>), because every page asks for it. Light or dark and the colour scheme are each person's.
/// </summary>
public sealed class AppearanceService(IServiceScopeFactory scopes)
{
    public const string DefaultLook = "airy";

    public static readonly IReadOnlyList<string> Looks = ["airy", "depth", "standard"];

    private volatile Appearance? _current;

    public async Task<Appearance> GetAsync(CancellationToken ct = default)
    {
        if (_current is { } known)
        {
            return known;
        }

        using var scope = scopes.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SystemSettings.AsNoTracking().Where(s => s.Id == 1).Select(s => new { s.Look, s.AccentColor }).FirstOrDefaultAsync(ct);
        return _current = new Appearance(row is not null && Looks.Contains(row.Look) ? row.Look : DefaultLook, string.IsNullOrEmpty(row?.AccentColor) ? null : row.AccentColor);
    }

    /// <summary>Saves the look; null = done, else why the colour cannot be one.</summary>
    public async Task<FieldError?> SaveAsync(string look, string? accent, CancellationToken ct = default)
    {
        accent = string.IsNullOrWhiteSpace(accent) ? null : accent.Trim().ToUpperInvariant();
        if (accent is not null)
        {
            if (!Domain.Selling.Limits.IsColor(accent))
            {
                return new FieldError("AccentColor", Localization.Text.T("Api.Invalid.Color"));
            }

            // the buttons write white on it: WCAG AA
            if (Contrast(accent, "#FFFFFF") < 4.5)
            {
                return new FieldError("AccentColor", Localization.Text.T("Appearance.Accent.TooLight"));
            }
        }

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await SettingsStore.LoadAsync(db, ct);
        settings.Look = Looks.Contains(look) ? look : DefaultLook;
        settings.AccentColor = accent == Ui.Accent ? null : accent;
        await db.SaveChangesAsync(ct);
        _current = null;
        return null;
    }

    /// <summary>The attribute of &lt;html&gt; with the look; the flat one has none.</summary>
    public static IHtmlContent Attribute(Appearance appearance) => new HtmlString(appearance.Look == "standard" ? string.Empty : $"data-look=\"{appearance.Look}\"");

    /// <summary>The stylesheet with the accent of the installation (a file of its own: the policy of the pages allows no inline style); empty without one.</summary>
    public static string Stylesheet(Appearance appearance) => appearance.Accent is { } accent ? $":root, [data-app] {{ --mat-app-accent: {accent}; }}\n" : string.Empty;

    /// <summary>The contrast of two colours (WCAG): 1 … 21.</summary>
    public static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);

        static double Luminance(string colour)
        {
            double Part(int at)
            {
                var c = int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Part(1)) + (0.7152 * Part(3)) + (0.0722 * Part(5));
        }
    }
}
