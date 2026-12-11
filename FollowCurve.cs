using System.Drawing;

namespace DjiMinimap;

internal sealed class FollowCurve
{
    public const float MaximumCorrection = 4;
    private readonly PointF[] original;
    private readonly double[] distance;
    private readonly PointF[] knots;
    private readonly double step;
    private readonly double correction;
    private readonly double tangentSpan;

    public FollowCurve(PointF[] route, double pixelsPerMeter)
    {
        original = route;
        distance = new double[route.Length];
        for (int i = 1; i < route.Length; i++)
            distance[i] = distance[i - 1] + Length(route[i].X - route[i - 1].X, route[i].Y - route[i - 1].Y);
        correction = Math.Min(2 * pixelsPerMeter, MaximumCorrection);
        tangentSpan = 5 * pixelsPerMeter;
        if (distance[^1] <= 0)
        {
            knots = [route[0]];
            return;
        }

        int segments = (int)Math.Clamp(Math.Ceiling(distance[^1] / (2 * pixelsPerMeter)), 1, 200_000);
        step = distance[^1] / segments;
        var uniform = new PointF[segments + 1];
        int index = 0;
        for (int i = 0; i < segments; i++)
        {
            double target = i * step;
            while (index + 1 < distance.Length && distance[index + 1] <= target) index++;
            uniform[i] = Interpolate(route[index], route[index + 1],
                (float)((target - distance[index]) / (distance[index + 1] - distance[index])));
        }
        uniform[^1] = route[^1];

        knots = (PointF[])uniform.Clone();
        for (int i = 1; i < segments; i++)
        {
            var a = uniform[Math.Max(0, i - 2)];
            var b = uniform[i - 1];
            var c = uniform[i];
            var d = uniform[i + 1];
            var e = uniform[Math.Min(segments, i + 2)];
            knots[i] = Limit(c, new((a.X + 4 * b.X + 6 * c.X + 4 * d.X + e.X) / 16,
                (a.Y + 4 * b.Y + 6 * c.Y + 4 * d.Y + e.Y) / 16));
        }
    }

    public PointF Position(int index) => index == 0 || index == original.Length - 1
        ? original[index] : Limit(original[index], At(distance[index]));

    public float? Heading(int index)
    {
        if (knots.Length == 1) return null;
        var before = At(Math.Max(0, distance[index] - tangentSpan));
        var after = At(Math.Min(distance[^1], distance[index] + tangentSpan));
        float dx = after.X - before.X, dy = after.Y - before.Y;
        return Length(dx, dy) < tangentSpan / 5 ? null : (float)(Math.Atan2(dx, -dy) * 180 / Math.PI);
    }

    private PointF At(double length)
    {
        if (knots.Length == 1 || length <= 0) return knots[0];
        if (length >= distance[^1]) return knots[^1];
        double position = length / step;
        int i = Math.Min((int)position, knots.Length - 2);
        float t = (float)(position - i);
        var a = knots[Math.Max(0, i - 1)];
        var b = knots[i];
        var c = knots[i + 1];
        var d = knots[Math.Min(knots.Length - 1, i + 2)];
        return new(Cubic(a.X, b.X, c.X, d.X, t), Cubic(a.Y, b.Y, c.Y, d.Y, t));

        static float Cubic(float a, float b, float c, float d, float t) =>
            b + .5f * t * ((c - a) + t * ((2 * a - 5 * b + 4 * c - d) + t * (3 * b - a - 3 * c + d)));
    }

    private PointF Limit(PointF originalPoint, PointF candidate)
    {
        double length = Length(candidate.X - originalPoint.X, candidate.Y - originalPoint.Y);
        return length <= correction ? candidate : Interpolate(originalPoint, candidate, (float)(correction / length));
    }

    private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);

    internal static PointF Interpolate(PointF a, PointF b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
