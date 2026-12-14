namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly LayoutPanel root = new() { Dock = DockStyle.Fill };
    private readonly LayoutPanel toolbar = new(), stage = new(), inspector = new(), footer = new();
    private readonly Label fileLabel = new HeaderLabel(), formatLabel = new HeaderLabel { Tag = "secondary" };
    private readonly Label activity = Note(), mapActivity = Note(), exportActivity = Note();
    private readonly CommandButton openSrt = MakeButton("打开 SRT", ButtonRole.Normal, CommandIcon.Open);
    private readonly CommandButton openMp4 = MakeButton("匹配 MP4");
    private readonly CommandButton refresh = MakeButton("加载底图");
    private readonly CommandButton loadMap = MakeButton("加载底图", ButtonRole.Quiet, CommandIcon.Map);
    private readonly CommandButton save = MakeButton("保存配置", ButtonRole.Quiet, CommandIcon.Save);
    private readonly CommandButton find = MakeButton("查找", ButtonRole.Quiet, CommandIcon.Find);
    private readonly CommandButton toggle = MakeButton("", ButtonRole.Quiet, CommandIcon.Panel);
    private readonly CommandButton output = MakeButton("导出", ButtonRole.Primary, CommandIcon.Export);
    private readonly ChoiceBox appearance = new();
    private readonly Font headingFont;
    private readonly ToolTip tips = new() { InitialDelay = 420, ReshowDelay = 100, AutoPopDelay = 12000, ShowAlways = true };
    private readonly ContextMenuStrip context = new();
    private Appearance theme;
    private Palette colors = Palette.Read(Appearance.System);
    private bool inspectorOpen = true;
    private bool workspaceReady;
    private int activityPage;

    private static CommandButton MakeButton(string title, ButtonRole role = ButtonRole.Normal, CommandIcon glyph = CommandIcon.None) =>
        new() { Text = title, Role = role, Glyph = glyph };

    private void BuildWorkspace()
    {
        ClientSize = new Size(1200, 780);
        MinimumSize = new Size(704, 468);
        Controls.Add(root);
        root.Controls.AddRange([toolbar, stage, inspector, footer]);
        toolbar.Controls.AddRange([openSrt, loadMap, save, find, toggle, output]);
        stage.Controls.AddRange([fileLabel, formatLabel, preview, seek, play, timestamp, markIn, markOut, reset, trimStatus]);
        footer.Controls.AddRange([activity, mapActivity, mapProgress, cancelMap, exportActivity, progress, cancel]);
        cancel.Visible = cancelMap.Visible = false;
        mapActivity.Visible = exportActivity.Visible = false;
        foreach (var label in new[] { fileLabel, formatLabel, activity, mapActivity, exportActivity, trimStatus })
            label.AutoEllipsis = true;
        fileLabel.Font = headingFont;
        timestamp.AutoEllipsis = true;
        fileLabel.Tag = timestamp.Tag = activity.Tag = null;
        formatLabel.TextAlign = ContentAlignment.MiddleRight;
        timestamp.Font = new Font("Consolas", 10);
        toggle.AccessibleName = "显示或隐藏属性面板";
        activity.AccessibleRole = AccessibleRole.StatusBar;
        mapProgress.AccessibleName = "底图加载进度";
        progress.AccessibleName = "导出进度";
        mapProgress.MarqueeAnimationSpeed = 45;
        BuildInspector();
        BindCommands();
        ArrangeWorkspace();
        foreach (var (label, page) in new[] { (importStatus, 0), (mapStatus, 1), (cameraStatus, 3),
                     (exportStatus, 4), (settingsStatus, 2), (trimStatus, 0) })
            label.TextChanged += (_, _) => Report(label, page);
        foreach (var control in new[] { mapMode, mapShape, resolution })
            control.SelectedIndexChanged += (_, _) => UpdateMetadata();
        mapMode.SelectedIndexChanged += (_, _) =>
        {
            viewSize.Enabled = ViewDiameter > 0;
            pages[0].Reflow();
        };
        refresh.EnabledChanged += (_, _) => loadMap.Enabled = refresh.Enabled;
        workspaceReady = true;
        ApplyTheme();
        Shown += (_, _) =>
        {
            var workArea = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(LogicalToDeviceUnits(704), workArea.Width), Math.Min(LogicalToDeviceUnits(468), workArea.Height));
            Size = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
            CenterToScreen();
            if (settingsStatus.Text != "") Report(settingsStatus, 2);
            else Report(importStatus, 0);
            preview.Focus();
        };
        DpiChanged += (_, _) => BeginInvoke(() =>
        {
            if (closing) return;
            root.PerformLayout();
            foreach (var page in pages) page.Reflow();
        });
    }

    private void ArrangeWorkspace()
    {
        root.Arrange = p =>
        {
            var layout = WorkspaceGeometry.Fit(p.ClientSize, p.DeviceDpi, inspectorOpen, BusyRows);
            toolbar.Bounds = layout.Toolbar;
            stage.Bounds = layout.Stage;
            if (inspectorOpen) inspector.Bounds = layout.Inspector;
            footer.Bounds = layout.Footer;
        };
        toolbar.Arrange = p =>
        {
            int x = p.D(12);
            void Place(Control item, int size)
            {
                item.SetBounds(x, p.D(10), p.D(size), p.D(32));
                x += p.D(size + 6);
            }
            Place(openSrt, 108);
            Place(loadMap, 100);
            Place(save, 100);
            x = p.Width - p.D(238);
            Place(find, 78);
            Place(toggle, 36);
            Place(output, 94);
        };
        stage.Arrange = p =>
        {
            var layout = StageGeometry.Fit(p.ClientSize, p.DeviceDpi);
            fileLabel.Bounds = layout.FileName;
            formatLabel.Bounds = layout.Format;
            preview.Bounds = layout.Preview;
            seek.Bounds = layout.Seek;
            play.Bounds = layout.Play;
            timestamp.Bounds = layout.Time;
            markIn.Bounds = layout.In;
            markOut.Bounds = layout.Out;
            reset.Bounds = layout.Reset;
            trimStatus.Bounds = layout.Range;
        };
        stage.Paint += (_, e) =>
        {
            using var line = new Pen(colors.Line);
            e.Graphics.DrawLine(line, 0, seek.Top - 1, stage.Width, seek.Top - 1);
        };
        footer.Arrange = p =>
        {
            int y = 0;
            void TaskRow(Control label, Control bar, Control button)
            {
                label.SetBounds(p.D(14), y, Math.Max(1, p.Width - p.D(148)), p.D(30));
                button.SetBounds(p.Width - p.D(122), y + p.D(2), p.D(110), p.D(30));
                bar.SetBounds(0, y + p.D(33), p.Width, p.D(3));
                y += p.D(36);
            }
            if (mapRequest != null) TaskRow(mapActivity, mapProgress, cancelMap);
            if (exportRequest != null) TaskRow(exportActivity, progress, cancel);
            activity.SetBounds(p.D(14), y, Math.Max(1, p.Width - p.D(28)), p.D(32));
        };
        root.PerformLayout();
    }

    private int BusyRows => (mapRequest != null ? 1 : 0) + (exportRequest != null ? 1 : 0);

    private void Report(Label sourceLabel, int page)
    {
        if (closing || sourceLabel.Text.Length == 0) return;
        if (sourceLabel == mapStatus || sourceLabel == exportStatus)
        {
            UpdateActivity();
            if (sourceLabel == mapStatus ? mapRequest != null : exportRequest != null)
                return;
        }
        activityPage = page;
        activity.Text = sourceLabel.Text.Replace("\n", "   ·   ");
        tips.SetToolTip(activity, sourceLabel.Text);
    }

    private void UpdateActivity()
    {
        bool changed = mapActivity.Visible != (mapRequest != null) || exportActivity.Visible != (exportRequest != null);
        mapActivity.Visible = mapRequest != null;
        exportActivity.Visible = exportRequest != null;
        mapActivity.Text = "底图   " + mapStatus.Text.Replace("\n", "   ");
        exportActivity.Text = "导出   " + exportStatus.Text.Replace("\n", "   ");
        if (changed) { root.PerformLayout(); footer.PerformLayout(); }
    }

    private void UpdateMetadata()
    {
        openSrt.Enabled = openMp4.Enabled = openProject.Enabled = !loading;
        saveProject.Enabled = !loading && flightPath is not null;
        fileLabel.Text = demo ? "示例航迹" : Path.GetFileName(flightPath);
        tips.SetToolTip(fileLabel, demo ? "将 SRT 和 MP4 拖入窗口" : flightPath);
        Text = $"{fileLabel.Text}  —  DJI 航迹小地图";
        pages[0].Reflow();
        formatLabel.Text = $"{mapMode.Text}{(ViewDiameter > 0 ? (AltitudeZoomSelected ? (AltitudeZoomEnabled ? " · 高度缩放" : $" · 无高度 · {ViewDiameter:N0} 米") : $" · {ViewDiameter:N0} 米") : "")}  ·  {mapShape.Text}  ·  {OutputSize} px";
        tips.SetToolTip(formatLabel, formatLabel.Text);
    }

    private void ApplyTheme()
    {
        colors = Palette.Read(theme);
        SuspendLayout();
        void PaintTree(Control c)
        {
            bool input = c is TextBox or ComboBox or NumericUpDown;
            c.BackColor = c == root ? colors.Line : c == preview ? colors.Canvas : input ? colors.Field : colors.Surface;
            c.ForeColor = c.Tag is "secondary" ? colors.Secondary : colors.Text;
            if (c is CommandButton b) b.Colors = colors;
            if (c is EditorFrame frame) frame.Colors = colors;
            if (c is ChoiceBox choice) choice.Colors = colors;
            if (c is NumericUpDown number) number.Invalidate(true);
            if (c is TimelineBar slider) slider.Colors = colors;
            if (c is not NumericUpDown)
                foreach (Control child in c.Controls) PaintTree(child);
            c.HandleCreated -= HandleThemedControl;
            c.HandleCreated += HandleThemedControl;
            if (c.IsHandleCreated) NativeTheme.Apply(c, colors.Dark);
            c.Invalidate();
        }
        PaintTree(this);
        context.BackColor = colors.Surface;
        context.ForeColor = colors.Text;
        context.Renderer = new WorkspaceMenuRenderer(colors);
        ResumeLayout();
    }

    private void HandleThemedControl(object? sender, EventArgs e)
    {
        if (sender is Control c) NativeTheme.Apply(c, colors.Dark);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // WM_SETTINGCHANGE, WM_SYSCOLORCHANGE and WM_DWMCOLORIZATIONCOLORCHANGED.
        if (workspaceReady && !closing && (m.Msg is 0x001A or 0x0015 or 0x0320) && colors != Palette.Read(theme))
            ApplyTheme();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            workspaceReady = false;
            tips.Dispose();
            context.Dispose();
            headingFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
