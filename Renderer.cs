using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DjiMinimap;

internal sealed class Renderer : IDisposable
{
    private const int Size = MapView.Size;
    private static readonly Color Mint = Color.FromArgb(93, 255, 208);
    private static readonly Color Night = Color.FromArgb(15, 30, 40);
    private readonly PointF[] points;
    private readonly Sample[] samples;
    private readonly Bitmap background;
    private readonly GraphicsPath completed = new();
    private readonly GraphicsPath entireRoute = new();
    private readonly GraphicsPath mask = new();
    private readonly bool following;
    private readonly FollowCamera camera;
    private static readonly PointF CanvasCenter = new(Size / 2f, Size / 2f);
    private readonly FollowTrack? followTrack;
    private readonly MapStyle style;
    private readonly MapSource mapSource;
    private readonly string extraAttribution;
    private AttributionLayer? attribution;
    internal RectangleF MapBounds => style.Bounds;
    public MapPatch? FollowMap { private get; set; }
    private readonly OsmLiveTiles? liveTiles;
    private readonly MapPatch? wideMap;
    private int drawn;
    private int pathAnchor;
    private readonly float[] headings;
    private readonly CameraOverlay? overlay;
    private readonly double pixelsPerMeter;

    public Renderer(Flight flight, MapResult map, int resolution, PointF adjustment, MotionSettings motion, FollowCamera camera, MapStyle style, bool constrained, float panDeadZone, CameraOverlay? overlay = null)
    {
        this.overlay = overlay;
        pixelsPerMeter = map.View.PixelsPerMeter;
        following = map.View.Following;
        this.camera = following ? camera : default;
        this.style = style;
        mapSource = map.Source;
        extraAttribution = map.ExtraAttribution;
        FollowMap = map.FollowMap;
        wideMap = map.WideMap;
        liveTiles = map.LiveTiles;
        var bounds = style.Bounds;
        if (style.Shape == MapShape.Circle) mask.AddEllipse(bounds);
        else mask.AddRectangle(bounds);
        samples = flight.Samples;
        points = map.View.Route();
        Motion.SmoothRoute(points, samples, motion.Route, map.View.PixelsPerMeter);
        if (map.Source == MapSource.Amap && adjustment != PointF.Empty)
            for (int i = 0; i < points.Length; i++)
                points[i] += new SizeF(adjustment);
        if (following)
        {
            PointF anchorPoint = points[0];
            foreach (var point in points)
            {
                float dx = point.X - anchorPoint.X, dy = point.Y - anchorPoint.Y;
                if (dx * dx + dy * dy < .16f) continue;
                entireRoute.AddLine(anchorPoint, point);
                anchorPoint = point;
            }
            if (anchorPoint != points[^1]) entireRoute.AddLine(anchorPoint, points[^1]);
        }
        headings = motion.Heading == SmoothingLevel.Off
            ? RawHeadings(points)
            : Motion.SmoothedHeadings(points, samples, motion.Heading, map.View.PixelsPerMeter);

        if (following)
            followTrack = new FollowTrack(points, samples, map.View.PixelsPerMeter, camera, style, CanvasCenter, constrained, panDeadZone);

        background = new Bitmap(resolution, resolution, PixelFormat.Format32bppPArgb);
        using var square = new Bitmap(Size, Size, PixelFormat.Format32bppPArgb);
        if (!following)
        using (var g = Graphics.FromImage(square))
        {
            g.Clear(Night);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (map.Image is not null)
            {
                g.DrawImageUnscaled(map.Image, 0, 0);
                using var shade = new SolidBrush(Color.FromArgb(116, Night));
                g.FillRectangle(shade, 0, 0, Size, Size);
            }
            else
            {
                using var grid = new Pen(Color.FromArgb(34, 83, 94), 1);
                for (int i = 16; i < Size; i += 32)
                {
                    g.DrawLine(grid, i, 0, i, Size);
                    g.DrawLine(grid, 0, i, Size, i);
                }
                g.DrawEllipse(grid, 56, 56, 400, 400);
                g.DrawEllipse(grid, 120, 120, 272, 272);
            }
            using var outline = MakePen(Color.FromArgb(200, 12, 22, 29), 8);
            using var path = MakePen(Color.FromArgb(223, 125, 160, 168), 4);
            g.DrawLines(outline, points);
            g.DrawLines(path, points);
        }

        using var graphics = Graphics.FromImage(background);
        Prepare(graphics, resolution);
        using var texture = new TextureBrush(square);
        if (!following) graphics.FillPath(texture, mask);
        if (style.ShowNorth && !this.camera.HeadingUp)
        {
            using var label = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
            using var white = new SolidBrush(Color.FromArgb(230, 224, 251, 250));
            using var center = new StringFormat { Alignment = StringAlignment.Center };
            graphics.DrawString("N", label, white, new PointF(256, bounds.Top + 16), center);
            float y = bounds.Top + 36;
            PointF[] northArrow = [new(256, y), new(251, y + 8), new(261, y + 8)];
            graphics.FillPolygon(white, northArrow);
        }
        SetCredit(style.Attribution);
    }

    internal void SetCredit(AttributionStyle options, MapSource? sampleSource = null, string? extra = null)
    {
        var next = mapSource == MapSource.Grid && sampleSource is null ? null :
            new AttributionLayer(mapSource, extra ?? extraAttribution, style, camera.HeadingUp, background.Width, options, sampleSource);
        attribution?.Dispose();
        attribution = next;
    }

    public void Draw(Graphics g, Bitmap frame, double time, bool fullRoute = false)
    {
        if (!following) g.DrawImageUnscaled(background, 0, 0);
        var state = g.Save();
        Prepare(g, background.Width);
        g.SetClip(mask, CombineMode.Intersect);
        var (index, marker, cameraHeading, pose) = Locate(time, fullRoute);
        if (index < drawn)
        {
            completed.Reset();
            drawn = 0;
            pathAnchor = 0;
        }
        for (; drawn < index; drawn++)
        {
            int candidate = drawn + 1;
            float dx = points[candidate].X - points[pathAnchor].X;
            float dy = points[candidate].Y - points[pathAnchor].Y;
            if (dx * dx + dy * dy < .16f) continue;
            completed.AddLine(points[pathAnchor], points[candidate]);
            pathAnchor = candidate;
        }
        if (following)
        {
            DrawFollowingMap(g, marker, pose);
            ApplyCamera(g, marker, pose);
        }
        var logFrame = overlay?.Log.At(time + overlay.Offset);
        var (overlayMarker, overlayCourse) = (marker, cameraHeading);
        if (fullRoute && overlay is { Visible: true })
        {
            var current = Locate(time, false);
            (overlayMarker, overlayCourse) = (current.Marker, current.Heading);
        }
        float aircraftHeading = (float)(logFrame?.AircraftYaw ?? overlayCourse);
        DrawCameraOverlay(g, logFrame, overlayMarker, aircraftHeading, pose);
        if (following)
        {
            if (entireRoute.PointCount > 0)
            {
                using var outline = MakePen(Color.FromArgb(200, 12, 22, 29), 8);
                using var path = MakePen(Color.FromArgb(223, 125, 160, 168), 4);
                g.DrawPath(outline, entireRoute);
                g.DrawPath(path, entireRoute);
            }
        }
        using var glow = MakePen(Color.FromArgb(88, Mint), 9);
        using var line = MakePen(Mint, 4);
        if (completed.PointCount > 0)
        {
            g.DrawPath(glow, completed);
            g.DrawPath(line, completed);
        }
        if (points[pathAnchor] != marker) g.DrawLine(line, points[pathAnchor], marker);
        DrawDot(g, points[0], Mint, 5);
        DrawDot(g, points[^1], Color.White, 5);
        if (!fullRoute)
        {
            g.TranslateTransform(marker.X, marker.Y);
            g.RotateTransform(aircraftHeading);
            if (following && pose.Scale != 1) g.ScaleTransform(1 / pose.Scale, 1 / pose.Scale);
            PointF[] arrow = [new(0, -13), new(9, 9), new(0, 5), new(-9, 9)];
            using var brush = new SolidBrush(Mint);
            using var border = MakePen(Night, 3);
            g.FillPolygon(brush, arrow);
            g.DrawPolygon(border, arrow);
        }
        g.Restore(state);
        if (following)
        {
            g.DrawImageUnscaled(background, 0, 0);
            if (style.ShowNorth && camera.HeadingUp) DrawNorth(g, pose.Rotation);
        }
        attribution?.Draw(g, frame);
        if (style.BorderWidth > 0)
        {
            var frameState = g.Save();
            Prepare(g, background.Width);
            using var border = new Pen(style.BorderColor, style.BorderWidth) { LineJoin = LineJoin.Round };
            g.DrawPath(border, mask);
            g.Restore(frameState);
        }
    }

    private void DrawCameraOverlay(Graphics g, CameraFrame? sample, PointF origin, float aircraftHeading, FollowPose pose)
    {
        if (overlay is not { Visible: true } settings || sample is not { } frame ||
            settings.ResolveYaw(frame, aircraftHeading) is not double yaw)
            return;
        using var fill = new SolidBrush(Color.FromArgb(54, 255, 202, 104));
        using var outline = MakePen(Color.FromArgb(170, 255, 202, 104), 1.4f);
        if (settings.Ground)
        {
            // Intersect the ground frustum with the viewport. The map mask then clips
            // the rotated rectangle or circle, including coverage that reaches the horizon.
            var visible = following ? VisibleBounds(pose) : style.Bounds;
            visible.Inflate(2, 2);
            var groundBounds = new RectangleF((float)((visible.Left - origin.X) / pixelsPerMeter),
                (float)((visible.Top - origin.Y) / pixelsPerMeter),
                (float)(visible.Width / pixelsPerMeter), (float)(visible.Height / pixelsPerMeter));
            var footprint = CameraOverlay.Footprint(frame, yaw, settings.Horizontal, settings.Vertical, groundBounds);
            if (footprint is null) return;
            for (int i = 0; i < footprint.Length; i++)
                footprint[i] = new(origin.X + (float)(footprint[i].X * pixelsPerMeter),
                    origin.Y + (float)(footprint[i].Y * pixelsPerMeter));
            g.FillPolygon(fill, footprint);
            g.DrawPolygon(outline, footprint);
        }
        else
        {
            float radius = (float)Math.Clamp(settings.SectorRange * pixelsPerMeter, 1, 1024);
            var bounds = new RectangleF(origin.X - radius, origin.Y - radius, 2 * radius, 2 * radius);
            float sweep = (float)settings.Horizontal;
            float start = (float)Math.IEEERemainder(yaw, 360) - 90 - sweep / 2;
            using var wedge = new GraphicsPath();
            wedge.AddPie(bounds.X, bounds.Y, bounds.Width, bounds.Height, start, sweep);
            g.FillPath(fill, wedge);
            g.DrawPath(outline, wedge);
        }
    }

    public HashSet<(int X, int Y)> RequiredTiles(MapView view, int firstFrame, int frameCount, double fps, double delay, CancellationToken ct)
    {
        var result = new HashSet<(int X, int Y)>();
        Rectangle previous = default;
        for (int frame = 0; frame < frameCount; frame++)
        {
            ct.ThrowIfCancellationRequested();
            var range = LiveTileWindow.Cells(view, VisibleBounds(Locate((firstFrame + frame) / fps - delay, false).Pose));
            if (range == previous) continue;
            previous = range;
            for (int y = range.Top; y < range.Bottom; y++)
                for (int x = range.Left; x < range.Right; x++)
                    result.Add((x, y));
        }
        return result;
    }

    private (int Index, PointF Marker, float Heading, FollowPose Pose) Locate(double time, bool fullRoute)
    {
        int lower = 0, upper = samples.Length;
        while (lower < upper)
        {
            int mid = (lower + upper) / 2;
            if (samples[mid].Time <= time) lower = mid + 1;
            else upper = mid;
        }
        int index = Math.Max(0, lower - 1);
        if (fullRoute) index = points.Length - 1;
        int next = Math.Min(index + 1, points.Length - 1);
        double span = samples[next].Time - samples[index].Time;
        float amount = span > 0 ? (float)Math.Clamp((time - samples[index].Time) / span, 0, 1) : 0;
        PointF marker = new(points[index].X + (points[next].X - points[index].X) * amount,
            points[index].Y + (points[next].Y - points[index].Y) * amount);
        float heading = headings[index] + Motion.ShortestTurn(headings[index], headings[next]) * amount;
        float cameraHeading = followTrack?.Heading(index, next, amount) ?? heading;
        FollowPose pose = followTrack?.Pose(camera, marker, CanvasCenter, index, next, amount)
            ?? camera.Place(marker, CanvasCenter, cameraHeading);
        return (index, marker, cameraHeading, pose);
    }

    private static float[] RawHeadings(PointF[] points)
    {
        var headings = new float[points.Length];
        int anchor = 0;
        for (int i = 1; i < points.Length; i++)
        {
            float dx = points[i].X - points[anchor].X, dy = points[i].Y - points[anchor].Y;
            headings[i] = headings[i - 1];
            if (dx * dx + dy * dy < .36f) continue;
            headings[i] = (float)(Math.Atan2(dx, -dy) * 180 / Math.PI);
            if (anchor == 0) Array.Fill(headings, headings[i], 0, i);
            anchor = i;
        }
        return headings;
    }

    private void DrawFollowingMap(Graphics g, PointF aircraft, FollowPose pose)
    {
        using var fill = new SolidBrush(Night);
        g.FillPath(fill, mask);
        RectangleF visible = VisibleBounds(pose);
        var screen = g.Save();
        ApplyCamera(g, aircraft, pose);
        var raster = (pose.Wide ? wideMap : null) ?? liveTiles?.Frame(visible) ?? FollowMap;
        if (raster is { } map)
        {
            var shown = RectangleF.Intersect(visible, map.Bounds);
            if (shown.Width > 0 && shown.Height > 0)
            {
                float sx = map.Image.Width / map.Bounds.Width, sy = map.Image.Height / map.Bounds.Height;
                var source = new RectangleF((shown.X - map.Bounds.X) * sx, (shown.Y - map.Bounds.Y) * sy,
                    shown.Width * sx, shown.Height * sy);
                g.DrawImage(map.Image, shown, source, GraphicsUnit.Pixel);
            }
        }
        else
        {
            using var grid = new Pen(Color.FromArgb(34, 83, 94), 1);
            for (float x = MathF.Ceiling(visible.Left / 32) * 32; x < visible.Right; x += 32)
                g.DrawLine(grid, x, visible.Top, x, visible.Bottom);
            for (float y = MathF.Ceiling(visible.Top / 32) * 32; y < visible.Bottom; y += 32)
                g.DrawLine(grid, visible.Left, y, visible.Right, y);
        }
        g.Restore(screen);
        if (raster is not null)
        {
            using var shade = new SolidBrush(Color.FromArgb(116, Night));
            g.FillPath(shade, mask);
        }
    }

    private RectangleF VisibleBounds(FollowPose pose)
    {
        PointF mapCenter = pose.ViewCenter;
        float rotation = pose.Rotation;
        RectangleF visible;
        if (rotation == 0 || style.Shape == MapShape.Circle)
        {
            visible = style.Bounds;
            visible.Offset(mapCenter.X - Size / 2f, mapCenter.Y - Size / 2f);
        }
        else
        {
            var bounds = style.Bounds;
            double radians = rotation * Math.PI / 180;
            float cosine = (float)Math.Abs(Math.Cos(radians)), sine = (float)Math.Abs(Math.Sin(radians));
            float width = bounds.Width * cosine + bounds.Height * sine;
            float height = bounds.Width * sine + bounds.Height * cosine;
            visible = new(mapCenter.X - width / 2, mapCenter.Y - height / 2, width, height);
        }
        if (pose.Scale != 1)
            visible = new(mapCenter.X - visible.Width / (2 * pose.Scale), mapCenter.Y - visible.Height / (2 * pose.Scale),
                visible.Width / pose.Scale, visible.Height / pose.Scale);
        return visible;
    }

    private static void ApplyCamera(Graphics g, PointF aircraft, FollowPose pose)
    {
        g.TranslateTransform(pose.Anchor.X, pose.Anchor.Y);
        if (pose.Rotation != 0) g.RotateTransform(pose.Rotation);
        if (pose.Scale != 1) g.ScaleTransform(pose.Scale, pose.Scale);
        g.TranslateTransform(-aircraft.X, -aircraft.Y);
    }

    private void DrawNorth(Graphics g, float rotation)
    {
        var state = g.Save();
        Prepare(g, background.Width);
        float orbit = style.ShortRadius - 45;
        if (attribution != null) orbit = AttributionStyle.NorthRadius(orbit, attribution.Bounds);
        PointF offset = FollowCamera.Direction(rotation, orbit);
        float x = Size / 2f + offset.X, y = Size / 2f + offset.Y;
        using var fill = new SolidBrush(Color.FromArgb(220, Night));
        using var ink = new SolidBrush(Color.FromArgb(235, 224, 251, 250));
        using var font = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.FillEllipse(fill, x - 11, y - 11, 22, 22);
        g.DrawString("N", font, ink, new PointF(x, y), centered);
        g.Restore(state);
    }

    private static void Prepare(Graphics g, int resolution)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.ScaleTransform(resolution / (float)Size, resolution / (float)Size);
    }

    private static Pen MakePen(Color color, float width) => new(color, width)
    {
        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
    };

    private static void DrawDot(Graphics g, PointF point, Color color, int radius)
    {
        using var shadow = new SolidBrush(Night);
        using var fill = new SolidBrush(color);
        g.FillEllipse(shadow, point.X - radius - 2, point.Y - radius - 2, 2 * radius + 4, 2 * radius + 4);
        g.FillEllipse(fill, point.X - radius, point.Y - radius, 2 * radius, 2 * radius);
    }

    public void Dispose()
    {
        attribution?.Dispose();
        background.Dispose();
        completed.Dispose();
        entireRoute.Dispose();
        mask.Dispose();
    }
}
