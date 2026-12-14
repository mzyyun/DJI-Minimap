using System.Drawing.Drawing2D;

namespace DjiMinimap;

internal enum CommandIcon { None, Open, Map, Save, Find, Panel, Export, Play, Pause }

internal static class CommandIcons
{
    // Each icon has the same 16-unit design box and stays independent of installed symbol fonts.
    internal static void Draw(Graphics g, CommandIcon icon, Rectangle bounds, Color color)
    {
        if (icon == CommandIcon.None || bounds.Width < 2) return;
        var saved = g.Save();
        g.TranslateTransform(bounds.X, bounds.Y);
        g.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        void Path(params PointF[] points) => g.DrawLines(pen, points);
        switch (icon)
        {
            case CommandIcon.Open:
                Path(new(1, 12), new(1, 3), new(6, 3), new(8, 5), new(13, 5), new(13, 7));
                Path(new(1, 13), new(3, 7), new(15, 7), new(13, 13), new(1, 13));
                break;
            case CommandIcon.Map:
                Path(new(1.5f, 4), new(6, 2), new(10, 4), new(14.5f, 2), new(14.5f, 12),
                    new(10, 14), new(6, 12), new(1.5f, 14), new(1.5f, 4));
                g.DrawLine(pen, 6, 2, 6, 12);
                g.DrawLine(pen, 10, 4, 10, 14);
                break;
            case CommandIcon.Save:
                Path(new(2, 2), new(11, 2), new(14, 5), new(14, 14), new(2, 14), new(2, 2));
                Path(new(5, 2), new(5, 6), new(10, 6), new(10, 2));
                g.DrawRectangle(pen, 5, 9, 6, 5);
                break;
            case CommandIcon.Find:
                g.DrawEllipse(pen, 2, 2, 9, 9);
                g.DrawLine(pen, 10, 10, 14, 14);
                break;
            case CommandIcon.Panel:
                g.DrawRectangle(pen, 1.5f, 2.5f, 13, 11);
                g.DrawLine(pen, 10, 3, 10, 13);
                break;
            case CommandIcon.Export:
                Path(new(2, 9), new(2, 14), new(14, 14), new(14, 9));
                g.DrawLine(pen, 8, 1.5f, 8, 10);
                Path(new(4, 5.5f), new(8, 1.5f), new(12, 5.5f));
                break;
            case CommandIcon.Play:
                Path(new(4, 2), new(13, 8), new(4, 14), new(4, 2));
                break;
            case CommandIcon.Pause:
                pen.Width = 2;
                g.DrawLine(pen, 5, 3, 5, 13);
                g.DrawLine(pen, 11, 3, 11, 13);
                break;
        }
        g.Restore(saved);
    }
}
