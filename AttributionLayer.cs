using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DjiMinimap;

// The glyphs and tinted plate are rasterized once per style and output resolution.
// Only the small map region beneath a frosted plate changes during playback.
internal sealed class AttributionLayer : IDisposable
{
    private readonly Bitmap plate;
    private readonly Rectangle destination;
    private readonly Bitmap? sample;
    private readonly Graphics? sampler;
    private readonly GraphicsPath? clip;
    private readonly ImageAttributes? wrap;
    public RectangleF Bounds { get; }

    public AttributionLayer(MapSource source, string extra, MapStyle map, bool headingUp, int resolution,
        AttributionStyle settings, MapSource? sampleSource = null)
    {
        string text = MapCredit.Text(source, sampleSource);
        var options = settings.Normalize();
        using var font = new Font("Microsoft YaHei UI", options.FontSize, FontStyle.Regular, GraphicsUnit.Pixel);
        using var secondary = new Font(font.FontFamily, Math.Max(9, options.FontSize - 2), FontStyle.Regular, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.None };
        using var measuring = new Bitmap(1, 1);
        using var metrics = Graphics.FromImage(measuring);
        float scale = resolution / 512f;
        metrics.TextRenderingHint = TextRenderingHint.AntiAlias;
        metrics.ScaleTransform(scale, scale);
        const int padding = 8;
        int maxWidth = Math.Min(272, (int)map.Bounds.Width - 36) - 2 * padding;
        var primary = metrics.MeasureString(text, font, maxWidth, format);
        var additional = string.IsNullOrWhiteSpace(extra) ? SizeF.Empty :
            metrics.MeasureString(extra, secondary, maxWidth, format);
        int inner = Math.Min(maxWidth, (int)Math.Ceiling(Math.Max(primary.Width, additional.Width)) + 2);
        // Re-measure at the final width so wrapping never loses the last line.
        int mainHeight = (int)Math.Ceiling(metrics.MeasureString(text, font, inner, format).Height);
        int extraHeight = additional.IsEmpty ? 0 : (int)Math.Ceiling(metrics.MeasureString(extra, secondary, inner, format).Height) + 1;
        var size = new Size(inner + 2 * padding, mainHeight + extraHeight + 6);
        Bounds = options.Place(map, size, headingUp);
        destination = Rectangle.Round(new RectangleF(Bounds.X * scale, Bounds.Y * scale, size.Width * scale, size.Height * scale));
        plate = new Bitmap(destination.Width, destination.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(plate);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(new RectangleF(0, 0, size.Width, size.Height), new SizeF(4, 4));
        using var fill = new SolidBrush(Color.FromArgb(AttributionStyle.Alpha(options.FillTransparency), 15, 30, 40));
        g.FillPath(fill, path);
        using var ink = new SolidBrush(Color.FromArgb(AttributionStyle.Alpha(options.TextTransparency), Color.White));
        using var shadow = new SolidBrush(Color.FromArgb(195, 4, 12, 18));
        void Line(string value, Font face, int y)
        {
            var rect = new RectangleF(padding, y, inner, size.Height - y);
            if (options.FillTransparency > 35 || options.TextTransparency > 0)
            {
                foreach (var shift in new Point[] { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) })
                {
                    var halo = rect;
                    halo.Offset(shift);
                    g.DrawString(value, face, shadow, halo, format);
                }
            }
            g.DrawString(value, face, ink, rect, format);
        }
        Line(text, font, 3);
        if (extraHeight > 0) Line(extra, secondary, 4 + mainHeight);

        if (options.BlurStep == 0 || options.FillTransparency == 0) return;
        sample = new Bitmap(Math.Max(2, size.Width / options.BlurStep), Math.Max(2, size.Height / options.BlurStep),
            PixelFormat.Format32bppPArgb);
        sampler = Graphics.FromImage(sample);
        sampler.CompositingMode = CompositingMode.SourceCopy;
        sampler.InterpolationMode = InterpolationMode.HighQualityBilinear;
        sampler.PixelOffsetMode = PixelOffsetMode.Half;
        clip = new GraphicsPath();
        clip.AddRoundedRectangle(destination, new Size((int)Math.Round(4 * scale), (int)Math.Round(4 * scale)));
        wrap = new ImageAttributes();
        wrap.SetWrapMode(WrapMode.TileFlipXY);
    }

    public void Draw(Graphics g, Bitmap frame)
    {
        if (sampler != null && sample != null && clip != null)
        {
            g.Flush();
            sampler.DrawImage(frame, new Rectangle(Point.Empty, sample.Size), destination, GraphicsUnit.Pixel);
            sampler.Flush();
            var state = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(sample, destination, 0, 0, sample.Width, sample.Height, GraphicsUnit.Pixel, wrap);
            g.Restore(state);
        }
        g.DrawImageUnscaled(plate, destination.Location);
    }

    public void Dispose()
    {
        sampler?.Dispose();
        sample?.Dispose();
        clip?.Dispose();
        wrap?.Dispose();
        plate.Dispose();
    }
}
