using System.Globalization;

namespace DjiMinimap;

internal sealed record OsmTileSource(string Template, string Attribution, bool IsPublic)
{
    public static readonly OsmTileSource Public = new("https://tile.openstreetmap.org/{z}/{x}/{y}.png", "", true);
    public string Name => IsPublic ? "OpenStreetMap" : "自定义瓦片";

    public static OsmTileSource Parse(string template, string attribution)
    {
        template = template.Trim();
        if (template.Length == 0) return Public;
        if (!template.Contains("{z}") || !template.Contains("{x}") || !template.Contains("{y}") ||
            !Uri.TryCreate(Fill(template, 0, 0, 0), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            throw new ArgumentException("请输入含 {z}、{x}、{y} 的 HTTP 或 HTTPS 栅格瓦片地址。");

        string host = uri.Host.TrimEnd('.');
        if (host.Equals("tile.openstreetmap.org", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".tile.openstreetmap.org", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("tile.osm.org", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".tile.osm.org", StringComparison.OrdinalIgnoreCase))
            return Public;
        return new(template, attribution.Trim(), false);
    }

    public string Url(int z, int x, int y) => Fill(Template, z, x, y);

    private static string Fill(string template, int z, int x, int y) =>
        template.Replace("{z}", z.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{x}", x.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{y}", y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
