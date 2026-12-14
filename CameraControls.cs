namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private CameraLog? cameraLog;
    private string? cameraLogPath;
    private double? yawCalibration;
    private CancellationTokenSource? cameraImport;
    private readonly Label cameraStatus = Note();
    private readonly Label groundDistance = Note();
    private readonly ChoiceBox cameraMode = new();
    private readonly ChoiceBox yawReference = new();
    private readonly TextBox djiKey = new() { UseSystemPasswordChar = true, PlaceholderText = "DJI App Key（加密 TXT 使用）" };
    private readonly NumericUpDown logOffset = new() { Minimum = -86400, Maximum = 86400, DecimalPlaces = 3, Increment = .1m };
    private readonly NumericUpDown horizontalFov = new() { Minimum = 5, Maximum = 160, Value = 75 };
    private readonly NumericUpDown verticalFov = new() { Minimum = 5, Maximum = 160, Value = 50 };
    private readonly CommandButton sync = MakeButton("GPS 自动对齐");
    private readonly CommandButton calibrate = MakeButton("用当前帧校准云台到机头");
    private readonly NumericUpDown viewRange = new() { Minimum = 10, Maximum = 10000, Value = 300, Increment = 10 };

    private CameraOverlay? CaptureCameraOverlay() => cameraLog is null
        ? null : new(cameraLog, (double)logOffset.Value, cameraMode.SelectedIndex > 0, (CameraYawMode)yawReference.SelectedIndex,
            cameraMode.SelectedIndex == 2, (double)horizontalFov.Value, (double)verticalFov.Value, (double)viewRange.Value, yawCalibration);

    private void AddCameraControls()
    {
        cameraMode.Items.AddRange(["关闭", "方向扇形", "地面覆盖（平坦地面估算）"]);
        cameraMode.SelectedIndex = 0;
        var import = MakeButton("导入 DJI 飞行记录");
        calibrate.Click += (_, _) => CalibrateCameraYaw();
        import.Click += async (_, _) => await ImportCameraLog(import);
        sync.Click += (_, _) => AlignCameraLog();
        foreach (var box in new[] { cameraMode, yawReference })
            box.SelectionChangeCommitted += (_, _) => UpdateRenderer();
        foreach (var number in new[] { logOffset, horizontalFov, verticalFov, viewRange })
            number.ValueChanged += (_, _) => UpdateRenderer();
        Section(3, "飞行记录");
        pages[3].Add(noCamera, 0, () => cameraLog is null);
        Single(3, "DJI App Key · 加密 TXT 使用", djiKey);
        Register(3, import.Text, import);
        pages[3].Add(Actions(import), 42);
        pages[3].Add(cameraStatus, 0);
        pages[3].Add(Actions(Field(3, "日志偏移 (秒)", logOffset), sync), 66);
        Register(3, sync.Text, sync);
        Section(3, "云台视角");
        Single(3, "显示方式", cameraMode);
        Single(3, "偏航参考系", yawReference);
        pages[3].Add(Actions(calibrate), 42);
        Register(3, calibrate.Text, calibrate);
        Pair(3, "水平视场 (°)", horizontalFov, "垂直视场 (°)", verticalFov);
        Single(3, "方向扇形长度 (米)", viewRange, () => cameraMode.SelectedIndex == 1);
        pages[3].Add(groundDistance, 0, () => cameraMode.SelectedIndex == 2);
        cameraMode.SelectedIndexChanged += (_, _) => pages[3].Reflow();
        cameraStatus.TextChanged += (_, _) => UpdateCameraState();
        UpdateCameraState();
    }

    private void UpdateCameraState()
    {
        sync.Enabled = calibrate.Enabled = cameraLog is not null;
        pages[3].Reflow();
    }

    private void CalibrateCameraYaw()
    {
        if (cameraLog is null)
        {
            cameraStatus.Text = "请先导入并对齐飞行记录。";
            return;
        }

        Pause();
        double time = current - (double)offset.Value + (double)logOffset.Value;
        if (cameraLog.At(time) is not { Yaw: double gimbalYaw, AircraftYaw: double aircraftYaw })
        {
            cameraStatus.Text = "当前位置缺少机身或云台偏航。请移到镜头正对机头且日志完整的一帧。";
            return;
        }

        yawCalibration = CameraOverlay.CalibrationOffset(gimbalYaw, aircraftYaw);
        yawReference.SelectedIndex = (int)CameraYawMode.Calibrated;
        if (cameraMode.SelectedIndex == 0) cameraMode.SelectedIndex = 1;
        cameraStatus.Text = $"已在 {FormatTime(current, precise: true)} 校准云台偏航 {yawCalibration:+0.0;-0.0;0.0}°。";
        UpdateRenderer();
    }

    private void ResetCameraYawCalibration()
    {
        yawCalibration = null;
        if (yawReference.SelectedIndex == (int)CameraYawMode.Calibrated)
            yawReference.SelectedIndex = (int)CameraYawMode.AircraftForward;
    }

    private void UpdateGroundDistance()
    {
        if (cameraMode.SelectedIndex != 2 || !pages[3].Visible) return;

        var sample = cameraLog?.At(current - (double)offset.Value + (double)logOffset.Value);
        string text;
        if (sample is not { Height: > 0, Pitch: not null } frame)
            text = "最远落地点 · 缺少有效高度或俯仰";
        else
        {
            var far = CameraOverlay.FarthestGroundDistance(frame, (double)horizontalFov.Value, (double)verticalFov.Value);
            text = far switch
            {
                null => "最远落地点 · 视野与地面不相交",
                double.PositiveInfinity => "最远落地点 · 达到地平线（平地模型无有限值）",
                >= 1000 => $"最远落地点 · {far.Value / 1000:0.##} 千米",
                _ => $"最远落地点 · {far.Value:0} 米"
            };
            text += $"\n日志高度 {frame.Height:0.#} 米 · 俯仰 {frame.Pitch:0.#}°";
        }
        if (groundDistance.Text != text) groundDistance.Text = text;
    }

    private void AlignCameraLog()
    {
        if (cameraLog is null)
        {
            cameraStatus.Text = "请先导入飞行记录。";
            return;
        }
        var match = demo ? null : cameraLog.Match(flight, InputCoordinates);
        if (match is { } alignment && Math.Abs(alignment.Offset) <= (double)logOffset.Maximum)
        {
            logOffset.Value = (decimal)Math.Round(alignment.Offset, 3);
            cameraStatus.Text = $"已加载 {cameraLog.Count:N0} 条日志采样，{(alignment.UsedRecording ? "录像事件定位，GPS 已校准" : "已按 GPS 对齐")}。";
        }
        else
        {
            cameraStatus.Text = $"已加载 {cameraLog.Count:N0} 条日志采样。请核对日志偏移，正值表示读取更晚的日志。";
        }
    }

    private async Task ImportCameraLog(Button button)
    {
        if (cameraImport is not null || closing || loading) return;
        using var dialog = new OpenFileDialog { Filter = "DJI 飞行记录或标准 JSON (*.txt;*.json)|*.txt;*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        cameraImport = request;
        button.Enabled = false;
        cameraStatus.Text = "正在读取飞行记录…";
        string keyValue = djiKey.Text.Trim();
        try
        {
            var log = await Task.Run(() => CameraLog.Load(dialog.FileName, keyValue, request.Token));
            if (closing || request.IsCancellationRequested) return;
            ResetCameraYawCalibration();
            cameraLog = log;
            cameraLogPath = dialog.FileName;
            logOffset.Value = 0;
            if (cameraMode.SelectedIndex == 0) cameraMode.SelectedIndex = 1;
            AlignCameraLog();
            UpdateRenderer();
        }
        catch (OperationCanceledException)
        {
            if (!closing && cameraStatus.Text == "正在读取飞行记录…") cameraStatus.Text = "飞行记录读取超时或已取消。";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            if (!closing && !request.IsCancellationRequested) cameraStatus.Text = $"导入失败 · {ex.Message}";
        }
        finally
        {
            cameraImport = null;
            if (!closing) button.Enabled = true;
        }
    }

    private void ClearCameraLog()
    {
        cameraImport?.Cancel();
        cameraLog = null;
        cameraLogPath = null;
        UpdateCameraState();
        ResetCameraYawCalibration();
        cameraStatus.Text = "";
    }
}
