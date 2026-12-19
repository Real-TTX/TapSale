using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TapSale.Data;
using TapSale.Tests.Platform;

namespace TapSale.Tests.Rules;

/// <summary>
/// The rules of MatDesign docs/PRODUCT-MODULES.md section 1a, as far as they live in this repository: the product knows no host, the standalone TapSale takes the product as a
/// project and has no line for MatCloud, the adapter takes nothing of MatCloud but the contract, and below the pages nothing touches the request.
/// </summary>
public sealed partial class ArchitectureTests
{
    private static readonly Assembly Product = typeof(TapSaleDb).Assembly;

    private static readonly Assembly Shell = typeof(Program).Assembly;

    [Fact]
    public void The_product_references_no_host()
    {
        var references = Product.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("MatCloud", StringComparison.OrdinalIgnoreCase) || r.StartsWith("MatPlatform", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Shell.GetName().Name, references);
        Assert.Contains("TapSale.Domain", references);

        var refs = References("TapSale.Web").Select(e => (string)e.Attribute("Include")!).ToList();
        Assert.DoesNotContain(refs, r => r.Contains("MatCloud", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([@"..\TapSale.Domain\TapSale.Domain.csproj"], refs.Where(r => r.EndsWith(".csproj", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_adapter_references_nothing_of_MatCloud_but_the_contract()
    {
        var contract = Assert.Single(References("TapSale.CloudModule"), e => ((string)e.Attribute("Include")!).Contains("MatCloud", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("MatCloud.Modules", (string)contract.Attribute("Include")!);
        Assert.Equal("all", (string?)contract.Attribute("PrivateAssets"));
    }

    /// <summary>The copied package MatPlatform names MatCloud; TapSale's own code does not.</summary>
    [Fact]
    public void The_standalone_TapSale_takes_the_product_as_a_project_and_has_no_line_for_MatCloud()
    {
        var refs = References("TapSale").Select(e => (string)e.Attribute("Include")!).ToList();
        Assert.Contains(@"..\TapSale.Web\TapSale.Web.csproj", refs);
        Assert.DoesNotContain(refs, r => r.StartsWith("TapSale.", StringComparison.Ordinal) || r.Contains("CloudModule", StringComparison.Ordinal));
        Assert.DoesNotContain(Shell.GetReferencedAssemblies(), a => a.Name!.StartsWith("MatCloud", StringComparison.OrdinalIgnoreCase) || a.Name == "TapSale.CloudModule");
        Assert.Empty(Lines(SourceFiles(Path.Combine(Repo.Root, "src", "TapSale"), ".cs", ".cshtml", ".json", ".csproj", ".js").Where(f => !f.Contains("MatPlatform", StringComparison.Ordinal)), text => text.Contains("MatCloud", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>REVIEW 17: rules and queries stood in the pages. The business layer takes who acts (SaleActor), never the request; the pages never touch the data.</summary>
    [Fact]
    public void The_pages_have_no_data_access_and_the_services_no_request()
    {
        var below = new[] { "Services", "Data" }.SelectMany(folder => SourceFiles(Path.Combine(Repo.Root, "src", "TapSale.Web", folder), ".cs"));
        Assert.Empty(Lines(below, RequestRegex().IsMatch));
        var pages = SourceFiles(Path.Combine(Repo.Root, "src", "TapSale.Web", "Pages"), ".cs", ".cshtml").Concat(SourceFiles(Path.Combine(Repo.Root, "src", "TapSale", "Pages"), ".cs", ".cshtml"));
        Assert.Empty(Lines(pages, DataRegex().IsMatch));
    }

    /// <summary>A page of the shell at the path of a page of the product would silently win over the library's.</summary>
    [Fact]
    public void The_shell_never_shadows_a_page_of_the_product()
    {
        var product = TapSaleWeb.PageNames;
        Assert.Contains("/Till/Sale", product);
        Assert.DoesNotContain(product, p => p.StartsWith("/Admin", StringComparison.Ordinal) || p.StartsWith("/Account", StringComparison.Ordinal));
        var root = Path.Combine(Repo.Root, "src", "TapSale", "Pages");
        var shell = Directory.EnumerateFiles(root, "*.cshtml", SearchOption.AllDirectories)
            .Select(f => "/" + Path.GetRelativePath(root, f).Replace('\\', '/')[..^".cshtml".Length]).Where(p => !Path.GetFileName(p).StartsWith('_'));
        Assert.Empty(shell.Intersect(product));
    }

    /// <summary>A _ViewStart of a host hides a library's: every page names TapSale's layout itself. Partials are found by name in every host, so theirs begin with _TapSale.</summary>
    [Fact]
    public void Every_page_of_the_product_names_its_layout_and_every_partial_carries_its_name()
    {
        var pages = Path.Combine(Repo.Root, "src", "TapSale.Web", "Pages");
        Assert.Empty(Directory.EnumerateFiles(pages, "_ViewStart.cshtml", SearchOption.AllDirectories));
        Assert.DoesNotContain(Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories),
            p => File.ReadLines(p).First().StartsWith("@page", StringComparison.Ordinal) && !File.ReadAllText(p).Contains("Layout = \"_TapSaleLayout\";", StringComparison.Ordinal));
        Assert.All(Directory.EnumerateFiles(Path.Combine(pages, "Shared"), "*.cshtml").Select(Path.GetFileName), n => Assert.StartsWith("_TapSale", n, StringComparison.Ordinal));
    }

    /// <summary>The CSP of the standalone TapSale and of MatCloud allows no inline script, style or handler.</summary>
    [Fact]
    public void No_page_has_an_inline_script_or_style()
    {
        var pages = SourceFiles(Path.Combine(Repo.Root, "src", "TapSale.Web", "Pages"), ".cshtml").Concat(SourceFiles(Path.Combine(Repo.Root, "src", "TapSale", "Pages"), ".cshtml"));
        Assert.Empty(Lines(pages, InlineRegex().IsMatch));
    }

    [Fact]
    public void Every_icon_is_in_the_sprite()
    {
        var sprite = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "MatUi", "matui-icons.svg")) + SaleAssets.AppIcons;
        var used = SourceFiles(Path.Combine(Repo.Root, "src"), ".cs", ".cshtml").SelectMany(f => IconRegex().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Concat(SourceFiles(Path.Combine(Repo.Root, "src", "TapSale.Web", "wwwroot", "js"), ".js").SelectMany(f => ScriptIconRegex().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)))
            .Distinct().ToList();
        Assert.Contains("trash", used);
        Assert.DoesNotContain(used, i => !sprite.Contains($"id=\"mat-i-{i}\"", StringComparison.Ordinal));
    }

    internal static IEnumerable<string> SourceFiles(string root, params string[] extensions)
        => Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static List<XElement> References(string project)
        => [.. XDocument.Load(Path.Combine(Repo.Root, "src", project, project + ".csproj")).Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference")];

    private static List<string> Lines(IEnumerable<string> files, Func<string, bool> bad)
        => [.. files.SelectMany(f => File.ReadLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line)))
            .Where(l => !l.Text.TrimStart().StartsWith("//", StringComparison.Ordinal) && bad(l.Text))
            .Select(l => $"{Path.GetRelativePath(Repo.Root, l.File)}:{l.Line}")];

    [GeneratedRegex(@"\b(HttpContext|IHttpContextAccessor|HttpRequest|HttpResponse)\b(?!Exception)")]
    private static partial Regex RequestRegex();

    [GeneratedRegex(@"\b(TapSaleDb|AppDbContext|SaveChangesAsync|Microsoft\.EntityFrameworkCore)\b")]
    private static partial Regex DataRegex();

    [GeneratedRegex("""(\sstyle="|\son[a-z]+="|<style|<script>|javascript:)""")]
    private static partial Regex InlineRegex();

    [GeneratedRegex("""(?:Ui\.Icon\(|\sicon=|save-icon=|EmptyStateModel\()"([a-z0-9-]+)\x22""")]
    private static partial Regex IconRegex();

    [GeneratedRegex(@"\bicon\('([a-z0-9-]+)'\)")]
    private static partial Regex ScriptIconRegex();
}
