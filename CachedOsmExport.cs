using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DjiMinimap;

internal static partial class Maps
{
    public static async Task<MapResult> LoadCachedPublicOsm(MapView view, OsmTileSnapshot memory,
        HashSet<(int X, int Y)> required, CancellationToken ct)
    {
        if (required.Count == 0) throw new InvalidDataException("当前导出没有有效的瓦片范围。");
        var bounds = OsmCoverage.Bounds(required);
        ValidateCanvas(bounds);
        var canvas = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
        int missing = 0;
        try
        {
            foreach (var (x, y) in required)
            {
                ct.ThrowIfCancellationRequested();
                int column = LiveTileWindow.WrapColumn(x, view.Zoom);
                Bitmap? tile = memory.Get(new Point(column, y));
                if (tile is not null)
                {
                    Draw(tile, x, y);
                    continue;
                }

                // The export path never calls the HTTP tile loader.
                string url = OsmTileSource.Public.Url(view.Zoom, column, y);
                var bytes = await TryReadTileCache(TileCachePath(url), ct).ConfigureAwait(false);
                if (bytes is not null)
                {
                    try
                    {
                        using var decoded = Decode(bytes);
                        if (decoded.Size == new Size(256, 256))
                        {
                            Draw(decoded, x, y);
                            continue;
                        }
                    }
                    catch (ArgumentException) { /* Invalid cached image. */ }
                }
                missing++;
            }
            if (missing > 0)
                throw new InvalidDataException($"本地缓存还缺 {missing}/{required.Count} 张瓦片，无法完整导出当前设置。可使用已有的高德或自定义 XYZ 底图，或改用离线网格。");

            return new(view, null, MapSource.Osm, $"OpenStreetMap · 本地缓存 {required.Count} 张", ToPatch(view, bounds, canvas));
        }
        catch
        {
            canvas.Dispose();
            throw;
        }

        void Draw(Bitmap tile, int x, int y)
        {
            using var graphics = Graphics.FromImage(canvas);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.DrawImageUnscaled(tile, x * 256 - bounds.Left, y * 256 - bounds.Top);
        }
    }
}
