using System.Drawing;

namespace DjiMinimap;

internal static class Contrast
{
    private static double Luminance(Color color)
    {
        static double Linear(double n) => n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
        return .2126 * Linear(color.R / 255d) + .7152 * Linear(color.G / 255d) + .0722 * Linear(color.B / 255d);
    }

    public static double Ratio(Color a, Color b)
    {
        var x = Luminance(a);
        var y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    public static Color Blend(Color a, Color b, double amount) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * amount), (int)Math.Round(a.G + (b.G - a.G) * amount),
        (int)Math.Round(a.B + (b.B - a.B) * amount));

    public static Color Legible(Color color, Color surface, double ratio)
    {
        var target = Luminance(surface) < .18 ? Color.White : Color.Black;
        for (int i = 0; i < 20 && Ratio(color, surface) < ratio; i++)
            color = Blend(color, target, .1);
        return color;
    }
}
