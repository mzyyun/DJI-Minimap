using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace DjiMinimap;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window = new MainWindow();
        if (args.Length == 1 && Path.GetExtension(args[0]).Equals(".djiminimap", StringComparison.OrdinalIgnoreCase))
            window.Shown += async (_, _) => await window.OpenProjectFile(args[0]);
        Application.Run(window);
    }
}

internal sealed partial class MainWindow : Form
{
    private readonly Preview preview = new() { AccessibleName = "航迹预览", TabStop = true };
    private readonly TimelineBar seek = new();
    private readonly Label timestamp = Note();
    private readonly Label importStatus = Note();
    private readonly Label mapStatus = Note();
    private readonly Label exportStatus = Note();
    private readonly ChoiceBox routeSmoothing = new();
    private readonly ChoiceBox headingSmoothing = new();
    private MotionSettings Smoothing => new((SmoothingLevel)routeSmoothing.SelectedIndex,
        (SmoothingLevel)headingSmoothing.SelectedIndex);
    private readonly ChoiceBox mapMode = new();
    private readonly NumericUpDown panDeadZone = new()
    {
        Maximum = FollowTrack.MaximumPanDeadZone, Value = FollowTrack.DefaultPanDeadZone
    };
    private readonly CheckBox limitFollow = new() { Text = "视窗到达航线边界时暂停平移", Checked = true };
    private readonly NumericUpDown aircraftPosition = new() { Maximum = 100, Increment = 5 };
    private readonly ChoiceBox mapShape = new();
    private readonly NumericUpDown borderWidth = new() { Maximum = 12, Value = 2 };
    private readonly CheckBox showNorth = new() { Text = "显示北向标", Checked = true };
    private Color borderColor = MapStyle.DefaultBorderColor;
    private MapStyle Style => new((MapShape)mapShape.SelectedIndex, (float)borderWidth.Value, borderColor, showNorth.Checked)
        { Attribution = Credit };
    private FollowCamera Camera => ViewDiameter > 0
        ? new(mapMode.SelectedIndex == 2, Style, (float)(aircraftPosition.Value / 100), AltitudeZoomEnabled) : default;
    private readonly ChoiceBox viewSize = new();
    private readonly NumericUpDown customView = new() { Minimum = 50, Maximum = 50000, Value = 500, Increment = 50, ThousandsSeparator = true };
    private const int DefaultAltitudeView = 1000;
    private readonly NumericUpDown altitudeView = new()
    {
        Minimum = 100, Maximum = 25000, Value = DefaultAltitudeView, Increment = 50, ThousandsSeparator = true
    };
    private readonly ChoiceBox mapDetail = new();
    private int DetailOffset => mapDetail.SelectedIndex switch { 1 => -1, 2 => 1, _ => 0 };
    private bool AltitudeZoomSelected => mapMode.SelectedIndex > 0 && viewSize.SelectedIndex == 4;
    private bool AltitudeZoomEnabled => AltitudeZoomSelected && MapFlight.Samples.Any(s => s.RelativeAltitude.HasValue);
    private bool CustomViewVisible => ViewDiameter > 0 && viewSize.SelectedIndex == 3;

    private void InvalidateMapSettings()
    {
        if (closing || restoringProject) return;
        trimRefresh.Stop();
        reloadOnlineFollow = false;
        StopMapLoading();
        SetMap(Maps.Grid(MapFlight, InputCoordinates, "取景或细节已更新。按 F5 加载在线底图。", ViewDiameter, Style.Shape));
    }

    private static string MapStatusText(MapResult result) => result.Source == MapSource.Grid ? result.Note :
        $"{result.Note} · Z{result.View.Zoom}" +
        (result.View.Zoom < result.View.RequestedZoom ? $"（目标 Z{result.View.RequestedZoom}）" : "") +
        (result.View.RasterScaleNote.Length > 0 ? $" · {result.View.RasterScaleNote}" : "");

    private int ViewDiameter => mapMode.SelectedIndex > 0 ? (viewSize.SelectedIndex + 1) switch
    {
        1 => 250, 2 => 500, 4 => (int)customView.Value, 5 => (int)altitudeView.Value, _ => 1000
    } : 0;
    private readonly ChoiceBox source = new();
    private readonly ChoiceBox coordinates = new();
    private readonly NumericUpDown mapX = new() { Minimum = -256, Maximum = 256 };
    private readonly NumericUpDown mapY = new() { Minimum = -256, Maximum = 256 };
    private CoordinateSystem InputCoordinates => (CoordinateSystem)coordinates.SelectedIndex;
    private PointF MapAdjustment => new((float)mapX.Value, (float)mapY.Value);
    private readonly TextBox tileTemplate = new() { PlaceholderText = "自定义 XYZ 地址（留空用公共瓦片）", UseSystemPasswordChar = true };
    private readonly TextBox tileAttribution = new() { PlaceholderText = "瓦片服务署名（可选）", MaxLength = 64 };
    private readonly TextBox key = new() { PlaceholderText = "高德 Web 服务 Key（可留空）", UseSystemPasswordChar = true };
    private static readonly int[] OutputSizes = [512, 768, 1024];
    private readonly ChoiceBox resolution = new();
    private int OutputSize => OutputSizes[resolution.SelectedIndex];
    private readonly CheckBox fitVideo = new() { Text = "MOV 画幅跟随地图形状", Checked = true };
    private readonly TextBox fps = new() { Text = "30" };
    private readonly NumericUpDown offset = new()
    {
        DecimalPlaces = 3, Minimum = -86400, Maximum = 86400, Increment = .1m
    };
    private readonly CommandButton play = MakeButton("播放", ButtonRole.Normal, CommandIcon.Play);
    private readonly CommandButton still = MakeButton("导出透明 PNG");
    private readonly CommandButton sequence = MakeButton("导出 PNG 序列");
    private readonly CommandButton videoExport = MakeButton("导出透明 MOV", ButtonRole.Primary);
    private readonly CommandButton cancel = MakeButton("取消导出");
    private readonly ProgressBar mapProgress = new() { Height = 10, Visible = false };
    private readonly CommandButton cancelMap = MakeButton("取消底图加载");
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
        if (!Application.ExecutablePath.StartsWith(@"\\", StringComparison.Ordinal))
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        headingFont = new Font(Font, FontStyle.Bold);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        source.Items.AddRange(["自动回退", "优先高德", "优先 OpenStreetMap", "离线网格", "天地图"]);
        tdLayer.Items.AddRange(["矢量地图", "卫星影像"]);
        tdLayer.SelectedIndex = 0;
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
        viewSize.Items.AddRange(["视野直径约 250 米", "视野直径约 500 米", "视野直径约 1 公里", "自定义范围", "随飞行高度自动缩放"]);
        mapDetail.Items.AddRange(["自动", "较低（−1 级）", "较高（+1 级）"]);
        mapDetail.SelectedIndex = 0;
        viewSize.SelectedIndex = 1;
        viewSize.Enabled = false;
        coordinates.Items.AddRange(["SRT 坐标 · WGS-84（GPS）", "SRT 坐标 · GCJ-02（高德）"]);
        coordinates.SelectedIndex = 0;
        mapX.Enabled = mapY.Enabled = false;
        foreach (int size in OutputSizes) resolution.Items.Add($"{size} px");
        resolution.SelectedIndex = 0;
        yawReference.Items.AddRange(["云台朝向 · 跟随飞机机头", "云台偏航 · 相对地图北", "云台偏航 · 相对机身", "云台偏航 · 已校准到机头"]);
        yawReference.SelectedIndex = (int)CameraYawMode.AircraftForward;
        InitializeCredit();
        InitializeOverlayPlacement();
        RestoreSettings();
        viewSize.Enabled = ViewDiameter > 0;
        BuildWorkspace();
        ResumeLayout(true);

        openSrt.Click += async (_, _) => await OpenDialog("DJI 字幕 (*.srt)|*.srt");
        openMp4.Click += async (_, _) => await OpenDialog("航拍视频 (*.mp4)|*.mp4");
        cancelMap.Click += (_, _) =>
        {
            cancelMap.Enabled = false;
            mapRequest?.Cancel();
        };
        refresh.Click += async (_, _) => await RefreshMap(explicitLoad: true);
        source.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        mapMode.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        panDeadZone.ValueChanged += (_, _) => UpdateRenderer();
        limitFollow.CheckedChanged += async (_, _) => await RefreshMap();
        aircraftPosition.ValueChanged += async (_, _) => await RefreshMap();
        mapShape.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        borderWidth.ValueChanged += (_, _) => UpdateRenderer();
        showNorth.CheckedChanged += (_, _) => UpdateRenderer();
        viewSize.SelectionChangeCommitted += (_, _) => InvalidateMapSettings();
        customView.ValueChanged += (_, _) => { if (CustomViewVisible) InvalidateMapSettings(); };
        altitudeView.ValueChanged += (_, _) => { if (AltitudeZoomSelected) InvalidateMapSettings(); };
        mapDetail.SelectionChangeCommitted += (_, _) => InvalidateMapSettings();
        coordinates.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        mapX.ValueChanged += (_, _) => UpdateRenderer();
        mapY.ValueChanged += (_, _) => UpdateRenderer();
        key.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await RefreshMap(explicitLoad: true);
        };
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += async (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) await Import(files); };
        seek.ValueChanged += (_, _) =>
        {
            if (movingSeek) return;
            Pause();
            ShowTime(duration * seek.Value / seek.Maximum);
        };
        seek.FrameStep += StepFrame;
        offset.ValueChanged += (_, _) =>
        {
            if (restoringProject) return;
            ShowTime(current);
            if (trimmedFlight is null) return;
            UpdateTrimmedFlight();
            RefreshTrimmedMap();
        };
        play.Click += (_, _) =>
        {
            if (timer.Enabled) { Pause(); RequestVideoPreview(current); return; }
            if (current < RangeStart || current >= RangeEnd) ShowTime(RangeStart);
            playStart = current;
            watch.Restart();
            timer.Start();
            play.Glyph = CommandIcon.Pause;
            play.Text = "暂停";
        };
        timer.Tick += (_, _) =>
        {
            ShowTime(Math.Min(RangeEnd, playStart + watch.Elapsed.TotalSeconds));
            if (current >= RangeEnd) { Pause(); RequestVideoPreview(current); }
        };
        still.Click += async (_, _) => await Export(ExportKind.Image);
        sequence.Click += async (_, _) => await Export(ExportKind.Sequence);
        videoExport.Click += async (_, _) => await Export(ExportKind.Video);
        cancel.Click += (_, _) =>
        {
            cancel.Enabled = false;
            exportRequest?.Cancel();
        };
        LoadDemo(resetFps: false);
    }

    private void LoadDemo(bool resetFps = true)
    {
        if (loading) return;
        ClearCameraLog();
        SetMatchedVideo(null);
        currentProject = null;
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
        var projectFile = files.FirstOrDefault(p => Path.GetExtension(p).Equals(".djiminimap", StringComparison.OrdinalIgnoreCase));
        if (projectFile is not null) { await OpenProjectFile(projectFile); return; }
        string? subtitle = files.FirstOrDefault(p => Path.GetExtension(p).Equals(".srt", StringComparison.OrdinalIgnoreCase));
        string? video = files.FirstOrDefault(p => Path.GetExtension(p).Equals(".mp4", StringComparison.OrdinalIgnoreCase));
        if (subtitle is null && video is null) { importStatus.Text = "请选择 SRT 或 MP4 文件。"; return; }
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
        UpdateMetadata();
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
                ClearCameraLog();
                flight = parsed;
                flightPath = subtitle;
                currentProject = null;
                fileStem = Path.GetFileNameWithoutExtension(subtitle!);
                demo = false;
                fps.Text = savedSettings?.Fps ?? "30";
            }
            SetMatchedVideo(video);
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
        finally { loading = false; if (!closing) UpdateMetadata(); }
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
        UpdateMetadata();
        mapStatus.Text = MapStatusText(next);
        if (next.LiveTiles is { } live)
        {
            live.Changed += () =>
            {
                if (map != next || closing) return;
                mapStatus.Text = $"{MapStatusText(next)} · {live.Complete}/{live.Total} 张" +
                    (live.Failed > 0 ? $" · {live.Failed} 张暂不可用" : "");
                preview.Invalidate();
            };
        }
        UpdateRenderer();
    }

    private void UpdateRenderer()
    {
        if (restoringProject) return;
        UpdateGroundDistance();
        if (map is not null) preview.SetRenderer(new Renderer(MapFlight, map, 512, map.View.Following ? PointF.Empty : MapAdjustment, Smoothing, Camera, Style, limitFollow.Checked, (float)panDeadZone.Value, CaptureCameraOverlay()));
        if (map?.Source == MapSource.Grid) RefreshCreditPreview();
    }

    private async Task RefreshMap(bool explicitLoad = false)
    {
        trimRefresh.Stop();
        reloadOnlineFollow = false;
        if (closing || restoringProject || (explicitLoad && mapRequest is not null)) return;
        StopMapLoading();
        int diameter = ViewDiameter;
        var selected = (MapSource)source.SelectedIndex;
        TiandituSource? tianditu = null;
        if (selected == MapSource.Tianditu)
        {
            string hint = "当前为离线网格。点击「加载底图」获取当前航段的天地图。";
            try { tianditu = new(tdKey.Text, (TiandituLayer)tdLayer.SelectedIndex, tdLabels.Checked); }
            catch (ArgumentException ex) { hint = ex.Message + " 当前为离线网格。"; }
            if (!explicitLoad || tianditu is null)
            {
                SetMap(Maps.Grid(MapFlight, InputCoordinates, hint, diameter, Style.Shape));
                return;
            }
        }
        if (diameter > 0 && !explicitLoad)
        {
            string note = (MapSource)source.SelectedIndex == MapSource.Grid
                ? "离线网格 · 跟随飞机"
                : "预览使用离线网格。点「加载底图」获取在线地图。";
            SetMap(Maps.Grid(MapFlight, InputCoordinates, note, diameter));
            return;
        }
        if (demo && !explicitLoad && selected == MapSource.Auto) selected = MapSource.Grid;
        OsmTileSource tileSource;
        try
        {
            tileSource = selected is MapSource.Grid or MapSource.Tianditu ? OsmTileSource.Public
                : OsmTileSource.Parse(tileTemplate.Text, tileAttribution.Text);
        }
        catch (ArgumentException ex)
        {
            mapStatus.Text = ex.Message;
            return;
        }
        using var request = new CancellationTokenSource();
        mapRequest = request;
        refresh.Enabled = false;
        mapStatus.Text = "正在规划底图…";
        cancelMap.Enabled = true;
        mapProgress.Visible = cancelMap.Visible = true;
        mapProgress.Style = ProgressBarStyle.Marquee;
        UpdateActivity();
        IProgress<MapProgress> reporter = new Progress<MapProgress>(value =>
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
            var route = MapFlight;
            var input = InputCoordinates;
            var style = Style;
            float radius = style.CoverageRadius + (limitFollow.Checked ? style.CoverageRadius :
                Camera.MaximumRearOffset + FollowTrack.MaximumPanLag) + FollowCurve.MaximumCorrection;
            bool altitudeZoom = AltitudeZoomEnabled;
            if (altitudeZoom) radius /= FollowTrack.MinimumAltitudeScale;
            int detail = DetailOffset;
            MapResult? next;
            if (tianditu is not null)
            {
                next = await Task.Run(() => Maps.LoadTianditu(route, input, tianditu,
                    style.Shape, diameter, radius, reporter, request.Token, detail), request.Token);
                if (next.Source == MapSource.Tianditu) next = next with { ExtraAttribution = tdNotice.Text.Trim() };
            }
            else if (diameter > 0)
                next = await Maps.Follow(route, selected, input, key.Text.Trim(), tileSource, diameter, radius,
                    ConfirmAmapRequests, reporter, request.Token, detail);
            else
                next = await Maps.Load(route, selected, input, key.Text.Trim(), tileSource, style.Shape, reporter, request.Token, detail);
            if (altitudeZoom && next is { FollowMap: not null } && next.View.Zoom > 1 &&
                (next.Source == MapSource.Amap || next.View.Zoom == next.View.RequestedZoom) &&
                route.Samples.Any(s => FollowTrack.AltitudeScale(s.RelativeAltitude) < .72f) &&
                (next.Source is MapSource.Amap or MapSource.Tianditu || next.Source == MapSource.Osm && !tileSource.IsPublic))
            {
                try
                {
                    reporter.Report(new("正在加载远景层级"));
                    using var wide = next.Source == MapSource.Tianditu && tianditu is not null
                        ? await Task.Run(() => Maps.LoadTianditu(route, input, tianditu,
                            style.Shape, diameter, radius, reporter, request.Token, detail - 1), request.Token)
                        : next.Source == MapSource.Amap
                        ? await Maps.Follow(route, MapSource.Amap, input, key.Text.Trim(), tileSource, diameter, radius,
                            (plan, _) => ConfirmAmapWideRequests(plan?.Needed ?? 0), reporter, request.Token,
                            detail, maxAmapZoom: next.View.Zoom - 1)
                        : await Maps.Follow(route, MapSource.Osm, input, "", tileSource, diameter, radius,
                            ConfirmAmapRequests, reporter, request.Token, detail - 1);
                    if (wide is { FollowMap: { } patch } && wide.Source == next.Source && wide.View.Zoom < next.View.Zoom)
                        next = next with { WideMap = patch with { Image = new Bitmap(patch.Image) },
                            Note = $"{next.Note} · 远景 Z{wide.View.Zoom}" };
                    else next = next with { Note = next.Note + " · 远景沿用主底图" };
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
            }
            if (request.IsCancellationRequested || closing)
            {
                next?.Dispose();
                if (mapRequest == request && !closing) mapStatus.Text = "已取消底图加载。";
            }
            else if (next is not null) SetMap(next);
            else mapStatus.Text = map is { } currentMap ? MapStatusText(currentMap) : "已取消底图请求。";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (mapRequest == request && !closing) mapStatus.Text = "已取消底图加载。";
        }
        finally
        {
            if (mapRequest == request)
            {
                StopMapLoading();
                Report(mapStatus, 1);
            }
        }
    }

    private void StopMapLoading()
    {
        mapRequest?.Cancel();
        mapRequest = null;
        refresh.Enabled = true;
        mapProgress.Visible = cancelMap.Visible = false;
        UpdateActivity();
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

    private bool? ConfirmAmapWideRequests(int needed) =>
        MessageBox.Show(this,
            $"远景层级预计新增 {needed} 次高德请求（限流重试另计）。取消会保留已加载的主底图。",
            "加载高德远景层级", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            == DialogResult.OK ? false : null;

    private static string ScaleHint(string note) => note.Length == 0 ? "" : $"{note}，地图文字会随图放大。";

    private void ShowTime(double time)
    {
        current = time;
        movingSeek = true;
        seek.Value = (int)Math.Clamp(Math.Round(seek.Maximum * time / duration), 0, seek.Maximum);
        movingSeek = false;
        timestamp.Text = $"{FormatTime(time, precise: true)} / {FormatTime(duration, precise: true)}";
        preview.Time = time - (double)offset.Value;
        RequestVideoPreview(time);
        UpdateGroundDistance();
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
        play.Glyph = CommandIcon.Play;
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
        if (UsingTianditu && map.Source != MapSource.Tianditu)
        {
            exportStatus.Text = "天地图尚未就绪，请先加载底图，或选择离线网格导出。";
            return;
        }
        if (trimRefresh.Enabled || ((trimmedFlight is not null || UsingTianditu) && mapRequest is not null))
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
            SelectPage(4);
            fps.Focus();
            fps.SelectAll();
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
        int size = OutputSize;
        bool fit = fitVideo.Checked;
        double delay = (double)offset.Value;
        PointF adjustment = capturedMap.View.Following ? PointF.Empty : MapAdjustment;
        double stillTime = current - delay;
        var smoothing = Smoothing;
        var camera = Camera;
        var style = Style;
        bool constrained = limitFollow.Checked;
        float shakeThreshold = (float)panDeadZone.Value;
        var overlay = CaptureCameraOverlay();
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
                capturedFlight, capturedMap, size, fit, delay, stillTime, adjustment, smoothing, camera, style, constrained, shakeThreshold, overlay, cachedTiles, reporter, request.Token));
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
            if (!closing)
            {
                SetExporting(false);
                Report(exportStatus, 4);
            }
        }
    }

    private static void WriteFrames(string destination, ExportKind kind, double fps, int firstFrame, int count,
        Flight flight, MapResult map, int size, bool fit, double offset, double stillTime, PointF adjustment, MotionSettings smoothing, FollowCamera camera, MapStyle style, bool constrained, float panDeadZone, CameraOverlay? overlay, OsmTileSnapshot? cachedTiles, IProgress<ExportProgress> progress, CancellationToken ct)
    {
        string temp = destination + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            bool animated = kind != ExportKind.Image;
            using var renderer = new Renderer(flight, map, size, adjustment, smoothing, camera, style, constrained, panDeadZone, overlay);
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
                    renderer.Draw(graphics, bitmap, animated ? (firstFrame + i) / fps - offset : stillTime, fullRoute: !animated && !map.View.Following);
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
                AlphaVideo.Encode(temp, VideoFrame.Crop(size, style.Shape, fit), fps,
                    write => Render((frame, _) => write(frame)), ct);
            else
                Render((frame, i) => frame.Save(kind == ExportKind.Sequence
                    ? Path.Combine(temp, $"Minimap_{i + 1:D07}.png") : temp, ImageFormat.Png));
            ct.ThrowIfCancellationRequested();
            if (kind == ExportKind.Sequence)
            {
                string credit = MapCredit.Text(map.Source);
                if (map.ExtraAttribution.Length > 0) credit += " " + map.ExtraAttribution;
                if (map.Source == MapSource.Osm) credit += " https://www.openstreetmap.org/copyright";
                File.WriteAllText(Path.Combine(temp, "Premiere.txt"), FormattableString.Invariant(
                    $"导入 Minimap_0000001.png 时勾选「图像序列」。\n在「修改 → 解释素材」中设置帧率 {fps:0.#########} fps。\n原视频起始帧（从 0 计）：{firstFrame}。起始时间：{firstFrame / fps:0.###} 秒。帧数：{count}。底图：{MapStatusText(cachedMap ?? map)}。\n地图署名：{credit}\n"));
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
        cancel.Enabled = true;
        cancel.Visible = progress.Visible = value;
        progress.Value = 0;
        UpdateActivity();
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
        cameraImport?.Cancel();
        trimRefresh.Dispose();
        StopVideoPreview();
        timer.Dispose();
        map?.Dispose();
    }
}

internal sealed partial class Preview : Control
{
    private readonly Bitmap frame = new(512, 512, PixelFormat.Format32bppPArgb);
    private Renderer? renderer;
    public double Time;

    public Preview()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
    }

    public void SetCredit(AttributionStyle options, MapSource? sampleSource, string? extra)
    {
        if (renderer is null) return;
        renderer.SetCredit(options, sampleSource, extra);
        Invalidate();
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
            renderer?.Draw(g, frame, videoFrame is null ? Time : videoTime - VideoOffset);
        }
        if (renderer is null) return;
        var layout = PreviewGeometry.Fit(ClientSize, DeviceDpi, renderer.MapBounds);
        var video = DrawVideo(e.Graphics);
        var destination = video.IsEmpty ? layout.Destination : PositionOverlay(video, layout.Source.Size);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(frame, destination, layout.Source, GraphicsUnit.Pixel);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3), ForeColor, BackColor);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            videoFrame?.Dispose();
            frame.Dispose();
            renderer?.Dispose();
        }
        base.Dispose(disposing);
    }
}
