using System.Drawing;

namespace DjiMinimap;

internal sealed class FollowPan(PointF[] route, MapStyle style)
{
    private const float EdgeMargin = 24;
    private readonly PointF[] outline = Hull(route);

    public PointF Move(PointF previous, PointF desired, float rotation, double maxStep = double.PositiveInfinity)
    {
        double dx = desired.X - previous.X, dy = desired.Y - previous.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance < .0001) return previous;

        double x = dx / distance, y = dy / distance;
        double limit = double.NegativeInfinity;
        foreach (var point in outline)
            limit = Math.Max(limit, (point.X - previous.X) * x + (point.Y - previous.Y) * y);
        var direction = Rotate(new((float)x, (float)y), rotation);
        double reach = style.Shape == MapShape.Circle ? style.ShortRadius
            : Math.Abs(direction.X) * style.Bounds.Width / 2 + Math.Abs(direction.Y) * style.Bounds.Height / 2;
        double step = Math.Clamp(limit - reach + EdgeMargin, 0, Math.Min(distance, maxStep));
        return step >= distance ? desired : new((float)(previous.X + x * step), (float)(previous.Y + y * step));
    }

    public bool ContainsAircraft(PointF aircraft, PointF center, float rotation)
    {
        const float arrowRadius = 15; // The drawn arrow, including its outline.
        var offset = Rotate(new(aircraft.X - center.X, aircraft.Y - center.Y), rotation);
        if (style.Shape != MapShape.Circle)
            return Math.Abs(offset.X) <= style.Bounds.Width / 2 - arrowRadius &&
                Math.Abs(offset.Y) <= style.Bounds.Height / 2 - arrowRadius;
        float radius = style.ShortRadius - arrowRadius;
        return offset.X * offset.X + offset.Y * offset.Y <= radius * radius;
    }

    internal static PointF Rotate(PointF value, float rotation)
    {
        double angle = rotation * Math.PI / 180;
        double c = Math.Cos(angle), s = Math.Sin(angle);
        return new((float)(value.X * c - value.Y * s), (float)(value.X * s + value.Y * c));
    }

    private static PointF[] Hull(PointF[] route)
    {
        var points = route.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (points.Length < 3) return points;
        var lower = Half(points);
        var upper = Half(points.Reverse());
        return lower.Take(lower.Count - 1).Concat(upper.Take(upper.Count - 1)).ToArray();

        static List<PointF> Half(IEnumerable<PointF> points)
        {
            var result = new List<PointF>();
            foreach (var p in points)
            {
                while (result.Count >= 2 && Cross(result[^2], result[^1], p) <= 0)
                    result.RemoveAt(result.Count - 1);
                result.Add(p);
            }
            return result;
        }

        static double Cross(PointF a, PointF b, PointF c) =>
            (double)(b.X - a.X) * (c.Y - a.Y) - (double)(b.Y - a.Y) * (c.X - a.X);
    }
}
