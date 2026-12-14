using System.Globalization;
using System.Text.RegularExpressions;

namespace DjiMinimap;

internal record Sample(double Time, double Lon, double Lat, double? RelativeAltitude = null);
internal record Flight(Sample[] Samples, double Duration, double? EstimatedFps = null, int? FrameCount = null)
{
    private static readonly Regex Timing = new(
        @"(?m)^\s*(\d{1,3}:\d{2}:\d{2}[,.]\d{1,3})\s*-->\s*(\d{1,3}:\d{2}:\d{2}[,.]\d{1,3})[^\r\n]*");
    private static readonly Regex Latitude = Coordinate("latitude|lat");
    private static readonly Regex RelativeAltitude = Coordinate("rel_alt|relative_altitude");
    private static readonly Regex Longitude = Coordinate("longitude|lon|lng");
    private static readonly Regex FrameNumber = new(@"\bFrameCnt\s*:\s*(\d+)", RegexOptions.IgnoreCase);

    private static Regex Coordinate(string keys) => new(
        $@"\b(?:{keys})\s*[:=]\s*([+-]?(?:\d+(?:\.\d+)?|\.\d+))", RegexOptions.IgnoreCase);

    private static double Seconds(string text) =>
        TimeSpan.ParseExact(text.Replace(',', '.'), new[] { @"h\:mm\:ss\.FFF", @"hh\:mm\:ss\.FFF" },
            CultureInfo.InvariantCulture).TotalSeconds;

    public static Flight Parse(string text)
    {
        var cues = Timing.Matches(text.TrimStart('\uFEFF'));
        text = text.TrimStart('\uFEFF');
        var points = new SortedDictionary<double, Sample>();
        double duration = 0;
        bool framePerCue = cues.Count >= 24;
        for (int i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            double time = Seconds(cue.Groups[1].Value);
            duration = Math.Max(duration, Seconds(cue.Groups[2].Value));
            int start = cue.Index + cue.Length;
            int end = i + 1 < cues.Count ? cues[i + 1].Index : text.Length;
            var body = text[start..end];
            if (framePerCue && ((i == 0 && time != 0) ||
                !int.TryParse(FrameNumber.Match(body).Groups[1].Value, out int number) || number != i + 1))
                framePerCue = false;
            if (TryCoordinate(Latitude, body, 90, out double lat) &&
                TryCoordinate(Longitude, body, 180, out double lon) &&
                (lat != 0 || lon != 0))
                points[time] = new(time, lon, lat, TryCoordinate(RelativeAltitude, body, 100000, out double altitude) ? altitude : null);
        }

        if (points.Count < 2 || duration <= 0)
            throw new InvalidDataException("SRT 中至少需要两条带 latitude / longitude 的有效 DJI 字幕。");
        double? rate = framePerCue ? EstimateRate(cues.Count / duration) : null;
        return new(points.Values.ToArray(), duration, rate, rate.HasValue ? cues.Count : null);
    }

    private static double? EstimateRate(double observed)
    {
        double[] rates = [24000d / 1001, 24, 25, 30000d / 1001, 30, 48, 50, 60000d / 1001, 60, 100, 120000d / 1001, 120];
        double nearest = rates.MinBy(rate => Math.Abs(rate - observed));
        return Math.Abs(nearest - observed) / nearest <= .0004 ? nearest : null;
    }

    private static bool TryCoordinate(Regex pattern, string body, int limit, out double value) =>
        double.TryParse(pattern.Match(body).Groups[1].Value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= limit;

    // Keep the original SRT time base so preview, export and delay use the same clock.
    public Flight Slice(double start, double end)
    {
        int first = FirstAfter(start);
        int last = FirstAfter(end);
        var clipped = new List<Sample>(last - first + 2) { At(start, first) };
        for (int i = first; i < last && Samples[i].Time < end; i++)
            clipped.Add(Samples[i]);
        clipped.Add(At(end, last));
        return this with { Samples = clipped.ToArray() };
    }

    private int FirstAfter(double time)
    {
        int lo = 0, hi = Samples.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (Samples[mid].Time <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private Sample At(double time, int next)
    {
        if (next == 0) return Samples[0] with { Time = time };
        if (next == Samples.Length) return Samples[^1] with { Time = time };
        var a = Samples[next - 1];
        var b = Samples[next];
        double fraction = (time - a.Time) / (b.Time - a.Time);
        double delta = b.Lon - a.Lon;
        delta -= 360 * Math.Round(delta / 360);
        double longitude = a.Lon + fraction * delta;
        if (longitude > 180) longitude -= 360;
        if (longitude < -180) longitude += 360;
        double? altitude = a.RelativeAltitude is double first && b.RelativeAltitude is double last
            ? first + fraction * (last - first) : null;
        return new(time, longitude, a.Lat + fraction * (b.Lat - a.Lat), altitude);
    }

    public static Flight Demo()
    {
        const double duration = 18;
        var points = Enumerable.Range(0, 181).Select(i =>
        {
            double t = i / 10d;
            return new Sample(t, 116.391 + .003 * Math.Sin(t / 5),
                39.911 + .002 * Math.Sin(t / 3) + t * .00008);
        }).ToArray();
        return new(points, duration);
    }
}

internal enum CoordinateSystem { Wgs84, Gcj02 }

internal static class Geo
{
    private const double Pi = Math.PI;

    public static (double X, double Y) Project(double lon, double lat)
    {
        double angle = Math.Clamp(lat, -85.05112878, 85.05112878) * Pi / 180;
        return ((lon + 180) / 360, (1 - Math.Asinh(Math.Tan(angle)) / Pi) / 2);
    }

    public static (double Lon, double Lat) Unproject(double x, double y) =>
        (x * 360 - 180, Math.Atan(Math.Sinh(Pi * (1 - 2 * y))) * 180 / Pi);

    public static (double Lon, double Lat) Convert(double lon, double lat, CoordinateSystem input, CoordinateSystem output)
    {
        if (input == output) return (lon, lat);
        if (output == CoordinateSystem.Gcj02) return ToGcj02(lon, lat);
        double estimateLon = lon, estimateLat = lat;
        for (int i = 0; i < 6; i++)
        {
            var (convertedLon, convertedLat) = ToGcj02(estimateLon, estimateLat);
            double errorLon = convertedLon - lon, errorLat = convertedLat - lat;
            estimateLon -= errorLon;
            estimateLat -= errorLat;
            if (Math.Abs(errorLon) + Math.Abs(errorLat) < 1e-9) break;
        }
        return (estimateLon, estimateLat);
    }

    public static (double Lon, double Lat) ToGcj02(double lon, double lat)
    {
        if (lon < 72.004 || lon > 137.8347 || lat < .8293 || lat > 55.8271)
            return (lon, lat);
        double x = lon - 105, y = lat - 35;
        double common = (20 * Math.Sin(6 * x * Pi) + 20 * Math.Sin(2 * x * Pi)) * 2 / 3;
        double dl = 300 + x + 2 * y + .1 * x * x + .1 * x * y + .1 * Math.Sqrt(Math.Abs(x))
            + common + (20 * Math.Sin(x * Pi) + 40 * Math.Sin(x * Pi / 3)) * 2 / 3
            + (150 * Math.Sin(x * Pi / 12) + 300 * Math.Sin(x * Pi / 30)) * 2 / 3;
        double da = -100 + 2 * x + 3 * y + .2 * y * y + .1 * x * y + .2 * Math.Sqrt(Math.Abs(x))
            + common + (20 * Math.Sin(y * Pi) + 40 * Math.Sin(y * Pi / 3)) * 2 / 3
            + (160 * Math.Sin(y * Pi / 12) + 320 * Math.Sin(y * Pi / 30)) * 2 / 3;
        double rad = lat * Pi / 180;
        const double a = 6378245, e = .006693421622965943;
        double magic = 1 - e * Math.Pow(Math.Sin(rad), 2);
        return (lon + dl * 180 / (a / Math.Sqrt(magic) * Math.Cos(rad) * Pi),
            lat + da * 180 / (a * (1 - e) / Math.Pow(magic, 1.5) * Pi));
    }
}
