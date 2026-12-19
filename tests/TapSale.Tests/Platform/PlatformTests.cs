using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatPlatform;
using TapSale.Platform;

namespace TapSale.Tests.Platform;

/// <summary>The platform contract of MatDesign docs/PLATFORM.md as TapSale answers it.</summary>
public sealed class PlatformTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private static string Sprite => Path.Combine(AppContext.BaseDirectory, "Fixtures", "MatUi", "matui-icons.svg");

    private HttpClient Api()
    {
        var client = factory.Browser();
        client.DefaultRequestHeaders.Add("X-Api-Key", TapSaleFactory.ApiKey);
        return client;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void The_definition_is_valid(string language)
    {
        var sprite = MatPlatformValidator.ReadSprite(Sprite);
        Assert.Empty(MatPlatformValidator.Validate(MatPlatformBuilder.Build(TapSalePlatform.Describe, language), sprite));
        Assert.Empty(MatPlatformValidator.Validate(MatPlatformBuilder.Build(o => TapSalePlatform.Describe(o, "https://kasse.example.com"), language), sprite));
        var definition = MatPlatformBuilder.Build(TapSalePlatform.Describe, language);
        Assert.Equal(("tapsale", "TapSale", "#167d6d", "/Sale"), (definition.App.Id, definition.App.Name, definition.App.Accent!.ToLowerInvariant(), definition.App.Home));
        Assert.True(File.Exists(Path.Combine(Repo.Root, "src", "TapSale", "wwwroot", definition.App.Icon!.TrimStart('/'))));
        Assert.All(definition.Contributes!.Widgets, w => Assert.Equal(MatAudience.Admin, w.Audience));
    }

    [DbFact]
    public async Task Health_and_definition_are_open_the_rest_needs_the_key()
    {
        var anybody = factory.Browser();
        var health = await (await anybody.GetAsync("/api/health")).AsAsync<JsonElement>();
        Assert.Equal(("ok", "tapsale"), (health.GetProperty("status").GetString(), health.GetProperty("app").GetString()));
        Assert.Equal(["database", "files"], health.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("name").GetString()));

        var text = await anybody.GetStringAsync("/api");
        Assert.Empty(MatPlatformValidator.Validate(text, MatPlatformValidator.ReadSprite(Sprite)));
        Assert.DoesNotContain(TapSaleFactory.ApiKey, text, StringComparison.Ordinal);
        Assert.DoesNotContain("tapsale_t_", text, StringComparison.Ordinal);

        foreach (var path in new[] { "/api/state", "/api/configure" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anybody.GetAsync(path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anybody.PostAsync("/api/actions/cleanUp", null)).StatusCode);

        // a token of an app is no key of the platform
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await factory.PersonAsync("Kim")).Http.GetAsync("/api/state")).StatusCode);
    }

    /// <summary>How much there is, never what was sold or for how much: whoever runs the server does not see the lists of others.</summary>
    [DbFact]
    public async Task The_state_counts_and_names_nothing()
    {
        var anna = await factory.PersonAsync("Anna");
        var list = await anna.ListAsync("Secret fair");
        await anna.OpenShiftAsync(list.Id);
        await anna.SellAsync(AppClient.Sale(list, quantity: 777));
        var text = await Api().GetStringAsync("/api/state");
        var values = JsonDocument.Parse(text).RootElement.GetProperty("values");
        foreach (var key in MatPlatformBuilder.Build(TapSalePlatform.Describe, "en").State.Select(s => s.Key))
        {
            Assert.True(values.GetProperty(key).TryGetProperty("value", out _), key);
        }

        Assert.True(values.GetProperty("lists").GetProperty("value").GetInt32() >= 1);
        Assert.True(values.GetProperty("sales7").GetProperty("value").GetInt32() >= 1);
        Assert.DoesNotContain("Secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("194250", text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_settings_are_checked_and_saved()
    {
        var api = Api();
        Assert.False((await api.PutAsJsonAsync("/api/configure", new { values = new { publicUrl = "nonsense" } })).IsSuccessStatusCode);
        Assert.True((await api.PutAsJsonAsync("/api/configure", new { values = new { registrationOpen = true, publicUrl = "https://kasse.example.com/" } })).IsSuccessStatusCode);
        Assert.Contains("<form class=\"mat-form\"", await factory.Browser().GetStringAsync("/Account/Register"), StringComparison.Ordinal);
        Assert.True((await api.PutAsJsonAsync("/api/configure", new { values = new { registrationOpen = false, publicUrl = "" } })).IsSuccessStatusCode);
        Assert.True((await api.PostAsync("/api/actions/cleanUp", null)).IsSuccessStatusCode);
    }
}
