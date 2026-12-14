using System.Drawing;

namespace DjiMinimap;

internal static class OsmCoverage
{
    public static (MapView View, HashSet<(int X, int Y)> Tiles, bool Reduced) Plan(
        Flight flight, CoordinateSystem input, int diameter, float coverageRadius = MapView.Radius,
        MapSource source = MapSource.Osm, int detail = 0)
    {
        for (int reduction = 0; ; reduction++)
        {
            var view = new MapView(flight, input, source, diameter, reduction, detail: detail);
            var tiles = TryPlan(view, coverageRadius);
            if (tiles is { Count: > 0 }) return (view, tiles, reduction > 0);
            if (view.Zoom == 1)
                throw new InvalidDataException("自定义底图无法在本地拼接范围内覆盖此航线。");
        }
    }

    private static HashSet<(int X, int Y)>? TryPlan(MapView view, float coverageRadius)
    {
        double radius = (coverageRadius + Motion.MaximumScreenCorrection) / view.RasterScale + 3;
        var route = view.NativeRoute().ToArray();
        var extent = Coverage.Bounds(route, radius);
        if (!Coverage.FitsCanvas(extent)) return null;
        var tiles = Coverage.TileGrid(route, radius, 256, 1 << view.Zoom);
        if (tiles.Count == 0 || !Coverage.FitsCanvas(Bounds(tiles))) return null;
        return tiles;
    }

    public static Rectangle Bounds(IEnumerable<(int X, int Y)> tiles) =>
        tiles.Select(tile => new Rectangle(tile.X * 256, tile.Y * 256, 256, 256)).Aggregate(Rectangle.Union);

}
