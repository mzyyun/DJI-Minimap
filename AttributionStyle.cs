using System.Drawing;

namespace DjiMinimap;

internal enum CreditPosition { BottomCenter, BottomLeft, BottomRight, TopCenter, TopLeft, TopRight }
internal enum CreditMaterial { Plain, Soft, Medium, Strong }

internal readonly record struct AttributionStyle(CreditPosition Position, int FontSize, int FillTransparency,
    int TextTransparency, CreditMaterial Material)
{
    public static readonly AttributionStyle Default = new(CreditPosition.BottomCenter, 11, 12, 0, CreditMaterial.Plain);

    public AttributionStyle Normalize() => new(
        Enum.IsDefined(Position) ? Position : Default.Position,
        Math.Clamp(FontSize, 10, 16),
        Math.Clamp(FillTransparency, 0, 100),
        Math.Clamp(TextTransparency, 0, 30),
        Enum.IsDefined(Material) ? Material : Default.Material);

    public int BlurStep => Material switch
    {
        CreditMaterial.Soft => 3, CreditMaterial.Medium => 6, CreditMaterial.Strong => 10, _ => 0
    };

    public static int Alpha(int transparency) => (int)Math.Round(255 * (100 - transparency) / 100d);

    // Coordinates are in the same 512-unit system as the map mask. The farthest
    // corner of a rectangular label must fit inside the inset circle, not just its center.
    public RectangleF Place(MapStyle map, SizeF label, bool headingUp)
    {
        var bounds = map.Bounds;
        bool top = Position is CreditPosition.TopLeft or CreditPosition.TopRight or CreditPosition.TopCenter;
        int side = Position switch
        {
            CreditPosition.BottomLeft or CreditPosition.TopLeft => -1,
            CreditPosition.BottomRight or CreditPosition.TopRight => 1,
            _ => 0
        };
        const float margin = 14;
        float x = bounds.Width / 2 - margin;
        float y = bounds.Height / 2 - margin;
        if (map.Shape == MapShape.Circle)
        {
            float radius = map.ShortRadius - margin;
            x = side == 0 ? label.Width / 2 : Math.Max(radius * .707107f, label.Width / 2 + 48);
            y = MathF.Sqrt(Math.Max(0, radius * radius - x * x));
        }
        float left = 256 + side * (x - label.Width / 2) - label.Width / 2;
        float upper = top ? 256 - y : 256 + y - label.Height;
        if (top && map.ShowNorth && !headingUp && left < 272 && left + label.Width > 240)
            upper = Math.Max(upper, bounds.Top + 52);
        return new(left, upper, label.Width, label.Height);
    }

    // Keep the rotating north indicator on a constant orbit clear of the label.
    public static float NorthRadius(float original, RectangleF label)
    {
        float dx = Math.Clamp(256f, label.Left, label.Right) - 256;
        float dy = Math.Clamp(256f, label.Top, label.Bottom) - 256;
        return Math.Clamp(MathF.Sqrt(dx * dx + dy * dy) - 15, 0, original);
    }
}
