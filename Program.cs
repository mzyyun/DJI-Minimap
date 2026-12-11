using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace DjiMinimap;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
    }
}

internal sealed partial class MainWindow : Form
{
    private static readonly Color Page = Color.FromArgb(15, 23, 29);
    private static readonly Color PanelColor = Color.FromArgb(23, 35, 43);
    private static readonly Color Accent = Color.FromArgb(93, 255, 208);
    private static readonly Color Muted = Color.FromArgb(170, 196, 204);
    private readonly Preview preview = new() { Dock = DockStyle.Fill };
    private readonly TrackBar seek = new() { Minimum = 0, Maximum = 10000, TickStyle = TickStyle.None, AutoSize = false, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Right };
    private readonly Label timestamp = new() { AutoSize = true };
    private readonly Label importStatus = new() { AutoSize = true, ForeColor = Muted };
    private readonly Label mapStatus = new() { AutoSize = true, ForeColor = Muted };
    private readonly Label exportStatus = new() { AutoSize = true, ForeColor = Muted };
    private readonly ComboBox routeSmoothing = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox headingSmoothing = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private MotionSettings Smoothing => new((SmoothingLevel)routeSmoothing.SelectedIndex,
        (SmoothingLevel)headingSmoothing.SelectedIndex);
    private readonly ComboBox mapMode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown panDeadZone = new()
    {
        Maximum = FollowTrack.MaximumPanDeadZone, Value = FollowTrack.DefaultPanDeadZone
    };
    private readonly CheckBox limitFollow = new() { Text = "视窗到达航线边界时暂停平移", Checked = true, AutoSize = true };
    private readonly NumericUpDown aircraftPosition = new() { Maximum = 100, Increment = 5 };
    private readonly ComboBox mapShape = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown borderWidth = new() { Maximum = 12, Value = 2 };
    private readonly CheckBox showNorth = new() { Text = "显示北向标", Checked = true, AutoSize = true };
    private Color borderColor = MapStyle.DefaultBorderColor;
    private MapStyle Style => new((MapShape)mapShape.SelectedIndex, (float)borderWidth.Value, borderColor, showNorth.Checked);
    private FollowCamera Camera => ViewDiameter > 0
        ? new(mapMode.SelectedIndex == 2, Style, (float)(aircraftPosition.Value / 100)) : default;
    private readonly ComboBox viewSize = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private int ViewDiameter => mapMode.SelectedIndex > 0 ? (viewSize.SelectedIndex + 1) switch
    {
        1 => 250, 2 => 500, _ => 1000
    } : 0;
    private readonly ComboBox source = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox coordinates = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown mapX = new() { Minimum = -256, Maximum = 256 };
    private readonly NumericUpDown mapY = new() { Minimum = -256, Maximum = 256 };
    private CoordinateSystem InputCoordinates => (CoordinateSystem)coordinates.SelectedIndex;
    private PointF MapAdjustment => new((float)mapX.Value, (float)mapY.Value);
    private readonly TextBox tileTemplate = new() { PlaceholderText = "自定义 XYZ 地址（留空用公共瓦片）", UseSystemPasswordChar = true };
    private readonly TextBox tileAttribution = new() { PlaceholderText = "瓦片服务署名（可选）", MaxLength = 64 };
    private readonly TextBox key = new() { PlaceholderText = "高德 Web 服务 Key（可留空）", UseSystemPasswordChar = true };
    private readonly ComboBox resolution = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox fps = new() { Text = "30" };
    private readonly NumericUpDown offset = new()
    {
        DecimalPlaces = 3, Minimum = -86400, Maximum = 86400, Increment = .1m
    };
    private readonly Button play = MakeButton("播放");
    private readonly Button still = MakeButton("导出透明 PNG");
    private readonly Button sequence = MakeButton("导出 PNG 序列");
    private readonly Button videoExport = MakeButton("导出透明 MOV");
    private readonly Button cancel = MakeButton("取消导出");
    private readonly ProgressBar mapProgress = new() { Height = 10, Visible = false };
    private readonly Button cancelMap = MakeButton("取消底图加载");
    private readonly ProgressBar progress = new() { Maximum = 100, Height = 8, Visible = false };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private readonly Stopwatch watch = new();
    private Flight flight = Flight.Demo();
    private MapResult? map;
    private double current, playStart, duration;
    private bool movingSeek, loading, demo = true, closing;
    private bool hasVideoDuration;
    private string fileStem = "DJI-Demo";
    private string? flightPath;
    private CancellationTokenSource? mapRequest, exportRequest;
    private Task? exportWork;

    public MainWindow()
    {
        Text = "DJI 航迹小地图";
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Page;
        ForeColor = Color.FromArgb(230, 243, 245);
        MinimumSize = new Size(900, 680);
        ClientSize = new Size(1060, 760);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        layout.Margin = Padding.Empty;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = PanelColor, Margin = Padding.Empty };
        var side = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Padding = new Padding(16, 14, 16, 12), Margin = Padding.Empty
        };
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(side);
        layout.Controls.Add(scroll, 0, 0);
        side.ClientSizeChanged += (_, _) =>
        {
            int width = Math.Max(1, side.ClientSize.Width - side.Padding.Horizontal - 6);
            foreach (var label in new[] { importStatus, mapStatus, exportStatus, settingsStatus })
                label.MaximumSize = new Size(width, 0);
        };

        source.Items.AddRange(["自动回退", "优先高德", "优先 OpenStreetMap", "离线网格"]);
        source.SelectedIndex = 0;
        foreach (var option in new[] { routeSmoothing, headingSmoothing })
        {
            option.Items.AddRange(["关闭", "轻度", "标准", "强"]);
            option.SelectedIndex = (int)SmoothingLevel.Standard;
            option.SelectionChangeCommitted += (_, _) => UpdateRenderer();
        }
        mapMode.Items.AddRange(["全程总览", "跟随飞机 · 北朝上", "跟随飞机 · 航向朝上"]);
        mapShape.Items.AddRange(["圆形", "正方形", "横向长方形", "纵向长方形"]);
        mapShape.SelectedIndex = 0;
        mapMode.SelectedIndex = 0;
        viewSize.Items.AddRange(["视野直径约 250 米", "视野直径约 500 米", "视野直径约 1 公里"]);
        viewSize.SelectedIndex = 1;
        viewSize.Enabled = false;
        coordinates.Items.AddRange(["SRT 坐标 · WGS-84（GPS）", "SRT 坐标 · GCJ-02（高德）"]);
        coordinates.SelectedIndex = 0;
        mapX.Enabled = mapY.Enabled = false;
        resolution.Items.AddRange(["512 × 512", "768 × 768", "1024 × 1024"]);
        resolution.SelectedIndex = 0;
        RestoreSettings();
        var openSrt = MakeButton("打开 SRT");
        var openMp4 = MakeButton("匹配 MP4");
        var demoButton = MakeButton("载入示例");
        var refresh = MakeButton("加载底图");
        var pickBorder = MakeButton("边框颜色");
        pickBorder.FlatAppearance.BorderColor = borderColor;
        pickBorder.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { Color = borderColor, FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            borderColor = dialog.Color;
            pickBorder.FlatAppearance.BorderColor = borderColor;
            UpdateRenderer();
        };
        var aircraftField = Field("飞机后置（%）", aircraftPosition);
        aircraftField.Visible = limitFollow.Visible = viewSize.Enabled = ViewDiameter > 0;
        var panDeadZoneField = Field("平移死区（像素）", panDeadZone);
        panDeadZoneField.Visible = ViewDiameter > 0;
        var amapHelp = MakeButton("高德设置帮助");
        amapHelp.Click += (_, _) => MessageBox.Show(this,
            "在高德开放平台控制台进入「应用管理」，创建应用并添加 Key，服务平台选「Web 服务」。把 Key 粘贴到左栏，选择「优先高德」并点击「加载底图」。\n\n完整流程及错误码说明见软件目录里的《使用说明.txt》。",
            "高德设置帮助", MessageBoxButtons.OK, MessageBoxIcon.Information);
        videoExport.BackColor = Accent;
        videoExport.ForeColor = Page;
        cancel.Visible = false;

        AddRow(side, new Label
        {
            Text = "DJI 航迹小地图", AutoSize = true, Font = new Font(Font.FontFamily, 17, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 9)
        });
        AddRow(side, TwoColumns(openSrt, openMp4));
        AddRow(side, demoButton);
        AddRow(side, importStatus);
        AddRow(side, Caption("地图底图"));
        AddRow(side, mapMode);
        AddRow(side, viewSize);
        AddRow(side, aircraftField);
        AddRow(side, limitFollow);
        AddRow(side, panDeadZoneField);
        AddRow(side, source);
        AddRow(side, coordinates);
        AddRow(side, key);
        AddRow(side, tileTemplate);
        AddRow(side, tileAttribution);
        AddRow(side, TwoColumns(refresh, amapHelp));
        AddRow(side, mapStatus);
        AddRow(side, mapProgress);
        cancelMap.Visible = false;
        AddRow(side, cancelMap);
        cancelMap.Click += (_, _) => mapRequest?.Cancel();
        AddRow(side, TwoColumns(Field("高德右移（px）", mapX), Field("高德下移（px）", mapY)));
        AddRow(side, TwoColumns(Field("航线平滑", routeSmoothing), Field("航向平滑", headingSmoothing)));
        AddRow(side, Caption("小地图样式"));
        AddRow(side, mapShape);
        AddRow(side, TwoColumns(Field("边框粗细（px）", borderWidth), pickBorder));
        AddRow(side, showNorth);
        AddRow(side, Caption("导出设置"));
        AddRow(side, resolution);
        AddRow(side, TwoColumns(Field("帧率", fps), Field("航迹延后（秒）", offset)));
        AddRow(side, videoExport);
        AddRow(side, still);
        AddRow(side, sequence);
        AddRow(side, progress);
        AddRow(side, cancel);
        AddRow(side, exportStatus);
        var saveSettings = MakeButton("保存配置");
        saveSettings.Click += (_, _) => SaveSettings();
        AddRow(side, saveSettings);
        AddRow(side, settingsStatus);

        var stage = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(14) };
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stage.Controls.Add(preview, 0, 0);
        var transport = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 1, Padding = new Padding(0, 5, 0, 0), Margin = Padding.Empty
        };
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        transport.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        timestamp.Anchor = AnchorStyles.Left;
        timestamp.Margin = new Padding(8, 0, 0, 0);
        play.Anchor = AnchorStyles.Left;
        transport.Controls.Add(play, 0, 0);
        transport.Controls.Add(seek, 1, 0);
        transport.Controls.Add(timestamp, 2, 0);
        stage.Controls.Add(transport, 0, 1);
        stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stage.Controls.Add(BuildTrimControls(), 0, 2);
        layout.Controls.Add(stage, 1, 0);

        openSrt.Click += async (_, _) => await OpenDialog("DJI 字幕 (*.srt)|*.srt");
        openMp4.Click += async (_, _) => await OpenDialog("航拍视频 (*.mp4)|*.mp4");
        demoButton.Click += (_, _) => LoadDemo();
        refresh.Click += async (_, _) => await RefreshMap(explicitLoad: true);
        source.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        mapMode.SelectionChangeCommitted += async (_, _) =>
        {
            viewSize.Enabled = ViewDiameter > 0;
            aircraftField.Visible = ViewDiameter > 0;
            limitFollow.Visible = ViewDiameter > 0;
            panDeadZoneField.Visible = ViewDiameter > 0;
            await RefreshMap();
        };
        panDeadZone.ValueChanged += (_, _) => UpdateRenderer();
        limitFollow.CheckedChanged += async (_, _) => await RefreshMap();
        aircraftPosition.ValueChanged += async (_, _) => await RefreshMap();
        mapShape.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        borderWidth.ValueChanged += (_, _) => UpdateRenderer();
        showNorth.CheckedChanged += (_, _) => UpdateRenderer();
        viewSize.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        coordinates.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        mapX.ValueChanged += (_, _) => UpdateRenderer();
        mapY.ValueChanged += (_, _) => UpdateRenderer();
        key.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) await RefreshMap(explicitLoad: true); };
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += async (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) await Import(files); };
        seek.ValueChanged += (_, _) =>
        {
            if (movingSeek) return;
            Pause();
            ShowTime(duration * seek.Value / seek.Maximum);
        };
        seek.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Left or Keys.Right) || e.Modifiers != Keys.None || !TryFps(out double rate))
                return;
            e.SuppressKeyPress = true;
            Pause();
            double frame = current * rate;
            double next = e.KeyCode == Keys.Left ? Math.Ceiling(frame - 1e-6) - 1 : Math.Floor(frame + 1e-6) + 1;
            ShowTime(Math.Clamp(next / rate, 0, duration));
        };
        offset.ValueChanged += (_, _) =>
        {
            ShowTime(current);
            if (trimmedFlight is null) return;
            UpdateTrimmedFlight();
            RefreshTrimmedMap();
        };
        play.Click += (_, _) =>
        {
            if (timer.Enabled) { Pause(); return; }
            if (current < RangeStart || current >= RangeEnd) ShowTime(RangeStart);
            playStart = current;
            watch.Restart();
            timer.Start();
            play.Text = "暂停";
        };
        timer.Tick += (_, _) =>
        {
            ShowTime(Math.Min(RangeEnd, playStart + watch.Elapsed.TotalSeconds));
            if (current >= RangeEnd) Pause();
        };
        still.Click += async (_, _) => await Export(ExportKind.Image);
        sequence.Click += async (_, _) => await Export(ExportKind.Sequence);
        videoExport.Click += async (_, _) => await Export(ExportKind.Video);
        cancel.Click += (_, _) => exportRequest?.Cancel();
        LoadDemo(resetFps: false);
    }

    private static Button MakeButton(string text) => new()
    {
        Text = text, AutoSize = true, MinimumSize = new Size(60, 32), FlatStyle = FlatStyle.Flat,
        Padding = new Padding(5, 0, 5, 0), Margin = new Padding(0, 3, 5, 3)
    };

    private static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 16, 0, 3)
    };

    private static void AddRow(TableLayoutPanel table, Control control)
    {
        int row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        table.Controls.Add(control, 0, row);
    }

    private static TableLayoutPanel TwoColumns(Control left, Control right)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Anchor = right.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(right, 1, 0);
        return row;
    }

    private static Control Field(string title, Control field)
    {
        var group = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty
        };
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(group, new Label { Text = title, AutoSize = true, ForeColor = Muted });
        AddRow(group, field);
        return group;
    }

    private void LoadDemo(bool resetFps = true)
    {
        if (loading) return;
        flight = Flight.Demo();
        demo = true;
        flightPath = null;
        if (resetFps) fps.Text = savedSettings?.Fps ?? "30";
        fileStem = "DJI-Demo";
        duration = flight.Duration;
        hasVideoDuration = false;
        importStatus.Text = "示例航迹 · 可将 SRT 和 MP4 拖到窗口";
        SetTrim(null, null);
        ResetPreview();
    }

    private async Task OpenDialog(string filter)
    {
        using var dialog = new OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) == DialogResult.OK) await Import([dialog.FileName]);
    }

    private async Task Import(string[] files)
    {
        if (loading || closing) return;
        string? subtitle = files.FirstOrDefault(p => Path.GetExtension(p).Equals(".srt", StringComparison.OrdinalIgnoreCase));
        string? video = files.FirstOrDefault(p => Path.GetExtension(p).Equals(".mp4", StringComparison.OrdinalIgnoreCase));
        if (subtitle is null && video is null) return;
        if (subtitle is null && video is not null)
        {
            string candidate = Path.ChangeExtension(video, ".srt");
            if (File.Exists(candidate)) subtitle = candidate;
            else if (flightPath is null)
            {
                importStatus.Text = "请同时拖入 SRT，或把同名 SRT 放在 MP4 旁边。";
                return;
            }
        }
        if (video is null && subtitle is not null)
        {
            string candidate = Path.ChangeExtension(subtitle, ".mp4");
            if (File.Exists(candidate)) video = candidate;
        }

        loading = true;
        importStatus.Text = "正在读取素材…";
        try
        {
            Flight parsed = subtitle is null ? flight : await Task.Run(() => Flight.Parse(File.ReadAllText(subtitle)));
            if (closing) return;
            VideoInfo? metadata = null;
            string? detail = null;
            if (video is not null)
            {
                try { metadata = await Task.Run(() => VideoInfo.Read(video)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    detail = "MP4 元数据读取失败，可手动填写帧率。";
                }
            }

            if (closing) return;
            bool changeRoute = subtitle is not null;
            if (changeRoute)
            {
                flight = parsed;
                flightPath = subtitle;
                fileStem = Path.GetFileNameWithoutExtension(subtitle!);
                demo = false;
                fps.Text = savedSettings?.Fps ?? "30";
            }
            duration = metadata?.Duration > 0 ? metadata.Duration : parsed.Duration;
            hasVideoDuration = metadata?.Duration > 0;
            if ((metadata?.Fps ?? parsed.EstimatedFps) is double rate)
                fps.Text = rate.ToString("0.#########", CultureInfo.InvariantCulture);
            if (metadata?.VariableRate == true)
                detail = "检测到可变帧率，已填平均值。导入 PR 时可按序列帧率调整。";
            else if (metadata is { Fps: null })
                detail = "已读取 MP4 时长，请手动填写帧率。";
            else if (metadata is null && parsed.EstimatedFps.HasValue)
                detail = "帧率由 SRT 估算，可用原片核对。";

            importStatus.Text = $"{Path.GetFileName(flightPath)}\n{flight.Samples.Length:N0} 个坐标 · {FormatTime(duration)}" +
                (detail is not null ? $"\n{detail}" : metadata is null ? "\n无匹配 MP4，导出时请核对帧率。" : "");
            if (changeRoute)
            {
                bool sameSavedFlight = string.Equals(flightPath, savedSettings?.FlightPath, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(duration - (savedSettings?.Duration ?? 0)) < .05;
                SetTrim(sameSavedFlight ? savedSettings?.InPoint : null, sameSavedFlight ? savedSettings?.OutPoint : null);
                ResetPreview();
                mapX.Value = sameSavedFlight ? ClampValue(mapX, savedSettings?.MapX) : 0;
                mapY.Value = sameSavedFlight ? ClampValue(mapY, savedSettings?.MapY) : 0;
                await RefreshMap();
            }
            else
            {
                Pause();
                bool hadTrim = trimmedFlight is not null;
                SetTrim(inPoint, outPoint);
                if (hadTrim) RefreshTrimmedMap();
                ShowTime(0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or OverflowException)
        {
            importStatus.Text = $"导入失败 · {ex.Message}";
        }
        finally { loading = false; }
    }

    private void ResetPreview()
    {
        trimRefresh.Stop();
        reloadOnlineFollow = false;
        StopMapLoading();
        Pause();
        SetMap(Maps.Grid(MapFlight, InputCoordinates, diameter: ViewDiameter, overviewShape: Style.Shape));
        ShowTime(0);
    }

    private void SetMap(MapResult next)
    {
        map?.Dispose();
        map = next;
        mapX.Enabled = mapY.Enabled = next.Source == MapSource.Amap && !next.View.Following;
        mapStatus.Text = next.Note;
        if (next.LiveTiles is { } live)
        {
            live.Changed += () =>
            {
                if (map != next || closing) return;
                mapStatus.Text = $"{next.Note} · {live.Complete}/{live.Total} 张" +
                    (live.Failed > 0 ? $" · {live.Failed} 张暂不可用" : "");
                preview.Invalidate();
            };
        }
        UpdateRenderer();
    }

    private void UpdateRenderer()
    {
        if (map is not null) preview.SetRenderer(new Renderer(MapFlight, map, 512, map.View.Following ? PointF.Empty : MapAdjustment, Smoothing, Camera, Style, limitFollow.Checked, (float)panDeadZone.Value));
    }

    private async Task RefreshMap(bool explicitLoad = false)
    {
        trimRefresh.Stop();
        reloadOnlineFollow = false;
        if (closing || (explicitLoad && mapRequest is not null)) return;
        StopMapLoading();
        int diameter = ViewDiameter;
        if (diameter > 0 && !explicitLoad)
        {
            string note = (MapSource)source.SelectedIndex == MapSource.Grid
                ? "离线网格 · 跟随飞机"
                : "预览使用离线网格。点「加载底图」获取在线地图。";
            SetMap(Maps.Grid(MapFlight, InputCoordinates, note, diameter));
            return;
        }
        var selected = (MapSource)source.SelectedIndex;
        if (demo && !explicitLoad && selected == MapSource.Auto) selected = MapSource.Grid;
        OsmTileSource tileSource;
        try
        {
            tileSource = selected == MapSource.Grid ? OsmTileSource.Public
                : OsmTileSource.Parse(tileTemplate.Text, tileAttribution.Text);
        }
        catch (ArgumentException ex)
        {
            mapStatus.Text = ex.Message;
            return;
        }
        using var request = new CancellationTokenSource();
        mapRequest = request;
        mapStatus.Text = "正在规划底图…";
        mapProgress.Visible = cancelMap.Visible = true;
        mapProgress.Style = ProgressBarStyle.Marquee;
        var reporter = new Progress<MapProgress>(value =>
        {
            if (mapRequest != request || request.IsCancellationRequested || closing) return;
            mapStatus.Text = value.Total > 0 ? $"{value.Stage} · {value.Completed}/{value.Total}" : value.Stage;
            mapProgress.Style = value.Total > 0 ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
            if (value.Total > 0)
            {
                mapProgress.Value = 0;
                mapProgress.Maximum = value.Total;
                mapProgress.Value = value.Completed;
            }
        });
        try
        {
            var next = diameter > 0
                ? await Maps.Follow(MapFlight, selected, InputCoordinates, key.Text.Trim(), tileSource, diameter, Style.CoverageRadius + (limitFollow.Checked ? Style.CoverageRadius : Camera.MaximumRearOffset + FollowTrack.MaximumPanLag) + FollowCurve.MaximumCorrection,
                    ConfirmAmapRequests, reporter, request.Token)
                : await Maps.Load(MapFlight, selected, InputCoordinates, key.Text.Trim(), tileSource, Style.Shape, reporter, request.Token);
            if (request.IsCancellationRequested || closing)
            {
                next?.Dispose();
                if (mapRequest == request && !closing) mapStatus.Text = "已取消底图加载。";
            }
            else if (next is not null) SetMap(next);
            else mapStatus.Text = map?.Note ?? "已取消底图请求。";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (mapRequest == request && !closing) mapStatus.Text = "已取消底图加载。";
        }
        finally
        {
            if (mapRequest == request) StopMapLoading();
        }
    }

    private void StopMapLoading()
    {
        mapRequest?.Cancel();
        mapRequest = null;
        mapProgress.Visible = cancelMap.Visible = false;
    }

    private bool? ConfirmAmapRequests((int Needed, string Note)? clear, (int Needed, Size Size, string Note)? single)
    {
        const string title = "高德地图用量";
        if (clear is { } detail && single is { } option)
        {
            var choice = MessageBox.Show(this,
                $"是：下载高细节分段图，本地拼接，预计新增 {detail.Needed} 次请求（限流重试另计）。{ScaleHint(detail.Note)}\n否：使用一张地图（{option.Size.Width} × {option.Size.Height}），预计新增 {option.Needed} 次请求（限流重试另计），细节会减少。{ScaleHint(option.Note)}\n取消：保持当前底图。",
                title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            return choice == DialogResult.Cancel ? null : choice == DialogResult.No;
        }
        string message = single is { } image
            ? $"一张底图（{image.Size.Width} × {image.Size.Height}）可覆盖航线，预计新增 {image.Needed} 次请求（限流重试另计）。{ScaleHint(image.Note)}是否加载？"
            : $"高细节分段图将在本地拼接，预计新增 {clear?.Needed} 次请求（限流重试另计）。{ScaleHint(clear?.Note ?? "")}是否加载？";
        return MessageBox.Show(this, message, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
            == DialogResult.OK ? single.HasValue : null;
    }

    private static string ScaleHint(string note) => note.Length == 0 ? "" : $"{note}，地图文字会随图放大。";

    private void ShowTime(double time)
    {
        current = time;
        movingSeek = true;
        seek.Value = (int)Math.Clamp(Math.Round(seek.Maximum * time / duration), 0, seek.Maximum);
        movingSeek = false;
        timestamp.Text = $"{FormatTime(time, precise: true)} / {FormatTime(duration, precise: true)}";
        preview.Time = time - (double)offset.Value;
        preview.Invalidate();
    }

    private static string FormatTime(double seconds, bool precise = false)
    {
        var t = TimeSpan.FromSeconds(seconds);
        string fraction = precise ? $"{t.Milliseconds:000}" : $"{t.Milliseconds / 100}";
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{fraction}"
            : $"{t.Minutes:00}:{t.Seconds:00}.{fraction}";
    }

    private void Pause()
    {
        timer.Stop();
        watch.Stop();
        play.Text = "播放";
    }

    private bool TryFps(out double rate)
    {
        var pieces = fps.Text.Trim().Replace(',', '.').Split('/');
        bool ok = double.TryParse(pieces[0], NumberStyles.Float, CultureInfo.InvariantCulture, out rate);
        if (pieces.Length == 2 && double.TryParse(pieces[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double denominator))
            rate /= denominator;
        else if (pieces.Length != 1) return false;
        // Preserve common Premiere rates when entered in their two-decimal display form.
        rate = rate switch { 23.976 or 23.98 => 24000d / 1001, 29.97 => 30000d / 1001, 59.94 => 60000d / 1001, _ => rate };
        return ok && rate is >= 1 and <= 240;
    }

    private async Task Export(ExportKind kind)
    {
        if (map is null || exportRequest is not null || closing) return;
        if (trimRefresh.Enabled || (trimmedFlight is not null && mapRequest is not null))
        {
            exportStatus.Text = "请等航段底图更新完成后再导出。";
            return;
        }
        if (kind == ExportKind.Video && !File.Exists(AlphaVideo.Executable))
        {
            exportStatus.Text = "缺少 MOV 编码器，请完整解压便携包后重试。";
            return;
        }
        bool animated = kind != ExportKind.Image;
        if (map.LiveTiles is not null && !animated)
        {
            Pause();
            preview.Refresh();
            if (!map.LiveTiles.Ready)
            {
                exportStatus.Text = "请等当前视窗的底图加载完成后再导出单张 PNG。";
                return;
            }
        }
        double rate = 30;
        if (animated && !TryFps(out rate))
        {
            exportStatus.Text = "请输入 1–240 的帧率，例如 29.97 或 30000/1001。";
            return;
        }
        double exactFrames = duration * rate;
        int frameCount = animated ? (int)Math.Ceiling(Math.Min(exactFrames, int.MaxValue) - 1e-6) : 1;
        if (animated && !hasVideoDuration && flight.EstimatedFps is double estimated &&
            Math.Abs(rate - estimated) < .00001 && flight.FrameCount is int subtitleFrames)
            frameCount = subtitleFrames;
        int firstFrame = animated ? FrameBoundary(RangeStart, rate, frameCount) : 0;
        if (animated && outPoint.HasValue)
            frameCount = FrameBoundary(RangeEnd, rate, frameCount);
        frameCount -= firstFrame;
        if (frameCount <= 0 || frameCount > 1_000_000)
        {
            exportStatus.Text = "导出区间必须包含 1 至 1,000,000 帧，请核对入点、出点和帧率。";
            return;
        }

        string destination;
        if (kind == ExportKind.Sequence)
        {
            using var dialog = new FolderBrowserDialog { Description = "选择 PNG 序列的保存位置", UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            destination = Path.Combine(dialog.SelectedPath, $"{fileStem}-Minimap-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
        }
        else
        {
            bool isVideo = kind == ExportKind.Video;
            using var dialog = new SaveFileDialog
            {
                Filter = isVideo ? "透明 MOV · ProRes 4444 (*.mov)|*.mov" : "透明 PNG (*.png)|*.png",
                FileName = $"{fileStem}-Minimap.{(isVideo ? "mov" : "png")}"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            destination = dialog.FileName;
        }

        using var request = new CancellationTokenSource();
        exportRequest = request;
        var capturedFlight = MapFlight;
        using var cachedTiles = animated ? map.LiveTiles?.CaptureLoadedTiles() : null;
        using var capturedMap = map.Copy(captureLive: !animated);
        int size = new[] { 512, 768, 1024 }[resolution.SelectedIndex];
        double delay = (double)offset.Value;
        PointF adjustment = capturedMap.View.Following ? PointF.Empty : MapAdjustment;
        double stillTime = current - delay;
        var smoothing = Smoothing;
        var camera = Camera;
        var style = Style;
        bool constrained = limitFollow.Checked;
        float shakeThreshold = (float)panDeadZone.Value;
        SetExporting(true);
        exportStatus.Text = cachedTiles is null ? new ExportProgress(0, frameCount, TimeSpan.Zero).Describe(kind)
            : "正在检查导出所需的公共 OpenStreetMap 本地瓦片…";
        var reporter = new Progress<ExportProgress>(value =>
        {
            if (closing || exportRequest != request) return;
            progress.Value = value.Percent;
            exportStatus.Text = value.Describe(kind);
        });
        try
        {
            exportWork = Task.Run(() => WriteFrames(destination, kind, rate, firstFrame, frameCount,
                capturedFlight, capturedMap, size, delay, stillTime, adjustment, smoothing, camera, style, constrained, shakeThreshold, cachedTiles, reporter, request.Token));
            await exportWork;
            if (!closing) exportStatus.Text = $"已导出 {frameCount:N0} {ExportProgress.Unit(kind)}\n{destination}";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closing) exportStatus.Text = "导出已取消。";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            if (!closing) exportStatus.Text = $"导出失败 · {ex.Message}";
        }
        finally
        {
            exportRequest = null;
            exportWork = null;
            if (!closing) SetExporting(false);
        }
    }

    private static void WriteFrames(string destination, ExportKind kind, double fps, int firstFrame, int count,
        Flight flight, MapResult map, int size, double offset, double stillTime, PointF adjustment, MotionSettings smoothing, FollowCamera camera, MapStyle style, bool constrained, float panDeadZone, OsmTileSnapshot? cachedTiles, IProgress<ExportProgress> progress, CancellationToken ct)
    {
        string temp = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            bool animated = kind != ExportKind.Image;
            using var renderer = new Renderer(flight, map, size, adjustment, smoothing, camera, style, constrained, panDeadZone);
            using var cachedMap = cachedTiles is null ? null : Maps.LoadCachedPublicOsm(map.View, cachedTiles,
                renderer.RequiredTiles(map.View, firstFrame, count, fps, offset, ct), ct).GetAwaiter().GetResult();
            if (cachedMap is not null) renderer.FollowMap = cachedMap.FollowMap;
            if (kind == ExportKind.Sequence) Directory.CreateDirectory(temp);
            using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);

            void Render(Action<Bitmap, int> save)
            {
                var timer = Stopwatch.StartNew();
                TimeSpan lastUpdate = TimeSpan.Zero;
                for (int i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    graphics.Clear(Color.Transparent);
                    renderer.Draw(graphics, animated ? (firstFrame + i) / fps - offset : stillTime, fullRoute: !animated && !map.View.Following);
                    graphics.Flush();
                    save(bitmap, i);
                    int completed = i + 1;
                    TimeSpan elapsed = timer.Elapsed;
                    if (completed != 1 && completed != count && elapsed - lastUpdate < TimeSpan.FromMilliseconds(250))
                        continue;
                    lastUpdate = elapsed;
                    progress.Report(new(completed, count, elapsed));
                }
            }

            if (kind == ExportKind.Video)
                AlphaVideo.Encode(temp, size, fps, write => Render((frame, _) => write(frame)), ct);
            else
                Render((frame, i) => frame.Save(kind == ExportKind.Sequence
                    ? Path.Combine(temp, $"Minimap_{i + 1:D07}.png") : temp, ImageFormat.Png));
            ct.ThrowIfCancellationRequested();
            if (kind == ExportKind.Sequence)
            {
                File.WriteAllText(Path.Combine(temp, "Premiere.txt"), FormattableString.Invariant(
                    $"导入 Minimap_0000001.png 时勾选「图像序列」。\n在「修改 → 解释素材」中设置帧率 {fps:0.#########} fps。\n原视频起始帧（从 0 计）：{firstFrame}。起始时间：{firstFrame / fps:0.###} 秒。帧数：{count}。底图：{cachedMap?.Note ?? map.Note}。\n瓦片服务署名：{map.ExtraAttribution}\nOpenStreetMap 署名信息：https://www.openstreetmap.org/copyright\n"));
                Directory.Move(temp, destination);
            }
            else File.Move(temp, destination, true);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            else File.Delete(temp);
        }
    }

    private void SetExporting(bool value)
    {
        still.Enabled = sequence.Enabled = videoExport.Enabled = !value;
        cancel.Visible = progress.Visible = value;
        progress.Value = 0;
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        if (exportWork is { IsCompleted: false } pending)
        {
            e.Cancel = true;
            closing = true;
            exportRequest?.Cancel();
            try { await pending; }
            catch (Exception) { /* Export handler owns reporting. */ }
            Close();
            return;
        }
        closing = true;
        mapRequest?.Cancel();
        trimRefresh.Dispose();
        timer.Dispose();
        map?.Dispose();
    }
}

internal sealed class Preview : Control
{
    private readonly Bitmap frame = new(512, 512, PixelFormat.Format32bppPArgb);
    private Renderer? renderer;
    public double Time;

    public Preview()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(12, 19, 24);
    }

    public void SetRenderer(Renderer next)
    {
        renderer?.Dispose();
        renderer = next;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.Transparent);
            renderer?.Draw(g, Time);
        }
        int size = Math.Max(1, Math.Min(Width, Height) - 34);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(frame, (Width - size) / 2, (Height - size) / 2, size, size);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            frame.Dispose();
            renderer?.Dispose();
        }
        base.Dispose(disposing);
    }
}
