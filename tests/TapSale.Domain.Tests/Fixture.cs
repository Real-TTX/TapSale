using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TapSale.Domain.Records;

namespace TapSale.Domain.Tests;

/// <summary>
/// The shared fixtures (src/TapSale.Domain/Fixtures): the answers this package gives to the cases of the tests. The Swift port of TapSale for iPhone and iPad passes the
/// same files. After a change of the domain <c>TAPSALE_WRITE_FIXTURES=1 dotnet test --filter Fixture</c> writes them anew; then read the diff: every changed answer is
/// a changed behaviour, and the port must follow.
/// </summary>
internal static class Fixture
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The file must hold exactly the answers of the package.</summary>
    public static void Check(string name, JsonObject expected)
    {
        var text = expected.ToJsonString(Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        var file = Path.Combine(Folder(), name + ".json");
        if (Environment.GetEnvironmentVariable("TAPSALE_WRITE_FIXTURES") == "1")
        {
            File.WriteAllText(file, text);
            return;
        }

        Assert.Equal(File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal), text);
    }

    /// <summary>A record as the format writes it.</summary>
    public static JsonNode Json<T>(T record) => JsonSerializer.SerializeToNode(record, RecordFormat.Options)!;

    public static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonNode?> node) => new([.. items.Select(node)]);

    private static string Folder([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TapSale.Domain", "Fixtures"));
}
