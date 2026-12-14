using System.Numerics;

namespace DjiMinimap;

internal enum CameraYawMode { AircraftForward, MapNorth, AircraftRelative, Calibrated }

internal sealed record CameraOverlay(CameraLog Log, double Offset, bool Visible, CameraYawMode YawMode, bool Ground,
    double Horizontal, double Vertical, double SectorRange, double? YawCalibration = null)
{
    public double? ResolveYaw(CameraFrame frame, double aircraftHeading) => YawMode switch
    {
        CameraYawMode.AircraftForward => aircraftHeading,
        CameraYawMode.AircraftRelative => frame.Yaw + frame.AircraftYaw,
        CameraYawMode.Calibrated => frame.Yaw + YawCalibration,
        _ => frame.Yaw
    };

    public static double CalibrationOffset(double gimbalYaw, double aircraftYaw) =>
        Math.IEEERemainder(aircraftYaw - gimbalYaw, 360);

    // Null means the image sees no ground or the required telemetry is unavailable.
    // Positive infinity means the visible ground reaches the horizon in the flat-ground model.
    public static double? FarthestGroundDistance(CameraFrame frame, double horizontal, double vertical)
    {
        if (frame.Pitch is not double pitch || frame.Height is not double height || height <= 0) return null;
        var (forward, right, down, x, y) = Frustum(0, pitch, frame.Roll, horizontal, vertical);
        double far = 0;
        int groundCorners = 0;
        foreach (var ray in new[] { forward + x * right + y * down, forward + x * right - y * down,
            forward - x * right + y * down, forward - x * right - y * down })
        {
            if (ray.Z >= -1e-6f) continue;
            groundCorners++;
            double horizontalLength = Math.Sqrt((double)ray.X * ray.X + (double)ray.Y * ray.Y);
            far = Math.Max(far, height * horizontalLength / -ray.Z);
        }
        if (groundCorners == 0) return null;
        return groundCorners == 4 ? far : double.PositiveInfinity;
    }

    private static (Vector3 Forward, Vector3 Right, Vector3 Down, float X, float Y) Frustum(
        double yaw, double pitch, double roll, double horizontal, double vertical)
    {
        const double Rad = Math.PI / 180;
        double azimuth = yaw * Rad, p = pitch * Rad, r = roll * Rad;
        Vector3 forward = new((float)(Math.Sin(azimuth) * Math.Cos(p)), (float)(-Math.Cos(azimuth) * Math.Cos(p)), (float)Math.Sin(p));
        Vector3 right = new((float)Math.Cos(azimuth), (float)Math.Sin(azimuth), 0);
        Vector3 down = Vector3.Cross(right, forward);
        Vector3 rolledRight = right * (float)Math.Cos(r) + down * (float)Math.Sin(r);
        Vector3 rolledDown = down * (float)Math.Cos(r) - right * (float)Math.Sin(r);
        float x = (float)Math.Tan(horizontal * Rad / 2), y = (float)Math.Tan(vertical * Rad / 2);
        return (forward, rolledRight, rolledDown, x, y);
    }

    public static PointF[]? Footprint(CameraFrame frame, double yaw, double horizontal, double vertical, RectangleF groundBounds)
    {
        if (frame.Pitch is not double pitch || frame.Height is not double height || height <= 0) return null;
        var (forward, rolledRight, rolledDown, x, y) = Frustum(yaw, pitch, frame.Roll, horizontal, vertical);
        // A ground point is inside the view if its camera-space coordinates satisfy
        // the four side planes and it lies in front of the camera.
        var polygon = new List<Vector2>
        {
            new(groundBounds.Left, groundBounds.Top), new(groundBounds.Right, groundBounds.Top),
            new(groundBounds.Right, groundBounds.Bottom), new(groundBounds.Left, groundBounds.Bottom)
        };
        foreach (var plane in new[] { forward, forward * x + rolledRight, forward * x - rolledRight,
            forward * y + rolledDown, forward * y - rolledDown })
        {
            var clipped = new List<Vector2>();
            var a = polygon[^1];
            float da = Distance(a);
            foreach (var b in polygon)
            {
                float db = Distance(b);
                if ((da >= 0) != (db >= 0)) clipped.Add(Vector2.Lerp(a, b, da / (da - db)));
                if (db >= 0) clipped.Add(b);
                a = b;
                da = db;
            }
            if (clipped.Count < 3) return null;
            polygon = clipped;

            float Distance(Vector2 point) => point.X * plane.X + point.Y * plane.Y - (float)height * plane.Z;
        }
        return polygon.Select(p => new PointF(p.X, p.Y)).ToArray();
    }
}
