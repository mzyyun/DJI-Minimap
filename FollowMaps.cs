using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace DjiMinimap;

internal static partial class Maps
{
    // Successful responses are retained for the current session only.
    private static readonly Dictionary<string, byte[]> AmapSession = new();
    private static readonly Queue<string> AmapOrder = new();
    private const int AmapCacheLimit = 64;
    private static readonly AmapRequestGate AmapGate = new();

    public static async Task<MapResult?> Follow(Flight flight, MapSource mode, CoordinateSystem input,
        string key, OsmTileSource tileSource, int diameter, float coverageRadius, Func<(int Needed, string Note)?, (int Needed, Size Size, string Note)?, bool?> confirm, IProgress<MapProgress> progress, CancellationToken ct)
    {
        var notes = new List<string>();
        if (mode is MapSource.Auto or MapSource.Amap)
        {
            if (key.Length == 0) notes.Add("未设置高德 Key");
            else
            {
                try
                {
                    var clear = TryPlanAmap(flight, input, key, diameter, coverageRadius);
                    var single = clear?.Requests.Length == 1 ? clear : PlanSingleAmap(flight, input, key, diameter, coverageRadius);
                    if (clear is null && single is null)
                        throw new InvalidDataException("此视野的高德底图覆盖超出范围。");
                    bool alreadySingle = clear?.Requests.Length == 1;
                    bool? chooseSingle = clear?.Needed == 0 && alreadySingle ? false :
                        confirm(alreadySingle || clear is null ? null : (clear.Needed, clear.View.RasterScaleNote),
                            single is null ? null : (single.Needed, single.Requests[0].Area.Size, single.View.RasterScaleNote));
                    if (chooseSingle is null) return null;
                    var plan = (chooseSingle.Value ? single : clear)!;

                    var images = new List<(Rectangle Area, Bitmap Image)>();
                    try
                    {
                        progress.Report(new("高德分块", 0, plan.Requests.Length));
                        foreach (var request in plan.Requests)
                        {
                            ct.ThrowIfCancellationRequested();
                            var image = await ReadAmapPatch(request.Url, request.Area.Size, ct,
                                () => progress.Report(new("高德限流，等待重试", images.Count, plan.Requests.Length))).ConfigureAwait(false);
                            images.Add((request.Area, image));
                            progress.Report(new("高德分块", images.Count, plan.Requests.Length));
                        }
                        progress.Report(new("正在合成本地底图"));
                        var composed = await Task.Run(() => Compose(plan.View, images, ct), ct).ConfigureAwait(false);
                        string modeLabel = plan.Requests.Length == 1 ? "单张底图" : "本地拼接";
                        string note = $"高德地图 · {modeLabel} · 新增 {plan.Needed} 次请求";
                        if (plan.View.RasterScaleNote.Length > 0) note += $" · {plan.View.RasterScaleNote}";
                        return new(plan.View, null, MapSource.Amap, note, composed);
                    }
                    finally
                    {
                        foreach (var item in images) item.Image.Dispose();
                    }
                }
                catch (AmapException ex) { notes.Add(ex.Message); }
                catch (InvalidDataException ex) { notes.Add(ex.Message); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { notes.Add("高德请求超时"); }
                catch (Exception ex) when (!ct.IsCancellationRequested && IsMapError(ex)) { notes.Add("高德底图加载失败"); }
            }
        }

        if (mode is MapSource.Auto or MapSource.Amap or MapSource.Osm)
        {
            try
            {
                if (tileSource.IsPublic)
                {
                    var previewView = new MapView(flight, input, MapSource.Osm, diameter);
                    var live = new OsmLiveTiles(previewView, async (x, y, token) =>
                        Decode(await ReadTile(tileSource.Url(previewView.Zoom, x, y), token, true).ConfigureAwait(false)));
                    notes.Add($"OpenStreetMap · 按视窗加载 · Z{previewView.Zoom}");
                    return new(previewView, null, MapSource.Osm, string.Join(" → ", notes), LiveTiles: live);
                }

                var (view, tiles, reduced) = OsmCoverage.Plan(flight, input, diameter, coverageRadius);
                var composed = await LoadFollowTiles(tileSource, view, tiles, progress, ct).ConfigureAwait(false);
                notes.Add(reduced ? $"{tileSource.Name} · 已降低底图细节" : tileSource.Name);
                if (view.RasterScaleNote.Length > 0) notes.Add(view.RasterScaleNote);
                return new(view, null, MapSource.Osm, string.Join(" → ", notes), composed, tileSource.Attribution);
            }
            catch (InvalidDataException ex) { notes.Add(ex.Message); }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsMapError(ex)) { notes.Add($"{tileSource.Name} 加载失败"); }
        }

        ct.ThrowIfCancellationRequested();
        notes.Add("离线网格");
        return Grid(flight, input, string.Join(" → ", notes), diameter);
    }

    private static async Task<MapPatch> LoadFollowTiles(OsmTileSource source, MapView view,
        HashSet<(int X, int Y)> tiles, IProgress<MapProgress> progress, CancellationToken ct)
    {
        var bounds = OsmCoverage.Bounds(tiles);
        ValidateCanvas(bounds);
        var canvas = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
        int columns = 1 << view.Zoom;
        int done = 0;
        try
        {
            foreach (var batch in tiles.OrderBy(tile => tile.Y).ThenBy(tile => tile.X).Chunk(12))
            {
                if (!source.IsPublic)
                    progress.Report(new($"自定义瓦片 · 第 {done / 12 + 1} 批", done, tiles.Count));
                foreach (var (x, y) in batch)
                {
                    ct.ThrowIfCancellationRequested();
                    int column = (x % columns + columns) % columns;
                    var bytes = await ReadTile(source.Url(view.Zoom, column, y), ct, source.IsPublic).ConfigureAwait(false);
                    using var tile = Decode(bytes);
                    if (tile.Width != 256 || tile.Height != 256)
                        throw new InvalidDataException("瓦片尺寸应为 256 × 256 像素。");
                    using (var graphics = Graphics.FromImage(canvas))
                    {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                        graphics.DrawImageUnscaled(tile, x * 256 - bounds.Left, y * 256 - bounds.Top);
                    }
                    progress.Report(new($"{source.Name} · 正在拼接", ++done, tiles.Count));
                }
                if (!source.IsPublic && done < tiles.Count)
                    await Task.Delay(250, ct).ConfigureAwait(false);
            }
            return ToPatch(view, bounds, canvas);
        }
        catch
        {
            canvas.Dispose();
            throw;
        }
    }

    private sealed record AmapPlan(MapView View, (Rectangle Area, string Url)[] Requests, int Needed);

    private static AmapPlan? TryPlanAmap(Flight flight, CoordinateSystem input, string key, int diameter, float coverageRadius)
    {
        for (int reduction = 0; ; reduction++)
        {
            var view = new MapView(flight, input, MapSource.Amap, diameter, reduction);
            try
            {
                var areas = PlanDetailed(view, coverageRadius);
                ValidateCanvas(areas.Aggregate(Rectangle.Union));
                return CreateAmapPlan(view, areas, key);
            }
            catch (InvalidDataException) when (view.Zoom > 1) { }
            catch (InvalidDataException) { return null; }
        }
    }

    private static Rectangle[] PlanDetailed(MapView view, float coverageRadius)
    {
        var route = view.NativeRoute().ToArray();
        double radius = NativeRadius(view, coverageRadius);
        try { return Coverage.Plan(route, radius, 1024, 32); }
        catch (InvalidDataException)
        {
            // A viewport may intersect multiple requests; the atlas is composed before rendering.
            return Coverage.PlanBlocks(route, radius, 1024, 32);
        }
    }

    private static AmapPlan? PlanSingleAmap(Flight flight, CoordinateSystem input, string key, int diameter, float coverageRadius)
    {
        for (int reduction = 0; ; reduction++)
        {
            var view = new MapView(flight, input, MapSource.Amap, diameter, reduction);
            var area = Coverage.Bounds(view.NativeRoute(), NativeRadius(view, coverageRadius));
            if (area.Width <= 1024 && area.Height <= 1024)
                return CreateAmapPlan(view, [area], key);
            if (view.Zoom == 1) return null;
        }
    }

    private static double NativeRadius(MapView view, float coverageRadius) => (coverageRadius + Motion.MaximumScreenCorrection) * view.Scale / view.RouteScale + 3;

    private static AmapPlan CreateAmapPlan(MapView view, Rectangle[] areas, string key)
    {
        var requests = areas.Select(area => (Area: area, Url: AmapUrl(view, area, key))).ToArray();
        int needed = requests.Select(r => CacheId(r.Url)).Distinct().Count(id => GetCached(id) is null);
        return new(view, requests, needed);
    }

    private static void ValidateCanvas(Rectangle bounds)
    {
        if (!Coverage.FitsCanvas(bounds))
            throw new InvalidDataException("本地底图太大，请增大视野或使用单张底图。");
    }

    private static MapPatch Compose(MapView view, List<(Rectangle Area, Bitmap Image)> images, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (images.Count == 0) throw new InvalidDataException("没有可绘制的底图。");
        var bounds = images.Select(item => item.Area).Aggregate(Rectangle.Union);
        ValidateCanvas(bounds);
        var canvas = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(canvas);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            foreach (var (area, image) in images)
            {
                ct.ThrowIfCancellationRequested();
                graphics.DrawImageUnscaled(image, area.X - bounds.X, area.Y - bounds.Y);
            }
            return ToPatch(view, bounds, canvas);
        }
        catch
        {
            canvas.Dispose();
            throw;
        }
    }

    private static string AmapUrl(MapView view, Rectangle area, string key)
    {
        var (lon, lat) = Geo.Unproject(Wrap((area.X + area.Width / 2d) / view.Scale),
            (area.Y + area.Height / 2d) / view.Scale);
        return FormattableString.Invariant(
            $"https://restapi.amap.com/v3/staticmap?location={lon:F6},{lat:F6}&zoom={view.Zoom}&size={area.Width}*{area.Height}&scale=1&key={Uri.EscapeDataString(key)}");
    }

    private static string CacheId(string url) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));

    private static byte[]? GetCached(string id)
    {
        lock (AmapSession) return AmapSession.GetValueOrDefault(id);
    }

    private static async Task<Bitmap> ReadAmapPatch(string url, Size size, CancellationToken ct, Action? retrying = null)
    {
        string id = CacheId(url);
        byte[]? cached = GetCached(id);
        var data = cached ?? await AmapGate.Run(token => FetchAmapBytes(url, token), ct, retrying).ConfigureAwait(false);
        var image = Decode(data);
        if (image.Size != size)
        {
            image.Dispose();
            throw new AmapException("高德返回的底图尺寸与请求不一致");
        }
        if (cached is null)
        {
            lock (AmapSession)
            {
                if (AmapSession.TryAdd(id, data)) AmapOrder.Enqueue(id);
                if (AmapOrder.Count > AmapCacheLimit) AmapSession.Remove(AmapOrder.Dequeue());
            }
        }
        return image;
    }

    private static MapPatch ToPatch(MapView view, Rectangle area, Bitmap image)
    {
        double scale = view.RouteScale / view.Scale;
        return new(image, new RectangleF(
            (float)((area.X - view.X * view.Scale) * scale + MapView.Size / 2),
            (float)((area.Y - view.Y * view.Scale) * scale + MapView.Size / 2),
            (float)(area.Width * scale), (float)(area.Height * scale)));
    }
}
