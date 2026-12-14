using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DjiMinimap;

internal enum Appearance { System, Light, Dark }

internal sealed record Palette(Color Canvas, Color Surface, Color Field, Color Line, Color Text,
    Color Secondary, Color Hover, Color Pressed, Color Accent, Color OnAccent, bool Dark)
{
    public static Palette Read(Appearance mode)
    {
        if (SystemInformation.HighContrast)
            return new(SystemColors.Window, SystemColors.Window, SystemColors.Window, SystemColors.WindowText,
                SystemColors.WindowText, SystemColors.WindowText, SystemColors.Control, SystemColors.Control,
                SystemColors.Highlight, SystemColors.HighlightText, false);

        bool dark = mode == Appearance.Dark;
        Color accent = Color.FromArgb(0, 103, 192);
        try
        {
            if (mode == Appearance.System)
                dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1) is 0;
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
                accent = Color.FromArgb(abgr & 255, (abgr >> 8) & 255, (abgr >> 16) & 255);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }

        static Color Hex(int value) => Color.FromArgb(255, Color.FromArgb(value));
        Color surface = Hex(dark ? 0x232427 : 0xf8f9fb);
        accent = Contrast.Legible(accent, surface, 3.2);
        Color foreground = Contrast.Ratio(Color.White, accent) >= 4.5 ? Color.White : Color.Black;
        return dark
            ? new(Hex(0x151619), surface, Hex(0x303136), Hex(0x42444b), Hex(0xf4f5f7), Hex(0xb5bac4),
                Hex(0x37393f), Hex(0x43464e), accent, foreground, true)
            : new(Hex(0xe6e9ee), surface, Color.White, Hex(0xd4d7de), Hex(0x1b1d23), Hex(0x535b69),
                Hex(0xe9edf3), Hex(0xdce2eb), accent, foreground, false);
    }
}

internal static class NativeTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? id);

    public static void Apply(Control control, bool dark)
    {
        if (!control.IsHandleCreated) return;
        if (control is Form)
        {
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(control.Handle, 20, ref value, sizeof(int));
        }
        else if (control is TextBox or ComboBox or CheckBox or NumericUpDown or Panel { AutoScroll: true })
            SetWindowTheme(control.Handle, dark ? "DarkMode_Explorer" : null, null);
    }
}

internal class LayoutPanel : Panel
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<LayoutPanel>? Arrange { get; set; }

    public LayoutPanel()
    {
        DoubleBuffered = true;
        Margin = Padding.Empty;
        ResizeRedraw = true;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange?.Invoke(this);
    }

    public int D(int logical) => LogicalToDeviceUnits(logical);
}

internal enum ButtonRole { Normal, Quiet, Primary, Tab }

internal sealed class CommandButton : Button
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal ButtonRole Role { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal CommandIcon Glyph { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Palette? Colors { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Selected { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Color? Swatch { get; set; }
    private bool hot, down;
    private double hover;
    private long lastTick;
    private System.Windows.Forms.Timer? animation;

    public CommandButton()
    {
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        UseMnemonic = false;
    }

    private void HoverTo(bool inside)
    {
        hot = inside;
        if (SystemInformation.HighContrast || SystemInformation.TerminalServerSession ||
            !SystemInformation.IsMenuAnimationEnabled)
        {
            animation?.Stop();
            hover = inside ? 1 : 0;
            Invalidate();
            return;
        }
        if (animation is null)
        {
            animation = new System.Windows.Forms.Timer { Interval = 16 };
            animation.Tick += (_, _) =>
            {
                long now = Environment.TickCount64;
                hover = Math.Clamp(hover + (hot ? 1 : -1) * (now - lastTick) / 90d, 0, 1);
                lastTick = now;
                if (hover is 0 or 1) animation.Stop();
                Invalidate();
            };
        }
        lastTick = Environment.TickCount64;
        animation.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) animation?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); HoverTo(true); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); down = false; HoverTo(false); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); down = e.KeyCode == Keys.Space; Invalidate(); }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); down = false; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); down = false; Invalidate(); }

    private const TextFormatFlags LabelFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    internal ButtonContent MeasureContent(Graphics g)
    {
        int width = Text.Length == 0 ? 0 :
            TextRenderer.MeasureText(g, Text, Font, new Size(int.MaxValue, int.MaxValue), LabelFlags).Width + LogicalToDeviceUnits(2);
        return ButtonContent.Fit(ClientSize, DeviceDpi, width, Glyph != CommandIcon.None || Swatch.HasValue);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Colors is not { } c || Width < 4 || Height < 4) { base.OnPaint(e); return; }
        var g = e.Graphics;
        int D(int n) => LogicalToDeviceUnits(n);
        g.Clear(BackColor);
        bool primary = Role == ButtonRole.Primary && Enabled;
        Color bg = primary ? c.Accent : Role == ButtonRole.Normal ? c.Field : BackColor;
        if (Enabled && (down || hover > 0) && !SystemInformation.HighContrast)
        {
            // Move away from the text color so an accent near the contrast threshold remains readable.
            var target = primary ? (c.OnAccent == Color.White ? Color.Black : Color.White) : down ? c.Pressed : c.Hover;
            bg = Contrast.Blend(bg, target, primary ? (down ? .22 : .12 * hover) : down ? 1 : hover);
        }
        Color fg = !Enabled || Role == ButtonRole.Tab && !Selected ? c.Secondary : primary ? c.OnAccent : c.Text;
        if (!Enabled && !SystemInformation.HighContrast) fg = Contrast.Blend(fg, BackColor, .25);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = new GraphicsPath();
        shape.AddRoundedRectangle(new Rectangle(0, 0, Width - 1, Height - 1), new Size(D(4), D(4)));
        using var fill = new SolidBrush(bg);
        g.FillPath(fill, shape);
        if (Role == ButtonRole.Normal || SystemInformation.HighContrast && (hot || down))
        {
            using var edge = new Pen(c.Line);
            g.DrawPath(edge, shape);
        }
        if (Selected)
        {
            using var marker = new SolidBrush(c.Accent);
            g.FillRectangle(marker, D(8), Height - D(3), Math.Max(1, Width - D(16)), D(3));
        }
        var content = MeasureContent(g);
        if (Swatch is Color swatch && !content.Icon.IsEmpty)
        {
            using var ink = new SolidBrush(swatch);
            g.FillRectangle(ink, content.Icon);
        }
        else CommandIcons.Draw(g, Glyph, content.Icon, fg);
        if (content.Text.Width > 0)
            TextRenderer.DrawText(g, Text, Font, content.Text, fg,
                LabelFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -D(3), -D(3)), fg, primary ? c.Accent : BackColor);
    }
}

// A single border around each native editor keeps its platform input and accessibility behavior.
internal sealed class EditorFrame : LayoutPanel
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Palette? Colors { get; set; }
    public EditorFrame(Control editor)
    {
        if (editor is TextBox text) text.BorderStyle = BorderStyle.None;
        if (editor is NumericUpDown number)
        {
            number.BorderStyle = BorderStyle.None;
            EditorArrows.StyleStepper(number, this);
        }
        Controls.Add(editor);
        editor.Enter += (_, _) => Invalidate();
        editor.Leave += (_, _) => Invalidate();
        editor.EnabledChanged += (_, _) => Invalidate();
        Arrange = p =>
        {
            int x = D(editor is ComboBox ? 4 : 8);
            editor.SetBounds(x, (Height - editor.Height) / 2, Math.Max(1, Width - 2 * x), editor.Height);
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Colors is not { } c || Width < D(12) || Height < D(12)) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(new Rectangle(0, 0, Width - 1, Height - 1), new Size(D(4), D(4)));
        using var fill = new SolidBrush(c.Field);
        using var line = new Pen(c.Line);
        g.FillPath(fill, path);
        g.DrawPath(line, path);
        using var bottom = new Pen(ContainsFocus ? c.Accent : c.Secondary, ContainsFocus ? D(2) : 1);
        g.DrawLine(bottom, D(3), Height - 1, Width - D(3), Height - 1);
    }
}

internal sealed class HeaderLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var align = TextAlign == ContentAlignment.MiddleRight ? TextFormatFlags.Right : TextFormatFlags.Left;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, align | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
    }
}
