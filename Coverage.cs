using System.Drawing;

namespace DjiMinimap;

internal static class Coverage
{
    public static Rectangle Bounds(IEnumerable<(double X, double Y)> route, double radius)
    {
        var bounds = Rectangle.Empty;
        foreach (var (x, y) in route)
        {
            var next = Around(x, y, radius);
            bounds = bounds.IsEmpty ? next : Rectangle.Union(bounds, next);
        }
        return bounds;
    }

    public static Rectangle[] Plan(IEnumerable<(double X, double Y)> route, double radius, int maxSize, int limit)
    {
        var windows = new List<Rectangle>();
        Rectangle pending = Rectangle.Empty;
        Rectangle previous = Rectangle.Empty;
        foreach (var (x, y) in Sample(route))
        {
            var next = Around(x, y, radius);
            var merged = pending.IsEmpty ? next : Rectangle.Union(pending, next);
            if (merged.Width > maxSize || merged.Height > maxSize)
            {
                Add(pending);
                merged = Rectangle.Union(previous, next);
                if (merged.Width > maxSize || merged.Height > maxSize)
                    throw new InvalidDataException("当前视野超出单张静态地图可覆盖的范围。");
            }
            pending = merged;
            previous = next;
        }
        Add(pending);
        return windows.ToArray();

        void Add(Rectangle rect)
        {
            if (rect.IsEmpty || windows.Any(window => window.Contains(rect))) return;
            windows.RemoveAll(window => rect.Contains(window));
            if (windows.Count >= limit)
                throw new InvalidDataException("航线覆盖范围过大，请试着加大视野或改用离线网格。");
            windows.Add(rect);
        }
    }

    public static Rectangle[] PlanBlocks((double X, double Y)[] route, double radius, int maxSize, int limit)
    {
        var extent = Bounds(route, radius);
        var blocks = new HashSet<(int Column, int Row)>();
        Rectangle previous = Rectangle.Empty;
        foreach (var (x, y) in Sample(route))
        {
            var next = Around(x, y, radius);
            var swept = previous.IsEmpty ? next : Rectangle.Union(previous, next);
            int lastColumn = (swept.Right - 1 - extent.Left) / maxSize;
            int lastRow = (swept.Bottom - 1 - extent.Top) / maxSize;
            for (int row = (swept.Top - extent.Top) / maxSize; row <= lastRow; row++)
                for (int column = (swept.Left - extent.Left) / maxSize; column <= lastColumn; column++)
                {
                    blocks.Add((column, row));
                    if (blocks.Count > limit)
                        throw new InvalidDataException("高细节底图超出分块上限。");
                }
            previous = next;
        }

        return blocks.OrderBy(block => block.Row).ThenBy(block => block.Column).Select(block =>
        {
            int left = extent.Left + block.Column * maxSize;
            int top = extent.Top + block.Row * maxSize;
            return new Rectangle(left, top, Math.Min(maxSize, extent.Right - left),
                Math.Min(maxSize, extent.Bottom - top));
        }).ToArray();
    }

    public static HashSet<(int X, int Y)> TileGrid((double X, double Y)[] route, double radius, int tileSize, int rows)
    {
        var tiles = new HashSet<(int X, int Y)>();
        Rectangle previous = Rectangle.Empty;
        foreach (var (x, y) in Sample(route))
        {
            var next = Around(x, y, radius);
            var swept = previous.IsEmpty ? next : Rectangle.Union(previous, next);
            int left = (int)Math.Floor(swept.Left / (double)tileSize);
            int right = (int)Math.Floor((swept.Right - 1) / (double)tileSize);
            int top = Math.Max(0, (int)Math.Floor(swept.Top / (double)tileSize));
            int bottom = Math.Min(rows - 1, (int)Math.Floor((swept.Bottom - 1) / (double)tileSize));
            for (int row = top; row <= bottom; row++)
                for (int column = left; column <= right; column++)
                    tiles.Add((column, row));
            previous = next;
        }
        return tiles;
    }

    public static bool FitsCanvas(Rectangle bounds) =>
        !bounds.IsEmpty && bounds.Width <= 16384 && bounds.Height <= 16384 &&
        (long)bounds.Width * bounds.Height <= 24_000_000;

    private static Rectangle Around(double x, double y, double radius) =>
        Rectangle.FromLTRB((int)Math.Floor(x - radius), (int)Math.Floor(y - radius),
            (int)Math.Ceiling(x + radius), (int)Math.Ceiling(y + radius));

    private static IEnumerable<(double X, double Y)> Sample(IEnumerable<(double X, double Y)> route)
    {
        (double X, double Y)? previous = null;
        foreach (var point in route)
        {
            if (previous is { } start)
            {
                double dx = point.X - start.X, dy = point.Y - start.Y;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / 32));
                for (int i = 1; i < steps; i++)
                    yield return (start.X + dx * i / steps, start.Y + dy * i / steps);
            }
            yield return point;
            previous = point;
        }
    }
}
