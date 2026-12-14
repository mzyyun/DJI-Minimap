namespace DjiMinimap;

// Keep one scroll position per page. Text rows measure the available width including the scrollbar.
internal sealed class InspectorPage : LayoutPanel
{
    private readonly LayoutPanel content = new();
    private readonly List<(Control View, int Height, Func<bool>? When)> rows = [];
    private bool arranging;
    public InspectorPage()
    {
        AutoScroll = true;
        Controls.Add(content);
        Arrange = _ => Reflow();
    }

    public void Add(Control control, int height, Func<bool>? when = null)
    {
        rows.Add((control, height, when));
        content.Controls.Add(control);
        if (height == 0)
        {
            if (control is Label label) label.AutoEllipsis = true;
            control.TextChanged += (_, _) => { if (Visible) Reflow(); };
        }
    }

    public void Reflow()
    {
        if (arranging || IsDisposed || ClientSize.Width < D(100)) return;
        arranging = true;
        try
        {
            int top = D(4);
            // Reserve the native scrollbar gutter before measuring wrapping text. A row must
            // never trigger a horizontal scrollbar when the vertical one appears.
            int width = ClientSize.Width - (VerticalScroll.Visible ? 0 :
                SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi));
            content.SuspendLayout();
            foreach (var (view, height, when) in rows)
            {
                bool visible = (when?.Invoke() ?? true) && (height > 0 || view.Text.Length > 0);
                view.Visible = visible;
                if (!visible) continue;
                int available = width - D(36);
                int h = height > 0 ? D(height) : TextRenderer.MeasureText(view.Text, view.Font,
                    new Size(available, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + D(12);
                view.SetBounds(D(18), top, available, h);
                top += h;
            }
            content.SetBounds(0, AutoScrollPosition.Y, width, top + D(16));
            content.ResumeLayout();
        }
        finally { arranging = false; }
    }
}

internal sealed partial class MainWindow
{
    private readonly InspectorPage[] pages = [new(), new(), new(), new(), new()];
    private readonly string[] pageNames = ["航迹", "底图", "外观", "云台", "导出"];
    private readonly List<CommandButton> tabs = [];
    private readonly List<(string Title, int Page, Control Target)> destinations = [];
    private readonly CommandButton pickBorder = MakeButton("");
    private readonly Label encoderStatus = Note();
    private readonly Label outputDimensions = Note();
    private readonly Label noCamera = Note("导入同次飞行的 TXT 或 JSON，即可显示机头方向和相机视场。");
    private readonly Label rangeSummary = Note();
    private readonly Label mapHint = Note("仅高德全程总览可微调位置。");
    private int activePage;

    private static Label Note(string text = "") => new()
    {
        Text = text, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Tag = "secondary"
    };

    private void Section(int page, string name, Func<bool>? when = null)
    {
        var title = Note(name);
        title.Font = headingFont;
        title.Tag = "heading";
        title.Padding = new Padding(0, 8, 0, 0);
        pages[page].Add(title, 42, when);
    }

    private void Register(int page, string title, Control target)
    {
        target.AccessibleName = title;
        destinations.Add((title, page, target));
    }

    private Control Field(int page, string title, Control editor)
    {
        Register(page, title, editor);
        var field = new LayoutPanel();
        var caption = Note(title);
        var frame = new EditorFrame(editor);
        field.Controls.AddRange([caption, frame]);
        field.Arrange = p =>
        {
            caption.SetBounds(0, 0, p.Width, p.D(24));
            frame.SetBounds(0, p.D(26), p.Width, p.D(32));
        };
        return field;
    }

    private static Control Actions(params Control[] controls)
    {
        var row = new LayoutPanel();
        row.Controls.AddRange(controls);
        row.Arrange = p =>
        {
            int gap = p.D(10);
            int unit = (p.Width + gap) / controls.Length;
            for (int i = 0; i < controls.Length; i++)
            {
                var item = controls[i];
                int height = item is Button ? p.D(32) : p.Height;
                int y = p.Height > p.D(50) ? p.D(26) : (p.Height - height) / 2;
                item.SetBounds(unit * i, item is Button ? y : 0, Math.Max(1, unit - gap), height);
            }
        };
        return row;
    }

    private void Single(int page, string title, Control editor, Func<bool>? when = null) =>
        pages[page].Add(Field(page, title, editor), 66, when);

    private void Pair(int page, string left, Control a, string right, Control b, Func<bool>? when = null) =>
        pages[page].Add(Actions(Field(page, left, a), Field(page, right, b)), 66, when);

    private void BuildInspector()
    {
        for (int i = 0; i < pages.Length; i++)
        {
            int index = i;
            var tab = MakeButton(pageNames[i], ButtonRole.Tab);
            tab.AccessibleRole = AccessibleRole.PageTab;
            tab.Click += (_, _) => SelectPage(index);
            tips.SetToolTip(tab, $"{tab.Text}  ·  Ctrl+{i + 1}");
            tabs.Add(tab);
            inspector.Controls.Add(tab);
            pages[i].AccessibleName = tab.Text + "属性";
            inspector.Controls.Add(pages[i]);
        }
        inspector.Arrange = p =>
        {
            for (int i = 0; i < tabs.Count; i++)
            {
                int left = p.Width * i / tabs.Count;
                tabs[i].SetBounds(left, 0, p.Width * (i + 1) / tabs.Count - left, p.D(42));
                pages[i].SetBounds(0, p.D(43), p.Width, Math.Max(1, p.Height - p.D(43)));
            }
        };
        inspector.Paint += (_, e) =>
        {
            using var line = new Pen(colors.Line);
            e.Graphics.DrawLine(line, 0, inspector.D(42), inspector.Width, inspector.D(42));
        };

        AddProjectControls();
        Section(0, "素材");
        pages[0].Add(importStatus, 0);
        var demoButton = MakeButton("载入示例");
        demoButton.Click += (_, _) => LoadDemo();
        pages[0].Add(Actions(openMp4, demoButton), 42);
        Register(0, demoButton.Text, demoButton);
        AddVideoAlignment();
        Section(0, "取景与跟随");
        Single(0, "地图模式", mapMode);
        bool Following() => ViewDiameter > 0;
        Single(0, "视野范围", viewSize, Following);
        Single(0, "100 米高度对应视野 (米)", altitudeView, () => AltitudeZoomSelected);
        pages[0].Add(Note("按 SRT 相对高度缩放。50 米及以下用参考视野的一半，200 米及以上用两倍。无高度时使用参考视野。"), 0, () => AltitudeZoomSelected);
        Single(0, "自定义视野 (米)", customView, () => CustomViewVisible);
        tips.SetToolTip(customView, "按 492 px 参考直径标定。长方形的实际宽高随形状变化。");
        Pair(0, "飞机后置 (%)", aircraftPosition, "平移死区 (px)", panDeadZone, Following);
        pages[0].Add(limitFollow, 36, Following);
        Register(0, limitFollow.Text, limitFollow);
        tips.SetToolTip(aircraftPosition, "沿飞行反方向后移。100% 对应当前形状允许的最大后移距离。");
        tips.SetToolTip(panDeadZone, "忽略小幅平移，数值越大，视窗跟随越缓。");
        Section(0, "运动与同步");
        Pair(0, "航线平滑", routeSmoothing, "航向平滑", headingSmoothing);
        Single(0, "航迹延后 (秒)", offset);
        tips.SetToolTip(offset, "正数延后航迹，负数提前航迹。");

        Section(1, "地图来源");
        Single(1, "底图服务", source);
        Single(1, "底图细节", mapDetail);
        tips.SetToolTip(mapDetail, "自动按取景决定层级。较低或较高在自动层级上调整一级。按 F5 应用。");
        Single(1, "SRT 坐标系", coordinates);
        bool StandardSource() => !UsingTianditu;
        Single(1, "高德 Web 服务 Key", key, StandardSource);
        AddTiandituControls();
        var help = MakeButton(UsingTianditu ? "天地图设置帮助" : "高德设置帮助");
        help.Click += (_, _) => ShowMapHelp();
        source.SelectedIndexChanged += (_, _) =>
        {
            help.Text = UsingTianditu ? "天地图设置帮助" : "高德设置帮助";
            pages[1].Reflow();
        };
        pages[1].Add(Actions(refresh, help), 42);
        pages[1].Add(mapStatus, 0);
        Section(1, "OpenStreetMap", StandardSource);
        Single(1, "自定义 XYZ 地址", tileTemplate, StandardSource);
        Single(1, "服务署名", tileAttribution, StandardSource);
        Section(1, "高德位置校准", StandardSource);
        Pair(1, "高德右移 (px)", mapX, "高德下移 (px)", mapY, StandardSource);
        pages[1].Add(mapHint, 0, StandardSource);

        Section(2, "小地图");
        Single(2, "形状", mapShape);
        Register(2, "边框颜色", pickBorder);
        pickBorder.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { Color = borderColor, FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            borderColor = dialog.Color;
            UpdateSwatch();
            UpdateRenderer();
        };
        UpdateSwatch();
        pages[2].Add(Actions(Field(2, "边框粗细 (px)", borderWidth), pickBorder), 66);
        pages[2].Add(showNorth, 38);
        Register(2, showNorth.Text, showNorth);
        pages[2].Add(Note("将边框粗细设为 0 可隐藏边框。"), 0);
        AddCreditControls();
        Section(2, "工作区");
        appearance.Items.AddRange(["跟随系统", "浅色", "深色"]);
        appearance.SelectedIndex = (int)theme;
        appearance.SelectedIndexChanged += (_, _) => { theme = (Appearance)appearance.SelectedIndex; ApplyTheme(); };
        Single(2, "界面主题", appearance);
        pages[2].Add(Note("主题仅影响编辑界面。点击「保存配置」可在下次启动时沿用。"), 0);
        pages[2].Add(settingsStatus, 0);

        AddCameraControls();

        Section(4, "输出设置");
        pages[4].Add(rangeSummary, 0);
        Pair(4, "输出长边", resolution, "帧率 (fps)", fps);
        pages[4].Add(fitVideo, 32);
        Register(4, fitVideo.Text, fitVideo);
        tips.SetToolTip(fitVideo, "按地图外框裁去多余的透明区。关闭后使用正方形画布。PNG 尺寸不受影响。");
        pages[4].Add(outputDimensions, 0);
        mapShape.SelectedIndexChanged += (_, _) => UpdateOutputDimensions();
        resolution.SelectedIndexChanged += (_, _) => UpdateOutputDimensions();
        fitVideo.CheckedChanged += (_, _) => UpdateOutputDimensions();
        UpdateOutputDimensions();
        tips.SetToolTip(fps, "支持 1–240 fps，可输入 59.94 或 60000/1001。");
        Section(4, "动画");
        pages[4].Add(Actions(videoExport), 42);
        pages[4].Add(encoderStatus, 0);
        pages[4].Add(Actions(sequence), 42);
        pages[4].Add(Note("在 Premiere Pro 中导入第一张 PNG，勾选「图像序列」并核对解释素材的帧率。"), 0);
        Section(4, "静帧");
        pages[4].Add(Actions(still), 42);
        pages[4].Add(Note("按当前播放头位置导出，保留透明背景。"), 0);
        pages[4].Add(exportStatus, 0);
        SelectPage(0);
    }

    private void UpdateOutputDimensions()
    {
        int size = OutputSize;
        var video = VideoFrame.Crop(size, Style.Shape, fitVideo.Checked);
        outputDimensions.Text = $"MOV  {video.Width} × {video.Height} px\nPNG  {size} × {size} px（含序列）";
    }

    private void UpdateSwatch()
    {
        pickBorder.Text = $"颜色  #{borderColor.R:X2}{borderColor.G:X2}{borderColor.B:X2}";
        pickBorder.Swatch = borderColor;
    }

    private void SelectPage(int index)
    {
        activePage = index;
        inspectorOpen = true;
        inspector.Visible = true;
        for (int i = 0; i < pages.Length; i++)
        {
            tabs[i].Selected = i == index;
            tabs[i].TabIndex = i;
            pages[i].TabIndex = tabs.Count + i;
            tabs[i].AccessibleDescription = i == index ? "当前页" : null;
            tabs[i].Invalidate();
            pages[i].Visible = i == index;
        }
        if (map?.Source == MapSource.Grid) RefreshCreditPreview();
        if (index == 3) UpdateGroundDistance();
        pages[index].Reflow();
        if (index == 4)
            encoderStatus.Text = File.Exists(AlphaVideo.Executable) ? "ProRes 4444 · 含 Alpha 通道"
                : "缺少 MOV 编码器，请检查 ffmpeg 文件夹。";
        root.PerformLayout();
    }
}
