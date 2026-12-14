using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DJI-Minimap", "settings.json");

    private readonly Label settingsStatus = Note();
    private SavedSettings? savedSettings;

    private sealed record SavedSettings(
        int Source, int Coordinates, int MapMode, int ViewSize, int RouteSmoothing, int HeadingSmoothing,
        decimal AircraftPosition, bool LimitFollow, decimal PanDeadZone, int Shape, decimal BorderWidth,
        int BorderColor, bool ShowNorth, int Resolution, string Fps, decimal Offset,
        string Attribution, string? FlightPath, double Duration, double? InPoint, double? OutPoint,
        decimal MapX, decimal MapY, string? ProtectedKey, string? ProtectedTiles,
        CameraYawMode? YawReference = null, decimal? HorizontalFov = null, decimal? VerticalFov = null,
        string? ProtectedDjiKey = null, Appearance Theme = Appearance.System, bool FitVideo = true,
        AttributionStyle? AttributionStyle = null, string? ProtectedTiandituKey = null,
        int TiandituLayer = 0, bool TiandituLabels = true, string? TiandituNotice = null, int CustomView = 500, int MapDetail = 0, int AltitudeView = DefaultAltitudeView, int OverlayPlacement = 0,
        float OverlayX = .025f, float OverlayY = .85f);

    private void RestoreSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            savedSettings = JsonSerializer.Deserialize<SavedSettings>(File.ReadAllText(SettingsPath));
            if (savedSettings is null) return;
            ApplySettings(savedSettings, credentials: true);
            settingsStatus.Text = "已恢复保存的配置";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException)
        {
            settingsStatus.Text = $"读取配置失败 · {ex.Message}";
        }
    }

    private void SaveSettings()
    {
        if (!TryFps(out _))
        {
            SelectPage(4);
            fps.Focus();
            settingsStatus.Text = "请先输入有效帧率，再保存配置。";
            return;
        }

        string temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var settings = CaptureSettings(credentials: true);
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings));
            File.Move(temp, SettingsPath, overwrite: true);
            savedSettings = settings;
            settingsStatus.Text = "配置已保存";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            settingsStatus.Text = $"保存配置失败 · {ex.Message}";
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private void ApplySettings(SavedSettings s, bool credentials)
    {
        theme = Enum.IsDefined(s.Theme) ? s.Theme : Appearance.System;
        Select(source, s.Source);
        Select(tdLayer, s.TiandituLayer);
        tdLabels.Checked = s.TiandituLabels;
        tdNotice.Text = s.TiandituNotice ?? "";
        Select(coordinates, s.Coordinates);
        Select(mapMode, s.MapMode);
        Select(viewSize, s.ViewSize);
        customView.Value = ClampValue(customView, s.CustomView);
        altitudeView.Value = ClampValue(altitudeView, s.AltitudeView);
        preview.CustomOverlayPosition = new(VideoOverlayGeometry.Normalize(s.OverlayX), VideoOverlayGeometry.Normalize(s.OverlayY));
        Select(overlayPlacement, s.OverlayPlacement);
        Select(mapDetail, s.MapDetail);
        Select(routeSmoothing, s.RouteSmoothing);
        Select(headingSmoothing, s.HeadingSmoothing);
        Select(mapShape, s.Shape);
        Select(resolution, s.Resolution);
        fitVideo.Checked = s.FitVideo;
        if (s.AttributionStyle is { } credit) SetCredit(credit);
        aircraftPosition.Value = ClampValue(aircraftPosition, s.AircraftPosition);
        limitFollow.Checked = s.LimitFollow;
        panDeadZone.Value = ClampValue(panDeadZone, s.PanDeadZone);
        borderWidth.Value = ClampValue(borderWidth, s.BorderWidth);
        borderColor = Color.FromArgb(s.BorderColor);
        showNorth.Checked = s.ShowNorth;
        offset.Value = ClampValue(offset, s.Offset);
        fps.Text = s.Fps ?? "30";
        if (!TryFps(out _)) fps.Text = "30";
        tileAttribution.Text = s.Attribution ?? "";
        if (s.YawReference is CameraYawMode.AircraftForward or CameraYawMode.MapNorth or CameraYawMode.AircraftRelative)
            Select(yawReference, (int)s.YawReference.Value);
        horizontalFov.Value = ClampValue(horizontalFov, s.HorizontalFov);
        verticalFov.Value = ClampValue(verticalFov, s.VerticalFov);
        if (credentials)
        {
            key.Text = Unprotect(s.ProtectedKey);
            tileTemplate.Text = Unprotect(s.ProtectedTiles);
            djiKey.Text = Unprotect(s.ProtectedDjiKey);
            tdKey.Text = Unprotect(s.ProtectedTiandituKey);
        }
    }

    private SavedSettings CaptureSettings(bool credentials)
    {
        var yawMode = (CameraYawMode)yawReference.SelectedIndex;
        if (credentials && yawMode == CameraYawMode.Calibrated) yawMode = CameraYawMode.AircraftForward;
        return new SavedSettings(source.SelectedIndex, coordinates.SelectedIndex, mapMode.SelectedIndex,
            viewSize.SelectedIndex, routeSmoothing.SelectedIndex, headingSmoothing.SelectedIndex,
            aircraftPosition.Value, limitFollow.Checked, panDeadZone.Value, mapShape.SelectedIndex,
            borderWidth.Value, borderColor.ToArgb(), showNorth.Checked, resolution.SelectedIndex, fps.Text,
            offset.Value, tileAttribution.Text, credentials ? flightPath : null, duration, inPoint, outPoint, mapX.Value, mapY.Value,
            credentials ? Protect(key.Text) : null, credentials ? Protect(tileTemplate.Text) : null, yawMode, horizontalFov.Value, verticalFov.Value, credentials ? Protect(djiKey.Text) : null, theme, fitVideo.Checked, Credit,
            credentials ? Protect(tdKey.Text.Trim()) : null, tdLayer.SelectedIndex, tdLabels.Checked, tdNotice.Text.Trim(), (int)customView.Value, mapDetail.SelectedIndex, (int)altitudeView.Value, overlayPlacement.SelectedIndex,
            preview.CustomOverlayPosition.X, preview.CustomOverlayPosition.Y);
    }

    private static string? Protect(string value) => value.Length == 0 ? null :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));

    private static string Unprotect(string? value) => value is null ? "" :
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));

    private static void Select(ComboBox box, int index)
    {
        if (index >= 0 && index < box.Items.Count) box.SelectedIndex = index;
    }

    private static decimal ClampValue(NumericUpDown field, decimal? value) =>
        Math.Clamp(value ?? field.Value, field.Minimum, field.Maximum);
}
