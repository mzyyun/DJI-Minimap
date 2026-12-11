using System.Drawing;

namespace DjiMinimap;

internal enum SmoothingLevel { Off, Light, Standard, Strong }

internal readonly record struct MotionSettings(SmoothingLevel Route, SmoothingLevel Heading);

internal static class Motion
{
    // Coverage includes this margin, so changing smoothing can reuse the loaded map.
    public const float MaximumScreenCorrection = 4;

    public static void SmoothRoute(PointF[] points, Sample[] samples, SmoothingLevel level, double pixelsPerMeter)
    {
        if (level == SmoothingLevel.Off) return;
        double seconds = level switch { SmoothingLevel.Light => .35, SmoothingLevel.Standard => .75, _ => 1.4 };
        double limit = Math.Min(MaximumScreenCorrection, 4 * pixelsPerMeter);
        var original = (PointF[])points.Clone();
        var integral = new (double X, double Y)[points.Length];
        for (int i = 1; i < original.Length; i++)
        {
            double halfInterval = (samples[i].Time - samples[i - 1].Time) / 2;
            integral[i] = (integral[i - 1].X + (original[i - 1].X + original[i].X) * halfInterval,
                integral[i - 1].Y + (original[i - 1].Y + original[i].Y) * halfInterval);
        }

        for (int i = 1; i < points.Length - 1; i++)
        {
            double time = samples[i].Time;
            double radius = Math.Min(seconds, Math.Min(time - samples[0].Time, samples[^1].Time - time));
            if (radius <= 1e-9) continue;
            var before = AreaAt(time - radius);
            var after = AreaAt(time + radius);
            double dx = (after.X - before.X) / (2 * radius) - original[i].X;
            double dy = (after.Y - before.Y) / (2 * radius) - original[i].Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double fraction = length > limit ? limit / length : 1;
            points[i] = new((float)(original[i].X + dx * fraction), (float)(original[i].Y + dy * fraction));
        }

        (double X, double Y) AreaAt(double time)
        {
            if (time <= samples[0].Time) return integral[0];
            if (time >= samples[^1].Time) return integral[^1];
            int index = EarlierSample(samples, time);
            double dt = time - samples[index].Time;
            var p = Interpolate(original, samples, time, index);
            return (integral[index].X + (original[index].X + p.X) * dt / 2,
                integral[index].Y + (original[index].Y + p.Y) * dt / 2);
        }
    }

    public static float[] SmoothedHeadings(PointF[] points, Sample[] samples, SmoothingLevel level, double pixelsPerMeter)
    {
        double window = level switch { SmoothingLevel.Light => .45, SmoothingLevel.Standard => .85, _ => 1.4 };
        double response = window / 2;
        var headings = new float[points.Length];
        bool hasHeading = false;
        float heading = 0;
        for (int i = 0; i < headings.Length; i++)
        {
            double time = samples[i].Time;
            double before = Math.Max(samples[0].Time, time - window);
            double after = Math.Min(samples[^1].Time, time + window);
            var a = At(points, samples, before);
            var b = At(points, samples, after);
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double minDistance = Math.Max(.8, 1.1 * (after - before)) * pixelsPerMeter;
            if (dx * dx + dy * dy >= minDistance * minDistance)
            {
                float target = (float)(Math.Atan2(dx, -dy) * 180 / Math.PI);
                if (!hasHeading)
                {
                    heading = target;
                    Array.Fill(headings, heading, 0, i);
                    hasHeading = true;
                }
                else
                {
                    double dt = time - samples[i - 1].Time;
                    heading += ShortestTurn(heading, target) * (float)(1 - Math.Exp(-dt / response));
                    heading %= 360;
                }
            }
            headings[i] = heading;
        }
        return headings;
    }

    public static float ShortestTurn(float from, float to) => MathF.IEEERemainder(to - from, 360);

    private static PointF At(PointF[] points, Sample[] samples, double time)
    {
        if (time <= samples[0].Time) return points[0];
        if (time >= samples[^1].Time) return points[^1];
        return Interpolate(points, samples, time, EarlierSample(samples, time));
    }

    private static int EarlierSample(Sample[] samples, double time)
    {
        int lo = 0, hi = samples.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (samples[mid].Time <= time) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    private static PointF Interpolate(PointF[] points, Sample[] samples, double time, int lo)
    {
        int hi = lo + 1;
        float p = (float)((time - samples[lo].Time) / (samples[hi].Time - samples[lo].Time));
        return new(points[lo].X + (points[hi].X - points[lo].X) * p,
            points[lo].Y + (points[hi].Y - points[lo].Y) * p);
    }
}
