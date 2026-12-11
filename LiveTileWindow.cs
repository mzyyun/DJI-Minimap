using System.Drawing;

namespace DjiMinimap;

internal static class LiveTileWindow
{
    public static Rectangle Cells(MapView view, RectangleF visible)
    {
        double nativeX = view.X * view.Scale, nativeY = view.Y * view.Scale;
        double nativePerPixel = view.Scale / view.RouteScale;
        int edge = 1 << view.Zoom;
        int left = (int)Math.Floor((nativeX + (visible.Left - 256) * nativePerPixel) / 256);
        int top = (int)Math.Floor((nativeY + (visible.Top - 256) * nativePerPixel) / 256);
        int right = (int)Math.Ceiling((nativeX + (visible.Right - 256) * nativePerPixel) / 256);
        int bottom = (int)Math.Ceiling((nativeY + (visible.Bottom - 256) * nativePerPixel) / 256);
        return Rectangle.FromLTRB(left, Math.Clamp(top, 0, edge), right, Math.Clamp(bottom, 0, edge));
    }

    public static int WrapColumn(int x, int zoom)
    {
        int width = 1 << zoom;
        return (x % width + width) % width;
    }
}
