namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly Label trimStatus = Note();
    private double? inPoint, outPoint;
    private Flight? trimmedFlight;
    private Flight MapFlight => trimmedFlight ?? flight;
    private bool reloadOnlineFollow;
    private readonly System.Windows.Forms.Timer trimRefresh = new() { Interval = 400 };
    private double RangeStart => inPoint ?? 0;
    private double RangeEnd => outPoint ?? duration;

    private readonly CommandButton markIn = MakeButton("设为入点");
    private readonly CommandButton markOut = MakeButton("设为出点");
    private readonly CommandButton reset = MakeButton("清除入出点", ButtonRole.Quiet);

    private void ClearTrim()
    {
        if (loading || trimmedFlight is null) return;
        SetTrim(null, null);
        RefreshTrimmedMap();
    }

    private void StepFrame(int direction)
    {
        if (!TryFps(out double rate)) { SelectPage(4); fps.Focus(); exportStatus.Text = "请先输入有效帧率。"; return; }
        Pause();
        double frame = current * rate;
        double next = direction < 0 ? Math.Ceiling(frame - 1e-6) - 1 : Math.Floor(frame + 1e-6) + 1;
        ShowTime(Math.Clamp(next / rate, 0, duration));
    }

    private void MarkTrim(bool start)
    {
        if (loading) return;
        Pause();
        if (start ? current >= RangeEnd : current <= RangeStart)
        {
            trimStatus.Text = start ? "入点必须早于出点" : "出点必须晚于入点";
            return;
        }

        SetTrim(start ? current : inPoint, start ? outPoint : current);
        RefreshTrimmedMap();
    }

    private void SetTrim(double? start, double? end)
    {
        inPoint = start is >= 0 && start < duration ? start : null;
        outPoint = end > RangeStart && end < duration ? end : null;
        UpdateTrimmedFlight();
        seek.SetRange(RangeStart / duration, RangeEnd / duration);
        reset.Enabled = trimmedFlight is not null;
        trimStatus.Text = trimmedFlight is not null
            ? $"航段 {FormatTime(RangeStart, precise: true)} – {FormatTime(RangeEnd, precise: true)}"
            : "航段 · 全程";
        rangeSummary.Text = $"{trimStatus.Text}  ·  时长 {FormatTime(RangeEnd - RangeStart, true)}";
        tips.SetToolTip(trimStatus, rangeSummary.Text);
    }

    private void UpdateTrimmedFlight()
    {
        double delay = (double)offset.Value;
        trimmedFlight = inPoint.HasValue || outPoint.HasValue
            ? flight.Slice(RangeStart - delay, RangeEnd - delay)
            : null;
    }

    private void RefreshTrimmedMap()
    {
        reloadOnlineFollow |= !UsingTianditu && ViewDiameter > 0 &&
            (map?.Source is MapSource.Amap or MapSource.Osm || mapRequest is not null);
        StopMapLoading();
        SetMap(Maps.Grid(MapFlight, InputCoordinates, diameter: ViewDiameter, overviewShape: Style.Shape));
        trimRefresh.Stop();
        trimRefresh.Start();
    }

    private static int FrameBoundary(double time, double rate, int total) =>
        (int)Math.Clamp(Math.Ceiling(time * rate - 1e-6), 0, total);
}
