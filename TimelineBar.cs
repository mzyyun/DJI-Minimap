namespace DjiMinimap;

// Keep the native slider's accessibility provider and keyboard range semantics.
internal sealed class TimelineBar : TrackBar
{
    private double start, end = 1;
    private bool dragging;
    public event Action<int>? FrameStep;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Palette? Colors { get; set; }

    public TimelineBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        TickStyle = TickStyle.None;
        Maximum = 10000;
        LargeChange = 500;
        AccessibleName = "播放位置";
        AccessibleDescription = "左右键逐帧，Home 到起点，End 到终点";
        Cursor = Cursors.Hand;
        ValueChanged += (_, _) => Invalidate();
    }

    public void SetRange(double from, double to)
    {
        start = from;
        end = to;
        Invalidate();
    }

    private int Inset => LogicalToDeviceUnits(8);
    private int Span => Math.Max(1, Width - 2 * Inset);
    private void Change(int x) => Value = (int)Math.Round(Math.Clamp((double)(x - Inset) / Span, 0, 1) * Maximum);

    // Suppress native page jumps on track clicks; keep capture during scrubbing outside the control.
    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0201:
            case 0x0203:
                Focus();
                Capture = dragging = true;
                Change(unchecked((short)(long)m.LParam));
                return;
            case 0x0200 when dragging:
                Change(unchecked((short)(long)m.LParam));
                return;
            case 0x0202 when dragging:
                Change(unchecked((short)(long)m.LParam));
                Capture = dragging = false;
                return;
            case 0x0215:
                dragging = false;
                break;
        }
        base.WndProc(ref m);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Right && e.Modifiers == Keys.None)
        {
            e.SuppressKeyPress = true;
            FrameStep?.Invoke(e.KeyCode == Keys.Left ? -1 : 1);
        }
        else base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Colors is not { } c) return;
        int D(int value) => LogicalToDeviceUnits(value);
        var g = e.Graphics;
        g.Clear(BackColor);
        int y = Height / 2, x = Inset + (int)Math.Round(Span * (double)Value / Maximum);
        int first = Inset + (int)Math.Round(Span * start), last = Inset + (int)Math.Round(Span * end);
        using var rail = new SolidBrush(c.Line);
        using var accent = new SolidBrush(c.Accent);
        using var marks = new SolidBrush(c.Secondary);
        using var thumb = new SolidBrush(c.Text);
        int divisions = Math.Max(4, Span / D(64)) * 4;
        for (int i = 0; i <= divisions; i++)
            g.FillRectangle(marks, Inset + i * Span / divisions, y - D(i % 4 == 0 ? 11 : 8), 1, D(i % 4 == 0 ? 6 : 3));
        g.FillRectangle(rail, Inset, y, Span, D(4));
        g.FillRectangle(marks, first, y, Math.Max(1, last - first), D(4));
        if (x > first) g.FillRectangle(accent, first, y, Math.Min(last, x) - first, D(4));
        if (start > 0 || end < 1)
        {
            g.FillRectangle(accent, first, y - D(5), D(2), D(14));
            g.FillRectangle(accent, first, y + D(8), D(7), D(2));
            g.FillRectangle(accent, last - D(2), y - D(5), D(2), D(14));
            g.FillRectangle(accent, last - D(7), y + D(8), D(7), D(2));
        }
        g.FillPolygon(thumb, new Point[] { new(x - D(5), y - D(12)), new(x + D(5), y - D(12)),
            new(x + D(5), y - D(4)), new(x, y + D(1)), new(x - D(5), y - D(4)) });
        g.FillRectangle(thumb, x - D(1), y, D(2), D(12));
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, ForeColor, BackColor);
    }
}
