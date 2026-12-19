using System.Text.RegularExpressions;
using TapSale.Localization;
using TapSale.Tests.Platform;

namespace TapSale.Tests.Rules;

/// <summary>The catalogue of the texts: complete in English and German, one place per key, every key the code asks for is there, and none nobody asks for.</summary>
public sealed partial class TextCatalogTests
{
    private static readonly HashSet<string> Areas = AllAreas();

    /// <summary>The texts of the product and of the standalone server, whether a test started the app before or not.</summary>
    private static HashSet<string> AllAreas()
    {
        TextCatalog.AddAssembly(typeof(Program).Assembly);
        return [.. TextCatalog.Files().Select(f => f.Key.Split('.')[0])];
    }

    [Fact]
    public void Every_key_has_english_and_german_and_lives_in_one_file()
    {
        Assert.Empty(TextCatalog.Files().Where(f => Languages.Codes.Any(code => !f.Texts.TryGetValue(code, out var text) || string.IsNullOrWhiteSpace(text))).Select(f => $"{f.File}: {f.Key}"));
        Assert.Empty(TextCatalog.Files().GroupBy(f => f.Key).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Fact]
    public void Placeholders_are_the_same_in_both_languages()
        => Assert.Empty(TextCatalog.Files().Where(f => Placeholders(f.Texts["en"]) != Placeholders(f.Texts["de"])).Select(f => f.Key));

    [Fact]
    public void Every_key_of_the_code_is_in_the_catalogue()
        => Assert.DoesNotContain(KeysOf("TapSale", "TapSale.Web"), k => !k.EndsWith('.') && !TextCatalog.Entries.ContainsKey(k));

    /// <summary>The product brings its own texts: a host such as MatCloud has none of the shell's.</summary>
    [Fact]
    public void Every_key_of_the_product_is_in_the_products_own_catalogue()
    {
        var own = TextCatalog.Files().Where(f => f.File.StartsWith("TapSale.Web:", StringComparison.Ordinal)).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(own);
        Assert.DoesNotContain(KeysOf("TapSale.Web"), k => !k.EndsWith('.') && !own.Contains(k));
    }

    /// <summary>A text nobody asks for is left over from something that is gone. Keys that end at run time ("Members.Role." + role) count for all that begin so.</summary>
    [Fact]
    public void Every_text_is_used()
    {
        var used = KeysOf("TapSale", "TapSale.Web");
        var beginnings = used.Where(k => k.EndsWith('.')).ToList();
        Assert.Empty(TextCatalog.Entries.Keys.Where(k => !used.Contains(k) && !beginnings.Any(b => k.StartsWith(b, StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData("Members.Role.Owner")]
    [InlineData("Products.Kind.DepositReturn")]
    [InlineData("Lists.Display.Drilldown")]
    [InlineData("Reports.DepositOut")]
    [InlineData("Help.Offline.4")]
    public void Keys_built_at_run_time_exist(string key) => Assert.True(TextCatalog.Entries.ContainsKey(key), key);

    [Fact]
    public void The_language_changes_the_text()
    {
        Assert.Equal("Cash shift", Languages.In("en", () => Text.T("Shifts.One")));
        Assert.Equal("Kassenschicht", Languages.In("de", () => Text.T("Shifts.One")));
    }

    private static SortedSet<string> KeysOf(params string[] projects)
    {
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in projects.SelectMany(p => ArchitectureTests.SourceFiles(Path.Combine(Repo.Root, "src", p), ".cs", ".cshtml", ".js")))
        {
            foreach (Match m in KeyRegex().Matches(string.Join('\n', File.ReadLines(file).Where(line => !line.TrimStart().StartsWith("///", StringComparison.Ordinal)))))
            {
                var key = m.Groups["key"].Value;
                if (Areas.Contains(key.Split('.')[0]))
                {
                    // what is filled in at run time: L[$"Help.{key}.Title"]
                    used.Add(key.Contains('{') ? key[..key.IndexOf('{')] : key);
                }
            }
        }

        return used;
    }

    private static string Placeholders(string text) => string.Join(',', PlaceholderRegex().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));

    // every quoted Area.Thing of an area of the catalogue, wherever it stands
    [GeneratedRegex("""["'](?<key>[A-Z][A-Za-z]+\.[A-Za-z0-9.{}_]*)["']""")]
    private static partial Regex KeyRegex();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();
}
