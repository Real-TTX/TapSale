using System.Text;

namespace TapSale.Services;

/// <summary>The icon sprite, which must be in the page for <c>&lt;use href="#..."&gt;</c>: the toolkit's and TapSale's own.</summary>
public sealed class Assets(IWebHostEnvironment env)
{
    private readonly Lazy<string> _sprite = new(() => Read(env, UiAssets.Sprite) + SaleAssets.AppIcons);

    public string Sprite => _sprite.Value;

    private static string Read(IWebHostEnvironment env, string path)
    {
        var file = env.WebRootFileProvider.GetFileInfo(path);
        if (!file.Exists)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(file.CreateReadStream(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
