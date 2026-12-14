using System.Drawing;

namespace DjiMinimap;

// Geometry is in client pixels. Round shared edges once to avoid seams at fractional DPI.
internal readonly record struct WorkspaceGeometry(Rectangle Toolbar, Rectangle Stage, Rectangle Inspector, Rectangle Footer)
{
    internal static WorkspaceGeometry Fit(Size client, int dpi, bool open, int tasks)
    {
        int D(int units) => (int)Math.Round(units * dpi / 96d);
        int w = client.Width, h = client.Height;
        int top = D(52), bottom = D(32 + tasks * 36);
        int side = open ? Math.Clamp(w / 4, D(324), D(384)) : 0;
        int body = Math.Max(1, h - top - bottom - 2);
        return new(new(0, 0, w, top), new(0, top + 1, Math.Max(1, w - side - (open ? 1 : 0)), body),
            new(w - side, top + 1, side, body), new(0, h - bottom, w, bottom));
    }
}

internal readonly record struct StageGeometry(Rectangle FileName, Rectangle Format, Rectangle Preview,
    Rectangle Seek, Rectangle Play, Rectangle Time, Rectangle In, Rectangle Out, Rectangle Reset, Rectangle Range)
{
    internal static StageGeometry Fit(Size client, int dpi)
    {
        int D(int units) => (int)Math.Round(units * dpi / 96d);
        int w = client.Width, h = client.Height, inset = D(16);
        bool compact = w < D(650);
        int y = h - D(compact ? 140 : 94);
        int info = w >= D(480) ? Math.Min(D(360), w - D(188)) : 0;
        int x = compact ? inset : w - inset - D(262);
        int row = y + D(compact ? 76 : 38);
        int timeLeft = inset + D(88);
        int timeRight = compact ? w - inset : x - D(6);
        return new(
            new(inset, 0, Math.Max(1, w - inset * 2 - info), D(38)),
            new(w - inset - info, 0, info, D(38)),
            new(0, D(38), w, Math.Max(1, y - D(38))),
            new(inset, y, Math.Max(1, w - inset * 2), D(32)),
            new(inset, y + D(38), D(78), D(32)),
            new(timeLeft, y + D(38), Math.Max(1, timeRight - timeLeft), D(32)),
            new(x, row, D(78), D(32)),
            new(x + D(84), row, D(78), D(32)),
            new(x + D(168), row, D(94), D(32)),
            new(inset, row + D(33), Math.Max(1, w - 2 * inset), D(22)));
    }
}

internal readonly record struct ButtonContent(Rectangle Icon, Rectangle Text)
{
    internal static ButtonContent Fit(Size client, int dpi, int measuredText, bool icon)
    {
        int D(int n) => (int)Math.Round(n * dpi / 96d);
        int side = Math.Min(D(16), Math.Min(client.Width, client.Height));
        int margin = Math.Min(D(3), client.Width / 2);
        int gap = D(7);
        if (measuredText <= 0)
            return new(new((client.Width - side) / 2, (client.Height - side) / 2, side, side), Rectangle.Empty);
        int available = client.Width - 2 * margin;
        // Drop the optional icon before shortening the label. Text always clips inside its own box.
        if (!icon || measuredText + side + gap > available)
            return new(Rectangle.Empty, new(margin, 0, available, client.Height));
        int x = (client.Width - side - gap - measuredText) / 2;
        return new(new(x, (client.Height - side) / 2, side, side), new(x + side + gap, 0, measuredText, client.Height));
    }
}

internal readonly record struct PreviewGeometry(RectangleF Source, RectangleF Destination)
{
    internal static PreviewGeometry Fit(Size client, int dpi, RectangleF map)
    {
        var source = MapStyle.PaddedBounds(map);
        float padding = 24 * dpi / 96f;
        float scale = Math.Min(Math.Max(1, client.Width - padding) / source.Width,
            Math.Max(1, client.Height - padding) / source.Height);
        float w = source.Width * scale, h = source.Height * scale;
        return new(source, new((client.Width - w) / 2, (client.Height - h) / 2, w, h));
    }
}

internal static class VideoOverlayGeometry
{
    internal static RectangleF Place(RectangleF video, SizeF source, int preset, PointF custom)
    {
        if (video.Width <= 0 || video.Height <= 0 || source.Width <= 0 || source.Height <= 0)
            return RectangleF.Empty;

        float scale = Math.Min(video.Width * .27f / source.Width, video.Height * .40f / source.Height);
        float width = source.Width * scale;
        float height = source.Height * scale;
        float marginX = video.Width * .025f;
        float marginY = video.Height * .04f;
        float x = preset switch
        {
            1 or 3 => video.Right - width - marginX,
            4 => video.Left + (video.Width - width) * Normalize(custom.X),
            _ => video.Left + marginX
        };
        float y = preset switch
        {
            2 or 3 => video.Top + marginY,
            4 => video.Top + (video.Height - height) * Normalize(custom.Y),
            _ => video.Bottom - height - marginY
        };
        return new(x, y, width, height);
    }

    internal static PointF Position(RectangleF video, SizeF overlay, PointF topLeft) => new(
        Normalize((topLeft.X - video.Left) / (video.Width - overlay.Width)),
        Normalize((topLeft.Y - video.Top) / (video.Height - overlay.Height)));

    internal static float Normalize(float value) => float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
