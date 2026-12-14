using System.Drawing;

namespace DjiMinimap;

internal readonly record struct FollowPose(PointF Anchor, PointF ViewCenter, float Rotation, float Scale = 1, bool Wide = false);

internal readonly record struct FollowCamera(bool HeadingUp, MapStyle Style, float RearFraction, bool AltitudeZoom = false)
{
    public float MaximumRearOffset
    {
        get
        {
            var safe = Style.SafeHalfExtent;
            return RearFraction * (HeadingUp || Style.Shape == MapShape.Circle ? safe.Height
                : MathF.Sqrt(safe.Width * safe.Width + safe.Height * safe.Height));
        }
    }

    public FollowPose Place(PointF aircraft, PointF screenCenter, float heading, float scale = 1)
    {
        float rotation = HeadingUp ? -heading : 0;
        if (RearFraction == 0) return new(screenCenter, aircraft, rotation, scale);

        var direction = Direction(heading, 1);
        var safe = Style.SafeHalfExtent;
        float maxDistance = HeadingUp || Style.Shape == MapShape.Circle ? safe.Height
            : MathF.Min(safe.Width / MathF.Abs(direction.X), safe.Height / MathF.Abs(direction.Y));
        float distance = maxDistance * RearFraction;
        var forward = new PointF(direction.X * distance, direction.Y * distance);
        var anchor = HeadingUp ? new PointF(screenCenter.X, screenCenter.Y + distance)
            : new PointF(screenCenter.X - forward.X, screenCenter.Y - forward.Y);
        return new(anchor, CenterOn(aircraft, screenCenter, anchor, rotation, scale), rotation, scale);
    }

    // Adapted from OpenLayers v10.6.1 View.calculateCenterOn.
    // Work in projected pixels with Y increasing downward, at unit resolution.
    internal static PointF CenterOn(PointF coordinate, PointF screenCenter, PointF anchor, float rotation, float scale = 1)
    {
        var shiftOnScreen = new PointF(screenCenter.X - anchor.X, screenCenter.Y - anchor.Y);
        PointF shiftInMap = FollowPan.Rotate(shiftOnScreen, -rotation);
        return new(coordinate.X + shiftInMap.X / scale, coordinate.Y + shiftInMap.Y / scale);
    }

    public static PointF Direction(float heading, float distance)
    {
        double angle = heading * Math.PI / 180;
        return new((float)(Math.Sin(angle) * distance), (float)(-Math.Cos(angle) * distance));
    }
}
