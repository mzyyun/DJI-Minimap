using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DjiMinimap;

internal enum MapSource { Auto, Amap, Osm, Grid }
internal readonly record struct MapProgress(string Stage, int Completed = 0, int Total = 0);

internal sealed class MapView
{
    public const int Size = 512;
    public const float Radius = 246;
    private readonly (double X, double Y)[] world;
    public double RouteScale { get; }
    public double PixelsPerMeter { get; }
    public bool Following { get; }
    public double X { get; }
    public double Y { get; }
    public int Zoom { get; }
    public double Scale { get; }
    public double RasterScale => RouteScale / Scale;
    public double OverviewNativeSize => Size / RasterScale;
    public string RasterScaleNote => RasterScale >= 1.1 ? $"底图放大 {RasterScale:0.0} 倍" : "";

    public MapView(Flight flight, CoordinateSystem input, MapSource source, int diameterMeters = 0, int zoomReduction = 0, MapShape overviewShape = MapShape.Circle)
    {
        Following = diameterMeters > 0;
        var output = source switch
        {
            MapSource.Amap => CoordinateSystem.Gcj02,
            MapSource.Osm => CoordinateSystem.Wgs84,
            _ => input
        };
        world = ProjectFlight(flight, input, output);
        double minX = world.Min(p => p.X);
        double maxX = world.Max(p => p.X);
        double minY = world.Min(p => p.Y);
        double maxY = world.Max(p => p.Y);
        X = (minX + maxX) / 2;
        Y = (minY + maxY) / 2;
        double latitude = Geo.Unproject(X, Y).Lat;
        double groundCircumference = 40075016.686 * Math.Cos(latitude * Math.PI / 180);
        double fitScale;
        if (Following)
        {
            fitScale = 2 * Radius * groundCircumference / diameterMeters;
        }
        else if (overviewShape == MapShape.Circle)
        {
            double radius = world.Max(p => Math.Sqrt(Math.Pow(p.X - X, 2) + Math.Pow(p.Y - Y, 2)));
            fitScale = 178 / Math.Max(radius, 1e-10);
        }
        else
        {
            var bounds = MapStyle.BoundsFor(overviewShape);
            const int margin = 32;
            fitScale = Math.Min((bounds.Width - 2 * margin) / Math.Max(maxX - minX, 2e-10),
                (bounds.Height - 2 * margin) / Math.Max(maxY - minY, 2e-10));
        }
        // The Amap static endpoint at scale=1 renders twice the pixel density
        // of OSM at the same numeric zoom. Keep request and route scales paired.
        int pixelsAtZoomZero = source == MapSource.Amap ? 512 : 256;
        double zoom = Math.Log2(fitScale / pixelsAtZoomZero);
        Zoom = Math.Clamp((int)Math.Ceiling(zoom) - zoomReduction,
            !Following && source == MapSource.Osm ? 0 : 1, source == MapSource.Amap ? 17 : 19);
        Scale = pixelsAtZoomZero * Math.Pow(2, Zoom);
        // Avoid magnifying a stationary or very short overview to a handful of raster pixels.
        RouteScale = Following ? fitScale : Math.Min(fitScale, Scale);
        PixelsPerMeter = RouteScale / groundCircumference;
    }

    public PointF[] Route() => world.Select(p =>
        new PointF((float)((p.X - X) * RouteScale + Size / 2),
            (float)((p.Y - Y) * RouteScale + Size / 2))).ToArray();

    public IEnumerable<(double X, double Y)> NativeRoute() => world.Select(p => (p.X * Scale, p.Y * Scale));

    private static (double X, double Y)[] ProjectFlight(Flight flight, CoordinateSystem input, CoordinateSystem output)
    {
        var result = new (double X, double Y)[flight.Samples.Length];
        for (int i = 0; i < result.Length; i++)
        {
            var s = flight.Samples[i];
            var (lon, lat) = Geo.Convert(s.Lon, s.Lat, input, output);
            var (x, y) = Geo.Project(lon, lat);
            if (i > 0) x += Math.Round(result[i - 1].X - x);
            result[i] = (x, y);
        }
        return result;
    }
}

internal sealed record MapPatch(Bitmap Image, RectangleF Bounds);
internal sealed record MapResult(MapView View, Bitmap? Image, MapSource Source, string Note, MapPatch? FollowMap = null, string ExtraAttribution = "", OsmLiveTiles? LiveTiles = null) : IDisposable
{
    public MapResult Copy(bool captureLive = true) => this with
    {
        Image = Image is null ? null : new Bitmap(Image),
        FollowMap = FollowMap is { } patch ? patch with { Image = new Bitmap(patch.Image) } : captureLive ? LiveTiles?.Snapshot() : null,
        LiveTiles = null
    };

    public void Dispose()
    {
        Image?.Dispose();
        FollowMap?.Image.Dispose();
        LiveTiles?.Dispose();
    }
}

internal static partial class Maps
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(7) };

    public static MapResult Grid(Flight flight, CoordinateSystem input, string note = "离线网格", int diameter = 0, MapShape overviewShape = MapShape.Circle) =>
        new(new MapView(flight, input, MapSource.Grid, diameter, overviewShape: overviewShape), null, MapSource.Grid, note);

    public static async Task<MapResult> Load(Flight flight, MapSource mode, CoordinateSystem input, string key, OsmTileSource tileSource, MapShape overviewShape, IProgress<MapProgress> progress, CancellationToken ct)
    {
        var notes = new List<string>();
        if (mode is MapSource.Auto or MapSource.Amap)
        {
            if (key.Length == 0) notes.Add("未设置高德 Key");
            else
            {
                try
                {
                    var view = new MapView(flight, input, MapSource.Amap, overviewShape: overviewShape);
                    if (view.OverviewNativeSize > 1024)
                        throw new AmapException("全程范围超出高德静态图覆盖");
                    int side = Math.Max(64, 2 * (int)Math.Ceiling(view.OverviewNativeSize / 2));
                    var (lon, lat) = Geo.Unproject(Wrap(view.X), view.Y);
                    var url = FormattableString.Invariant(
                        $"https://restapi.amap.com/v3/staticmap?location={lon:F6},{lat:F6}&zoom={view.Zoom}&size={side}*{side}&scale=1&key={Uri.EscapeDataString(key)}");
                    progress.Report(new("高德底图", 0, 1));
                    using var raw = await ReadAmapPatch(url, new Size(side, side), ct,
                        () => progress.Report(new("高德限流，等待重试", 0, 1))).ConfigureAwait(false);
                    progress.Report(new("高德底图", 1, 1));
                    double inset = (side - view.OverviewNativeSize) / 2;
                    return new(view, CropOverview(raw, inset, inset, view.OverviewNativeSize), MapSource.Amap, "高德地图");
                }
                catch (AmapException ex)
                {
                    notes.Add(ex.Message);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    notes.Add("高德请求超时");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && IsMapError(ex))
                {
                    notes.Add("高德连接或图片加载失败");
                }
            }
        }

        if (mode is MapSource.Auto or MapSource.Amap or MapSource.Osm)
        {
            try
            {
                var view = new MapView(flight, input, MapSource.Osm, overviewShape: overviewShape);
                var image = await LoadOsm(view, tileSource, progress, ct).ConfigureAwait(false);
                notes.Add(tileSource.Name);
                return new(view, image, MapSource.Osm, string.Join(" → ", notes), ExtraAttribution: tileSource.Attribution);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsMapError(ex))
            {
                notes.Add($"{tileSource.Name} 加载失败");
            }
        }
        ct.ThrowIfCancellationRequested();
        notes.Add("离线网格");
        return Grid(flight, input, string.Join(" → ", notes), overviewShape: overviewShape);
    }

    private static bool IsMapError(Exception ex) =>
        ex is HttpRequestException or IOException or ArgumentException or TimeoutException
        or OperationCanceledException or System.Runtime.InteropServices.ExternalException;

    private static double Wrap(double x) => x - Math.Floor(x);

    private static async Task<byte[]> FetchAmapBytes(string url, CancellationToken ct)
    {
        using var reply = await Http.GetAsync(url, ct).ConfigureAwait(false);
        var bytes = await reply.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (AmapException.FromResponse(bytes) is { } error) throw error;
        if (!reply.IsSuccessStatusCode)
            throw new AmapException($"高德 HTTP {(int)reply.StatusCode}");
        return bytes;
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var image = Image.FromStream(input, false, true);
        return new Bitmap(image);
    }

    private static async Task<Bitmap> LoadOsm(MapView view, OsmTileSource tileSource, IProgress<MapProgress> progress, CancellationToken ct)
    {
        int limit = 1 << view.Zoom;
        double side = view.OverviewNativeSize;
        double left = Wrap(view.X) * view.Scale - side / 2;
        double top = view.Y * view.Scale - side / 2;
        int firstX = (int)Math.Floor(left / 256);
        int firstY = (int)Math.Floor(top / 256);
        int endX = (int)Math.Ceiling((left + side) / 256);
        int endY = (int)Math.Ceiling((top + side) / 256);
        var pieces = new List<(int X, int Y, Task<byte[]> Image)>();
        for (int y = Math.Max(0, firstY); y < Math.Min(limit, endY); y++)
        {
            for (int x = firstX; x < endX; x++)
            {
                int column = (x % limit + limit) % limit;
                var uri = tileSource.Url(view.Zoom, column, y);
                pieces.Add((x, y, ReadTile(uri, ct, tileSource.IsPublic)));
            }
        }
        int completed = 0;
        progress.Report(new($"{tileSource.Name}瓦片", 0, pieces.Count));
        await Task.WhenAll(pieces.Select(async piece =>
        {
            await piece.Image.ConfigureAwait(false);
            progress.Report(new($"{tileSource.Name}瓦片", Interlocked.Increment(ref completed), pieces.Count));
        })).ConfigureAwait(false);
        using var mosaic = new Bitmap((endX - firstX) * 256, (endY - firstY) * 256);
        using (var g = Graphics.FromImage(mosaic))
        {
            g.Clear(Color.FromArgb(21, 34, 45));
            foreach (var (x, y, image) in pieces)
            {
                using var tile = Decode(await image.ConfigureAwait(false));
                g.DrawImageUnscaled(tile, (x - firstX) * 256, (y - firstY) * 256);
            }
        }
        return CropOverview(mosaic, left - firstX * 256, top - firstY * 256, side);
    }

    private static Bitmap CropOverview(Bitmap source, double left, double top, double side)
    {
        var result = new Bitmap(MapView.Size, MapView.Size);
        try
        {
            using var g = Graphics.FromImage(result);
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, result.Width, result.Height),
                (float)left, (float)top, (float)side, (float)side, GraphicsUnit.Pixel, attributes);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static string TileCachePath(string url)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DJI-Minimap", "osm");
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        return Path.Combine(folder, name + ".png");
    }

    private static async Task<byte[]?> TryReadTileCache(string path, CancellationToken ct)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(path) > DateTime.UtcNow)
                return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private static async Task<byte[]> ReadTile(string url, CancellationToken ct, bool publicTiles)
    {
        string path = TileCachePath(url);
        string folder = Path.GetDirectoryName(path)!;
        if (await TryReadTileCache(path, ct).ConfigureAwait(false) is { } cached)
            return cached;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("DJI-Minimap/1.0 (interactive desktop flight map)");
        using var reply = await Http.SendAsync(request, ct).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        var bytes = await reply.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var cache = reply.Headers.CacheControl;
        if (cache?.NoStore != true && cache?.NoCache != true &&
            (publicTiles || cache?.MaxAge is not null || reply.Content.Headers.Expires is not null))
        {
            try
            {
                Directory.CreateDirectory(folder);
                string temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
                    var expiry = cache?.MaxAge is { } maxAge
                        ? DateTime.UtcNow + maxAge - (reply.Headers.Age ?? TimeSpan.Zero)
                        : reply.Content.Headers.Expires?.UtcDateTime ?? DateTime.UtcNow.AddDays(7);
                    File.SetLastWriteTimeUtc(temp, expiry);
                    File.Move(temp, path, true);
                }
                finally { File.Delete(temp); }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return bytes;
    }
}
