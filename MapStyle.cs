using System.Drawing;

namespace DjiMinimap;

internal enum MapShape { Circle, Square, Landscape, Portrait }

internal readonly record struct MapStyle(MapShape Shape, float BorderWidth, Color BorderColor, bool ShowNorth)
{
    public static readonly Color DefaultBorderColor = Color.FromArgb(228, 114, 177, 187);

    public AttributionStyle Attribution { get; init; } = AttributionStyle.Default;
    public RectangleF Bounds => BoundsFor(Shape);

    // Keep the same gutter on each side, including the outer half of the 12 px maximum border.
    public static RectangleF PaddedBounds(RectangleF bounds) => RectangleF.Inflate(bounds, 10, 10);

    public static RectangleF BoundsFor(MapShape shape) => shape switch
    {
        MapShape.Landscape => new(10, 96, 492, 320),
        MapShape.Portrait => new(96, 10, 320, 492),
        _ => new(10, 10, 492, 492)
    };

    public float ShortRadius => Math.Min(Bounds.Width, Bounds.Height) / 2;
    public float CoverageRadius => Shape == MapShape.Circle
        ? ShortRadius
        : MathF.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height) / 2;

    public SizeF SafeHalfExtent => new(Bounds.Width / 2 - 48, Bounds.Height / 2 - 48);
}
