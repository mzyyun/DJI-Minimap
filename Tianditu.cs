using System.Net.Http;
using System.Net;

namespace DjiMinimap;

internal enum TiandituLayer { Vector, Imagery }

internal sealed class TiandituSource
{
    private readonly string token;
    internal readonly string[] Layers;
    internal readonly string Name;

    public TiandituSource(string key, TiandituLayer layer, bool labels)
    {
        token = key.Trim();
        if (token.Length == 0) throw new ArgumentException("请在「底图」页填写天地图服务端密钥（tk）。");
        if (token.Length > 128 || !token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("请只填写天地图密钥值，不要粘贴完整网址或 tk= 前缀。");
        bool imagery = layer == TiandituLayer.Imagery;
        Name = (imagery ? "天地图 · 影像" : "天地图 · 矢量") + (labels ? " + 中文注记" : "");
        string main = imagery ? "img" : "vec";
        Layers = labels ? [main, imagery ? "cia" : "cva"] : [main];
    }

    internal string Url(string layer, int zoom, int x, int y)
    {
        if (!Layers.Contains(layer) || zoom is < 1 or > 18 || y < 0 || y >= 1 << zoom)
            throw new ArgumentOutOfRangeException(nameof(layer), "天地图图层或瓦片坐标无效。");
        int column = x & ((1 << zoom) - 1);
        return FormattableString.Invariant($"https://t0.tianditu.gov.cn/{layer}_w/wmts?SERVICE=WMTS&REQUEST=GetTile&VERSION=1.0.0&LAYER={layer}&STYLE=default&TILEMATRIXSET=w&FORMAT=tiles&TILEMATRIX={zoom}&TILEROW={y}&TILECOL={column}&tk={token}");
    }

    internal static (MapView View, HashSet<(int X, int Y)> Tiles, bool Reduced) Plan(
        Flight flight, CoordinateSystem coordinates, MapShape shape, int diameter, float coverageRadius, int detail = 0)
    {
        if (diameter > 0)
            return OsmCoverage.Plan(flight, coordinates, diameter, coverageRadius, MapSource.Tianditu, detail);

        var view = new MapView(flight, coordinates, MapSource.Tianditu, overviewShape: shape, detail: detail);
        var center = (view.X * view.Scale, view.Y * view.Scale);
        var tiles = Coverage.TileGrid([center], view.OverviewNativeSize / 2, 256, 1 << view.Zoom);
        return (view, tiles, false);
    }

    internal async Task<byte[]> Fetch(HttpClient http, string layer, int zoom, int x, int y, CancellationToken ct)
    {
        var response = await FetchTile(http, Url(layer, zoom, x, y), ct).ConfigureAwait(false);
        return response.Bytes;
    }

    internal static async Task<(byte[] Bytes, DateTime? Expiry)> FetchTile(HttpClient http, string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        var data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        ValidateResponse(response.StatusCode, data);
        return (data, MapDiskCache.Expiry(response, DateTime.UtcNow, 30));
    }

    // Service errors can be XML/JSON with HTTP 200. Never echo a URL or response containing the key.
    internal static void ValidateResponse(HttpStatusCode status, ReadOnlySpan<byte> data)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidDataException($"天地图 HTTP {(int)status}，请核对服务端密钥、授权和访问限制。");
        if (status == HttpStatusCode.TooManyRequests)
            throw new InvalidDataException("天地图请求受限（429），请稍后重试或检查配额。");
        if (status != HttpStatusCode.OK)
            throw new InvalidDataException($"天地图 HTTP {(int)status}，请检查网络、密钥和服务可用性。");
        if (!data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            !data.StartsWith(new byte[] { 255, 216, 255 }))
            throw new InvalidDataException("天地图未返回有效的 PNG 或 JPEG，请检查 tk、地图服务权限和当日配额。");
    }
}
