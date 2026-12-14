using System.Drawing.Drawing2D;

namespace DjiMinimap;

// Leave the native list, selection, keyboard handling and accessibility object intact.
// Only the closed field and its list rows need their own theme-aware paint.
internal sealed class ChoiceBox : ComboBox
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Palette? Colors { get; set; }

    public ChoiceBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        UpdateItemHeight();
    }

    private void UpdateItemHeight()
    {
        int height = Math.Max(Font.Height, LogicalToDeviceUnits(20));
        if (ItemHeight != height) ItemHeight = height;
    }

    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateItemHeight(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); UpdateItemHeight(); }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }

    private const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

    protected override void OnPaint(PaintEventArgs e)
    {
        int pad = LogicalToDeviceUnits(4), tail = LogicalToDeviceUnits(22);
        var ink = Enabled ? ForeColor : Colors?.Secondary ?? SystemColors.GrayText;
        var label = new Rectangle(pad, 0, Math.Max(0, Width - pad - tail), Height);
        e.Graphics.Clear(BackColor);
        TextRenderer.DrawText(e.Graphics, Text, Font, label, ink, Flags);
        EditorArrows.Draw(e.Graphics, new Rectangle(Width - tail, 0, tail, Height), DroppedDown, ink, DeviceDpi);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, label, ink, BackColor);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        Color fill = selected ? Colors?.Accent ?? SystemColors.Highlight : BackColor;
        Color ink = selected ? Colors?.OnAccent ?? SystemColors.HighlightText : ForeColor;
        using var background = new SolidBrush(fill);
        e.Graphics.FillRectangle(background, e.Bounds);
        var text = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(5), 0);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, ink, Flags);
        if ((e.State & DrawItemState.Focus) != 0 && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, ink, fill);
    }
}

internal static class EditorArrows
{
    internal static void Draw(Graphics g, Rectangle box, bool up, Color color, int dpi)
    {
        float scale = dpi / 96f;
        float x = box.Left + box.Width / 2f, y = box.Top + box.Height / 2f;
        float half = Math.Min(3.5f * scale, box.Height * .3f);
        float dy = (up ? -1 : 1) * half * .47f;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.3f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new PointF[] { new(x - half, y - dy), new(x, y + dy), new(x + half, y - dy) });
        g.Restore(state);
    }

    // Repaint only the spinner child. Press-and-hold, mouse capture and increments are still native.
    internal static void StyleStepper(NumericUpDown number, EditorFrame frame)
    {
        foreach (Control buttons in number.Controls)
        {
            if (buttons is TextBoxBase) continue;
            int hot = -1;
            void Highlight(int part)
            {
                if (part == hot) return;
                hot = part;
                buttons.Invalidate();
            }
            buttons.MouseMove += (_, e) => Highlight(e.Y < buttons.Height / 2 ? 0 : 1);
            buttons.MouseLeave += (_, _) => Highlight(-1);
            buttons.Paint += (_, e) =>
            {
                if (frame.Colors is not { } colors || SystemInformation.HighContrast) return;
                int middle = buttons.Height / 2;
                var top = new Rectangle(0, 0, buttons.Width, middle);
                var bottom = new Rectangle(0, middle, buttons.Width, buttons.Height - middle);
                using var fill = new SolidBrush(colors.Field);
                e.Graphics.FillRectangle(fill, buttons.ClientRectangle);
                if (number.Enabled && hot >= 0)
                {
                    using var hover = new SolidBrush(buttons.Capture ? colors.Pressed : colors.Hover);
                    e.Graphics.FillRectangle(hover, hot == 0 ? top : bottom);
                }
                Color ink = number.Enabled ? colors.Text : colors.Secondary;
                Draw(e.Graphics, top, true, ink, number.DeviceDpi);
                Draw(e.Graphics, bottom, false, ink, number.DeviceDpi);
            };
        }
    }
}
