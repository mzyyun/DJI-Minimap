using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;

namespace DjiMinimap;

internal static class VideoFrame
{
    public static Rectangle Crop(int size, MapShape shape, bool fit)
    {
        if (!fit) return new(0, 0, size, size);
        var bounds = MapStyle.PaddedBounds(MapStyle.BoundsFor(shape));
        // Round the inset down, then remove it symmetrically so both dimensions stay even.
        int x = (int)Math.Floor(bounds.Left * size / 512d);
        int y = (int)Math.Floor(bounds.Top * size / 512d);
        return new(x, y, size - 2 * x, size - 2 * y);
    }

    // The renderer still uses the full square coordinate system. Pack only the visible rows
    // into the reusable encoder buffer, without rescaling, cloning or changing alpha.
    public static void CopyBgra(IntPtr scan0, int stride, Rectangle crop, byte[] data)
    {
        int rowBytes = crop.Width * 4;
        var first = IntPtr.Add(scan0, crop.Y * stride + crop.X * 4);
        if (stride == rowBytes)
            Marshal.Copy(first, data, 0, rowBytes * crop.Height);
        else
            for (int row = 0; row < crop.Height; row++)
                Marshal.Copy(IntPtr.Add(first, row * stride), data, row * rowBytes, rowBytes);
    }

    public static string[] Arguments(Size size, double fps, string destination)
    {
        string frameRate = new[] { 24000, 30000, 60000, 120000 }
            .Where(numerator => Math.Abs(fps - numerator / 1001d) < 1e-7)
            .Select(numerator => FormattableString.Invariant($"{numerator}/1001"))
            .FirstOrDefault() ?? fps.ToString("0.#########", CultureInfo.InvariantCulture);
        return
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "rawvideo", "-pixel_format", "bgra",
            "-video_size", FormattableString.Invariant($"{size.Width}x{size.Height}"), "-framerate", frameRate,
            "-i", "pipe:0", "-an", "-c:v", "prores_ks", "-profile:v", "4",
            "-pix_fmt", "yuva444p10le", "-alpha_bits", "16", "-threads", "2",
            "-movflags", "+faststart", "-f", "mov", destination
        ];
    }
}
