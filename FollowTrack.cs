using System.Drawing;

namespace DjiMinimap;

internal sealed class FollowTrack
{
    private const double ResponseSeconds = .65;
    private const float MaxTurnSpeed = 50;
    private const float StartTurn = 3;
    private const float StopTurn = 1.25f;
    private const float ResumeSpeed = 120;
    internal const float RearFollowSpeed = 72;
    public const int DefaultPanDeadZone = 8;
    public const int MaximumPanDeadZone = 24;
    private const double PanResponseSeconds = .22;
    private const float MaximumAxisLag = 28;
    public static readonly float MaximumPanLag = MaximumAxisLag * MathF.Sqrt(2);
    private readonly float[] headings;
    private readonly PointF[] centers;
    private readonly bool constrained;
    private readonly float[]? scales;
    private readonly bool[]? wide;
    internal const float MinimumAltitudeScale = .5f;
    internal const float MaximumAltitudeScale = 2f;

    internal static float AltitudeScale(double? altitude) =>
        (float)(100 / Math.Clamp(altitude ?? 100, 50, 200));

    public FollowTrack(PointF[] path, Sample[] samples, double pixelsPerMeter, FollowCamera camera,
        MapStyle style, PointF screenCenter, bool constrained, float panDeadZone = DefaultPanDeadZone)
    {
        this.constrained = constrained;
        var curve = new FollowCurve(path, pixelsPerMeter);
        headings = new float[path.Length];
        centers = new PointF[path.Length];
        var pan = constrained ? new FollowPan(path, style) : null;
        int before = 0, after = 0, firstReliable = -1;
        bool turning = false;
        for (int i = 0; i < path.Length; i++)
        {
            double time = samples[i].Time;
            while (before + 1 < i && samples[before + 1].Time < time - .65) before++;
            while (after + 1 < path.Length && samples[after].Time < time + .65) after++;
            float dx = path[after].X - path[before].X, dy = path[after].Y - path[before].Y;
            float? target = dx * dx + dy * dy >= Math.Pow(.8 * pixelsPerMeter, 2) ? curve.Heading(i) : null;
            float heading = i == 0 ? 0 : headings[i - 1];
            if (target is float next)
            {
                if (firstReliable < 0)
                {
                    firstReliable = i;
                    heading = next;
                    Array.Fill(headings, heading, 0, i);
                }
                else
                {
                    float difference = Motion.ShortestTurn(heading, next);
                    turning = Math.Abs(difference) > (turning ? StopTurn : StartTurn);
                    if (turning)
                    {
                        double dt = time - samples[i - 1].Time;
                        float limit = (float)(MaxTurnSpeed * dt);
                        float eased = difference * (float)(1 - Math.Exp(-dt / ResponseSeconds));
                        heading = MathF.IEEERemainder(heading + Math.Clamp(eased, -limit, limit), 360);
                    }
                }
            }
            headings[i] = heading;
        }

        if (camera.AltitudeZoom)
        {
            scales = new float[path.Length];
            wide = new bool[path.Length];
            scales[0] = AltitudeScale(samples[0].RelativeAltitude);
            wide[0] = scales[0] < .72f;
            for (int i = 1; i < path.Length; i++)
            {
                float next = AltitudeScale(samples[i].RelativeAltitude);
                float previous = scales[i - 1];
                double dt = samples[i].Time - samples[i - 1].Time;
                scales[i] = Math.Abs(next - previous) <= .015f ? previous :
                    previous + (next - previous) * (float)(1 - Math.Exp(-dt / 1.2));
                wide[i] = wide[i - 1] ? scales[i] < .80f : scales[i] < .68f;
            }
        }

        double maxSpeed = camera.RearFraction > 0 ? RearFollowSpeed : double.PositiveInfinity;
        var targets = new FollowPose[path.Length];
        for (int i = 0; i < path.Length; i++)
        {
            var target = camera.Place(curve.Position(i), screenCenter, headings[i], scales?[i] ?? 1);
            if (i > 0)
            {
                double dt = samples[i].Time - samples[i - 1].Time;
                PointF center = StabilizeCenter(targets[i - 1].ViewCenter, target.ViewCenter, dt, panDeadZone, maxSpeed, target.Rotation);
                target = target with { ViewCenter = center };
            }
            targets[i] = target;
        }

        centers[0] = targets[0].ViewCenter;
        bool limited = false;
        for (int i = 1; i < path.Length; i++)
        {
            var ideal = targets[i];
            double dt = samples[i].Time - samples[i - 1].Time;
            double maxStep = (limited ? Math.Min(ResumeSpeed, maxSpeed) : maxSpeed) * dt;
            var candidate = pan is null ? ideal.ViewCenter
                : pan.Move(centers[i - 1], ideal.ViewCenter, ideal.Rotation, maxStep, ideal.Scale);
            // Keep every boundary-limited position, including during playback interpolation.
            centers[i] = candidate;
            limited = candidate != ideal.ViewCenter;
        }
    }

    internal static PointF StabilizeCenter(PointF center, PointF target, double dt, float deadZone,
        double maxSpeed = double.PositiveInfinity, float rotation = 0)
    {
        // Adapted from the independent drag margins and position smoothing
        // in Godot 4.4 Camera2D. Use screen axes for a rotating map.
        var difference = FollowPan.Rotate(new(target.X - center.X, target.Y - center.Y), rotation);
        double response = 1 - Math.Exp(-dt / PanResponseSeconds);
        double maxLag = Math.Min(MaximumAxisLag, deadZone + 9);
        float x = AdvanceAxis(difference.X), y = AdvanceAxis(difference.Y);
        if (x == 0 && y == 0) return center;

        double distance = Math.Sqrt(x * x + y * y);
        float fraction = (float)Math.Min(1, maxSpeed * dt / distance);
        // A tight viewport can turn normal flight speed into hundreds of pixels per second.
        // Allow the camera to exceed its smoothing speed only enough to bound the lag.
        var shift = FollowPan.Rotate(new(
            (float)(difference.X - Math.Clamp(difference.X - x * fraction, -maxLag, maxLag)),
            (float)(difference.Y - Math.Clamp(difference.Y - y * fraction, -maxLag, maxLag))), -rotation);
        return new(center.X + shift.X, center.Y + shift.Y);

        float AdvanceAxis(float value)
        {
            float magnitude = Math.Abs(value);
            if (magnitude <= deadZone) return 0;
            float move = (float)Math.Max((magnitude - deadZone) * response, magnitude - maxLag);
            return MathF.CopySign(move, value);
        }
    }

    public float Heading(int index, int next, float fraction) =>
        headings[index] + Motion.ShortestTurn(headings[index], headings[next]) * fraction;

    public FollowPose Pose(FollowCamera camera, PointF aircraft, PointF screenCenter, int index, int next, float fraction)
    {
        var center = FollowCurve.Interpolate(centers[index], centers[next], fraction);
        float rotation = camera.HeadingUp ? -Heading(index, next, fraction) : 0;
        float scale = scales is null ? 1 : scales[index] + (scales[next] - scales[index]) * fraction;
        bool useWide = wide?[fraction >= 1 ? next : index] ?? false;
        var offset = FollowPan.Rotate(new((aircraft.X - center.X) * scale, (aircraft.Y - center.Y) * scale), rotation);
        if (!constrained && !FollowPan.ContainsOffset(camera.Style, offset))
            return camera.Place(aircraft, screenCenter, Heading(index, next, fraction), scale) with { Wide = useWide };
        return new(new(screenCenter.X + offset.X, screenCenter.Y + offset.Y), center, rotation, scale, useWide);
    }
}
