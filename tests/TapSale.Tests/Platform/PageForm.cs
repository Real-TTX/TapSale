using System.Net;
using System.Text.RegularExpressions;

namespace TapSale.Tests.Platform;

/// <summary>Posts the forms of the pages as a browser does.</summary>
public static partial class PageForm
{
    /// <summary>
    /// GETs a page and posts the form around <paramref name="marker"/> (the first one with an anti-forgery token when null) with the values it shows, changed by
    /// <paramref name="fields"/>; a null value leaves the field out. <paramref name="handler"/> posts to a handler of the page.
    /// </summary>
    public static async Task<HttpResponseMessage> SubmitAsync(this HttpClient browser, string path, Dictionary<string, string?> fields, string? handler = null, string? marker = null)
    {
        var page = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var posted = Read(await page.Content.ReadAsStringAsync(), marker ?? "<form class=\"mat-form\"");
        foreach (var (name, value) in fields)
        {
            if (value is null)
            {
                posted.Remove(name);
            }
            else
            {
                posted[name] = value;
            }
        }

        var target = handler is null ? path : path.Split('?')[0] + "?" + string.Join('&', (path.Contains('?') ? path.Split('?')[1].Split('&') : []).Append("handler=" + handler));
        return await browser.PostAsync(target, new FormUrlEncodedContent(posted));
    }

    public static Dictionary<string, string> Read(string html, string marker)
    {
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, "No form with " + marker);
        var start = html.LastIndexOf("<form", at + marker.Length, StringComparison.Ordinal);
        var end = html.IndexOf("</form>", at, StringComparison.Ordinal);
        var form = html[start..end];
        var fields = new Dictionary<string, string>();
        foreach (Match input in InputRegex().Matches(form))
        {
            var tag = input.Value;
            var name = Attr(tag, "name");
            var type = Attr(tag, "type") ?? "text";
            if (name is null || fields.ContainsKey(name) || ((type is "checkbox" or "radio") && !tag.Contains(" checked", StringComparison.Ordinal)) || type == "file")
            {
                continue;
            }

            fields[name] = Attr(tag, "value") ?? (type == "checkbox" ? "on" : string.Empty);
        }

        foreach (Match select in SelectRegex().Matches(form))
        {
            if (Attr(select.Groups[1].Value, "name") is { } name && !fields.ContainsKey(name))
            {
                var options = OptionRegex().Matches(select.Groups[2].Value);
                var chosen = options.FirstOrDefault(o => o.Value.Contains(" selected", StringComparison.Ordinal)) ?? options.FirstOrDefault();
                fields[name] = chosen is null ? string.Empty : Attr(chosen.Value, "value") ?? string.Empty;
            }
        }

        return fields;
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, @"\s" + name + @"=""([^""]*)""");
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"<input\b[^>]*>")]
    private static partial Regex InputRegex();

    [GeneratedRegex(@"<select\b([^>]*)>(.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex SelectRegex();

    [GeneratedRegex(@"<option\b[^>]*>")]
    private static partial Regex OptionRegex();
}
