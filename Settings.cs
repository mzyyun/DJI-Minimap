using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DJI-Minimap", "settings.json");

    private readonly Label settingsStatus = new() { AutoSize = true, ForeColor = Muted };
    private SavedSettings? savedSettings;

    private sealed record SavedSettings(
        int Source, int Coordinates, int MapMode, int ViewSize, int RouteSmoothing, int HeadingSmoothing,
        decimal AircraftPosition, bool LimitFollow, decimal PanDeadZone, int Shape, decimal BorderWidth,
        int BorderColor, bool ShowNorth, int Resolution, string Fps, decimal Offset,
        string Attribution, string? FlightPath, double Duration, double? InPoint, double? OutPoint,
        decimal MapX, decimal MapY, string? ProtectedKey, string? ProtectedTiles);

    private void RestoreSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            savedSettings = JsonSerializer.Deserialize<SavedSettings>(File.ReadAllText(SettingsPath));
            if (savedSettings is null) return;
            var s = savedSettings;
            Select(source, s.Source);
            Select(coordinates, s.Coordinates);
            Select(mapMode, s.MapMode);
            Select(viewSize, s.ViewSize);
            Select(routeSmoothing, s.RouteSmoothing);
            Select(headingSmoothing, s.HeadingSmoothing);
            Select(mapShape, s.Shape);
            Select(resolution, s.Resolution);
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
            key.Text = Unprotect(s.ProtectedKey);
            tileTemplate.Text = Unprotect(s.ProtectedTiles);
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
            settingsStatus.Text = "请先输入有效帧率，再保存配置。";
            return;
        }

        string temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var settings = new SavedSettings(source.SelectedIndex, coordinates.SelectedIndex, mapMode.SelectedIndex,
                viewSize.SelectedIndex, routeSmoothing.SelectedIndex, headingSmoothing.SelectedIndex,
                aircraftPosition.Value, limitFollow.Checked, panDeadZone.Value, mapShape.SelectedIndex,
                borderWidth.Value, borderColor.ToArgb(), showNorth.Checked, resolution.SelectedIndex, fps.Text,
                offset.Value, tileAttribution.Text, flightPath, duration, inPoint, outPoint, mapX.Value, mapY.Value,
                Protect(key.Text), Protect(tileTemplate.Text));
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
