using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;

namespace DjiMinimap;

internal static partial class Maps
{
    private static readonly HttpClient TiandituHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    // Only an explicit load builds a mosaic. Preview and export share its pixels, never the key.
    internal static async Task<MapResult> LoadTianditu(Flight flight, CoordinateSystem input, TiandituSource source,
        MapShape shape, int diameter, float coverageRadius, IProgress<MapProgress> progress,
        CancellationToken ct, int detail = 0)
    {
        Bitmap? canvas = null;
        string error;
        try
        {
            var (view, tiles, reduced) = TiandituSource.Plan(flight, input, shape, diameter, coverageRadius, detail);
            if (tiles.Count == 0) throw new InvalidDataException("航线超出天地图支持的范围。");
            var bounds = OsmCoverage.Bounds(tiles);
            ValidateCanvas(bounds);
            int done = 0, reused = 0, requested = 0, total = tiles.Count * source.Layers.Length;
            progress.Report(new(source.Name, done, total));
            canvas = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(canvas))
            {
                foreach (var (x, y) in tiles.OrderBy(t => t.Y).ThenBy(t => t.X))
                foreach (string layer in source.Layers)
                {
                    ct.ThrowIfCancellationRequested();
                    string url = source.Url(layer, view.Zoom, x, y);
                    string path = MapDiskCache.PathFor("tianditu", url);
                    var cached = await MapDiskCache.Read(path, ct).ConfigureAwait(false);
                    using var diskTile = cached is null ? null : DecodeCached(cached, new Size(256, 256));
                    if (diskTile is null && requested++ > 0)
                        await Task.Delay(100, ct).ConfigureAwait(false);
                    var response = diskTile is null
                        ? await TiandituSource.FetchTile(TiandituHttp, url, ct).ConfigureAwait(false)
                        : default;
                    using var tile = diskTile is null ? Decode(response.Bytes) : null;
                    var tileImage = diskTile ?? tile!;
                    if (tileImage.Width != 256 || tileImage.Height != 256)
                        throw new InvalidDataException("天地图瓦片尺寸异常，应为 256 × 256 像素。");
                    if (diskTile is null)
                        await MapDiskCache.Write(path, response.Bytes, response.Expiry, ct).ConfigureAwait(false);
                    else reused++;
                    // SourceOver keeps the basemap visible beneath transparent place names.
                    graphics.DrawImageUnscaled(tileImage, x * 256 - bounds.Left, y * 256 - bounds.Top);
                    progress.Report(new(source.Name, ++done, total));
                }
            }
            ct.ThrowIfCancellationRequested();
            string note = $"{source.Name} · {total} 张 · 缓存 {reused} · 请求 {requested}" + (reduced ? " · 已适配拼接内存" : "");
            if (view.Following)
            {
                var patch = ToPatch(view, bounds, canvas);
                canvas = null; // MapResult owns the patch.
                return new(view, null, MapSource.Tianditu, note, patch);
            }
            double side = view.OverviewNativeSize;
            var image = CropOverview(canvas, view.X * view.Scale - side / 2 - bounds.Left,
                view.Y * view.Scale - side / 2 - bounds.Top, side);
            return new(view, image, MapSource.Tianditu, note);
        }
        catch (InvalidDataException ex) { error = ex.Message; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { error = "天地图请求超时，请检查网络后重试。"; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (IsMapError(ex)) { error = "天地图请求或解码失败，请检查网络和地图服务。"; }
        finally { canvas?.Dispose(); }
        ct.ThrowIfCancellationRequested();
        return Grid(flight, input, error + " 当前为离线网格。", diameter, shape);
    }
}
