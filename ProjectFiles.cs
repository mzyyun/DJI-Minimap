using System.Text.Json;
using System.Text.Json.Serialization;

namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private const string ProjectFilter = "DJI 小地图项目 (*.djiminimap)|*.djiminimap";
    private readonly CommandButton openProject = MakeButton("打开项目");
    private readonly CommandButton saveProject = MakeButton("保存项目");
    private bool restoringProject;
    private string? currentProject;

    private sealed record ProjectFile(int Version, string Srt, string? Video, string? Camera,
        SavedSettings Settings, double Playhead, bool VideoOverlay, int CameraMode, decimal LogOffset,
        decimal ViewRange, double? YawCalibration);

    private static readonly JsonSerializerOptions ProjectJson = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private void AddProjectControls()
    {
        Section(0, "项目");
        pages[0].Add(Actions(openProject, saveProject), 42);
        Register(0, openProject.Text, openProject);
        Register(0, saveProject.Text, saveProject);
        tips.SetToolTip(openProject, "打开项目 · Ctrl+Alt+O");
        tips.SetToolTip(saveProject, "保存项目 · Ctrl+Alt+S");
        openProject.Click += async (_, _) =>
        {
            if (loading || closing || cameraImport is not null) return;
            using var dialog = new OpenFileDialog { Filter = ProjectFilter, RestoreDirectory = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) await OpenProjectFile(dialog.FileName);
        };
        saveProject.Click += (_, _) => SaveProjectFile();
    }

    private void SaveProjectFile()
    {
        if (loading || closing || cameraImport is not null) return;
        if (flightPath is null)
        {
            settingsStatus.Text = "请先打开真实 SRT，再保存项目。";
            Report(settingsStatus, 0);
            return;
        }
        if (!TryFps(out _))
        {
            SelectPage(4);
            fps.Focus();
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = ProjectFilter, DefaultExt = "djiminimap", AddExtension = true, RestoreDirectory = true,
            FileName = currentProject is null ? fileStem : Path.GetFileName(currentProject),
            InitialDirectory = Path.GetDirectoryName(currentProject ?? flightPath)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        string directory = Path.GetDirectoryName(path)!;
        string temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        string? Relative(string? asset) => asset is null ? null : Path.GetRelativePath(directory, asset);
        try
        {
            var project = new ProjectFile(1, Relative(flightPath)!, Relative(matchedVideo), Relative(cameraLogPath),
                CaptureSettings(credentials: false), current, alignVideo.Checked, cameraMode.SelectedIndex,
                logOffset.Value, viewRange.Value, yawCalibration);
            File.WriteAllText(temporary, JsonSerializer.Serialize(project, ProjectJson));
            File.Move(temporary, path, overwrite: true);
            currentProject = path;
            settingsStatus.Text = $"已保存项目 · {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            settingsStatus.Text = $"保存项目失败 · {ex.Message}";
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Report(settingsStatus, 0);
        }
    }

    internal async Task OpenProjectFile(string path)
    {
        if (loading || closing || cameraImport is not null) return;
        loading = true;
        UpdateMetadata();
        settingsStatus.Text = "";
        try
        {
            path = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(path)!;
            var project = JsonSerializer.Deserialize<ProjectFile>(await File.ReadAllTextAsync(path), ProjectJson);
            if (closing) return;
            if (project is not { Version: 1, Settings: not null } || string.IsNullOrWhiteSpace(project.Srt))
                throw new InvalidDataException("项目文件格式或版本不受支持。");
            var subtitle = LocateProjectAsset(directory, project.Srt, "SRT", ".srt");
            if (subtitle is null) { settingsStatus.Text = "已取消打开项目。"; return; }
            var video = LocateProjectAsset(directory, project.Video, "MP4", ".mp4");
            if (project.Video is not null && video is null) { settingsStatus.Text = "已取消打开项目。"; return; }
            var camera = LocateProjectAsset(directory, project.Camera, "DJI 飞行记录", ".txt", ".json");
            if (project.Camera is not null && camera is null) { settingsStatus.Text = "已取消打开项目。"; return; }

            var parsed = await Task.Run(() => Flight.Parse(File.ReadAllText(subtitle)));
            VideoInfo? metadata = null;
            if (video is not null)
            {
                try { metadata = await Task.Run(() => VideoInfo.Read(video)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
            if (closing) return;

            CameraLog? log = null;
            if (camera is not null)
            {
                using var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                cameraImport = request;
                try
                {
                    string readKey = djiKey.Text.Trim();
                    log = await Task.Run(() => CameraLog.Load(camera, readKey, request.Token));
                }
                finally { cameraImport = null; }
            }
            if (closing) return;

            // Resolve and read every asset before changing the active workspace.
            restoringProject = true;
            ClearCameraLog();
            flight = parsed;
            flightPath = subtitle;
            fileStem = Path.GetFileNameWithoutExtension(subtitle);
            demo = false;
            duration = metadata?.Duration > 0 ? metadata.Duration : parsed.Duration;
            hasVideoDuration = metadata?.Duration > 0;
            if (video is not null && !hasVideoDuration && project.Settings.Duration is > 0 and < 1e7)
                duration = project.Settings.Duration;
            SetMatchedVideo(video);
            ApplySettings(project.Settings, credentials: false);
            SetTrim(project.Settings.InPoint, project.Settings.OutPoint);
            mapX.Value = ClampValue(mapX, project.Settings.MapX);
            mapY.Value = ClampValue(mapY, project.Settings.MapY);
            cameraLog = log;
            cameraLogPath = camera;
            logOffset.Value = ClampValue(logOffset, project.LogOffset);
            viewRange.Value = ClampValue(viewRange, project.ViewRange);
            yawCalibration = log is not null && project.YawCalibration is double value && double.IsFinite(value) ? value : null;
            if (yawCalibration.HasValue && project.Settings.YawReference == CameraYawMode.Calibrated)
                Select(yawReference, (int)CameraYawMode.Calibrated);
            Select(cameraMode, project.CameraMode);
            cameraStatus.Text = log is null ? "" : $"已恢复 {log.Count:N0} 条日志采样及对齐设置。";
            UpdateCameraState();
            alignVideo.Checked = project.VideoOverlay;
            Select(appearance, (int)theme);
            ApplyTheme();
            importStatus.Text = $"{Path.GetFileName(subtitle)}\n{flight.Samples.Length:N0} 个坐标 · {FormatTime(duration)}";
            currentProject = path;
            restoringProject = false;
            ResetPreview();
            if ((MapSource)source.SelectedIndex != MapSource.Grid)
                SetMap(Maps.Grid(MapFlight, InputCoordinates, "项目已恢复。按 F5 加载在线底图。", ViewDiameter, Style.Shape));
            ShowTime(Math.Clamp(project.Playhead, 0, duration));
            settingsStatus.Text = $"已打开项目 · {Path.GetFileName(path)}";
        }
        catch (OperationCanceledException)
        {
            settingsStatus.Text = "项目飞行记录读取已取消或超时。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            FormatException or OverflowException or ArgumentException or JsonException or System.ComponentModel.Win32Exception)
        {
            settingsStatus.Text = $"打开项目失败 · {ex.Message}";
        }
        finally
        {
            restoringProject = loading = false;
            if (!closing)
            {
                UpdateMetadata();
                Report(settingsStatus, 0);
            }
        }
    }

    private string? LocateProjectAsset(string directory, string? reference, string label, params string[] extensions)
    {
        if (reference is null) return null;
        var path = Path.GetFullPath(reference, directory);
        bool Supported(string candidate) => extensions.Contains(Path.GetExtension(candidate), StringComparer.OrdinalIgnoreCase);
        if (Supported(path) && File.Exists(path)) return path;
        using var dialog = new OpenFileDialog
        {
            Title = $"重新定位 {label} · {Path.GetFileName(path)}",
            FileName = Path.GetFileName(path),
            Filter = $"{label}|{string.Join(";", extensions.Select(ext => "*" + ext))}",
            InitialDirectory = directory, RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return null;
        if (!Supported(dialog.FileName)) throw new InvalidDataException($"{label} 文件类型不匹配。");
        return dialog.FileName;
    }
}
