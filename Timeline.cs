namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly Label trimStatus = new() { AutoSize = true, ForeColor = Muted };
    private double? inPoint, outPoint;
    private Flight? trimmedFlight;
    private Flight MapFlight => trimmedFlight ?? flight;
    private bool reloadOnlineFollow;
    private readonly System.Windows.Forms.Timer trimRefresh = new() { Interval = 400 };
    private double RangeStart => inPoint ?? 0;
    private double RangeEnd => outPoint ?? duration;

    private Control BuildTrimControls()
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        var markIn = MakeButton("设为入点");
        var markOut = MakeButton("设为出点");
        var reset = MakeButton("清除入出点");
        markIn.Click += (_, _) => MarkTrim(start: true);
        markOut.Click += (_, _) => MarkTrim(start: false);
        reset.Click += (_, _) =>
        {
            if (loading || trimmedFlight is null) return;
            SetTrim(null, null);
            RefreshTrimmedMap();
        };
        trimRefresh.Tick += async (_, _) => await RefreshMap(explicitLoad: reloadOnlineFollow);
        row.Controls.AddRange([markIn, markOut, reset, trimStatus]);
        return row;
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
        trimStatus.Text = trimmedFlight is not null
            ? $"航段 {FormatTime(RangeStart, precise: true)} – {FormatTime(RangeEnd, precise: true)}"
            : "航段 · 全程";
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
        reloadOnlineFollow |= ViewDiameter > 0 &&
            (map?.Source is MapSource.Amap or MapSource.Osm || mapRequest is not null);
        StopMapLoading();
        SetMap(Maps.Grid(MapFlight, InputCoordinates, diameter: ViewDiameter, overviewShape: Style.Shape));
        trimRefresh.Stop();
        trimRefresh.Start();
    }

    private static int FrameBoundary(double time, double rate, int total) =>
        (int)Math.Clamp(Math.Ceiling(time * rate - 1e-6), 0, total);
}
