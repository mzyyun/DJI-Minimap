using System.Drawing;

namespace DjiMinimap;

internal enum MapSource { Auto, Amap, Osm, Grid, Tianditu }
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
    public int RequestedZoom { get; }
    public int Zoom { get; }
    public double Scale { get; }
    public double RasterScale => RouteScale / Scale;
    public double OverviewNativeSize => Size / RasterScale;
    public string RasterScaleNote => RasterScale >= 1.1 ? $"底图放大 {RasterScale:0.0} 倍" : "";

    public MapView(Flight flight, CoordinateSystem input, MapSource source, int diameterMeters = 0, int zoomReduction = 0, MapShape overviewShape = MapShape.Circle, int detail = 0)
    {
        Following = diameterMeters > 0;
        var output = source switch
        {
            MapSource.Amap => CoordinateSystem.Gcj02,
            MapSource.Osm or MapSource.Tianditu => CoordinateSystem.Wgs84,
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
        int minimum = !Following && source == MapSource.Osm ? 0 : 1;
        int maximum = source switch { MapSource.Amap => 17, MapSource.Tianditu => 18, _ => 19 };
        int automatic = Math.Clamp((int)Math.Ceiling(zoom), minimum, maximum);
        RequestedZoom = Math.Clamp(automatic + detail, minimum, maximum);
        Zoom = Math.Max(minimum, RequestedZoom - zoomReduction);
        Scale = pixelsAtZoomZero * Math.Pow(2, Zoom);
        // Avoid magnifying a stationary or very short overview to a handful of raster pixels.
        RouteScale = Following ? fitScale : Math.Min(fitScale, pixelsAtZoomZero * Math.Pow(2, automatic));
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
