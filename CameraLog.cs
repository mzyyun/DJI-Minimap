using System.Diagnostics;
using System.Text.Json;

namespace DjiMinimap;

internal readonly record struct CameraFrame(double Time, double? Yaw, double? Pitch, double Roll,
    double? AircraftYaw, double? Height, double? Lon, double? Lat, bool? Recording = null);

internal sealed class CameraLog(CameraFrame[] frames)
{
    public int Count => frames.Length;
    public static string Decoder => Path.Combine(AppContext.BaseDirectory, "dji-log", "dji-log.exe");

    public static async Task<CameraLog> Load(string path, string key, CancellationToken token)
    {
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            return await Read(path, token);
        if (!File.Exists(Decoder))
            throw new IOException("缺少 dji-log 解码器。请解压更新包中的 dji-log 文件夹，或导入已解析的 JSON。");

        string output = Path.Combine(Path.GetTempPath(), $"dji-minimap-{Guid.NewGuid():N}.json");
        try
        {
            var info = new ProcessStartInfo(Decoder)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            info.ArgumentList.Add("--output");
            info.ArgumentList.Add(output);
            info.ArgumentList.Add(Path.GetFullPath(path));
            if (key.Length > 0) info.Environment["DJI_API_KEY"] = key;
            using var process = Process.Start(info) ?? throw new IOException("无法启动 dji-log。");
            using var stop = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            });
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string detail = (await stderr).Trim();
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                if (key.Length > 0) detail = detail.Replace(key, "••••");
                throw new InvalidDataException(detail.Length > 260 ? detail[..260] : detail);
            }
            return await Read(output, token);
        }
        finally
        {
            try { File.Delete(output); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<CameraLog> Read(string path, CancellationToken token)
    {
        var rows = new SortedDictionary<double, CameraFrame>();
        await using var input = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(input, cancellationToken: token);
        var frames = document.RootElement;
        if (frames.ValueKind == JsonValueKind.Object && frames.TryGetProperty("frames", out var wrapped))
            frames = wrapped;
        if (frames.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("请选择遥控器导出的原始 TXT，或 dji-log 默认导出的 JSON（含 frames）。密钥 JSON、原始记录 JSON 和 GeoJSON 不能用作云台数据。");

        foreach (var row in frames.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (!Object(row, "custom", out var time) ||
                Number(time, "time") is not double timestamp || timestamp < 0)
                continue;

            bool hasGimbal = Object(row, "gimbal", out var gimbal) &&
                (!gimbal.TryGetProperty("mode", out var mode) || mode.ValueKind != JsonValueKind.Null);
            Object(row, "osd", out var osd);
            double? yaw = hasGimbal ? Number(gimbal, "yaw") : null;
            double? pitch = hasGimbal ? Number(gimbal, "pitch") : null;
            double? aircraftYaw = Number(osd, "yaw");
            if (yaw is null && aircraftYaw is null) continue;
            bool? recording = Object(row, "camera", out var camera) && camera.TryGetProperty("isVideo", out var video)
                && video.ValueKind is JsonValueKind.True or JsonValueKind.False ? video.GetBoolean() : null;
            rows[timestamp] = new(timestamp, yaw, pitch, Number(gimbal, "roll") ?? 0,
                aircraftYaw, Number(osd, "height"), Number(osd, "longitude"), Number(osd, "latitude"), recording);
        }
        if (rows.Count < 2) throw new InvalidDataException("日志需要至少两帧带时间和机身或云台偏航的数据。请使用 dji-log 的标准 JSON 输出。");
        return new(rows.Values.ToArray());
    }

    private static bool Object(JsonElement row, string name, out JsonElement value)
    {
        value = default;
        return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out value) &&
            value.ValueKind == JsonValueKind.Object;
    }

    private static double? Number(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number)
            ? number : null;

    private int LowerBound(double time)
    {
        int lo = 0, hi = frames.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (frames[mid].Time < time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    public CameraFrame? At(double time)
    {
        int i = LowerBound(time);
        if (i == frames.Length) return null;
        var b = frames[i];
        if (b.Time == time) return b;
        if (i == 0) return null;
        var a = frames[i - 1];
        if (b.Time - a.Time > 2) return null;
        double t = (time - a.Time) / (b.Time - a.Time);
        double Mix(double x, double y) => x + (y - x) * t;
        double Angle(double x, double y) => x + Math.IEEERemainder(y - x, 360) * t;
        return new(time, a.Yaw is double ga && b.Yaw is double gb ? Angle(ga, gb) : null,
            a.Pitch is double pa0 && b.Pitch is double pb0 ? Mix(pa0, pb0) : null, Angle(a.Roll, b.Roll),
            a.AircraftYaw is double ya && b.AircraftYaw is double yb ? Angle(ya, yb) : null,
            a.Height is double ha && b.Height is double hb ? Mix(ha, hb) : null,
            a.Lon is double la && b.Lon is double lb ? Angle(la, lb) : null,
            a.Lat is double pa && b.Lat is double pb ? Mix(pa, pb) : null);
    }

    public (double Offset, bool UsedRecording)? Match(Flight flight, CoordinateSystem input)
    {
        var samples = flight.Samples;
        int count = Math.Min(samples.Length, 96);
        var targets = Enumerable.Range(0, count).Select(i =>
        {
            var s = samples[(int)((long)i * (samples.Length - 1) / (count - 1))];
            var (lon, lat) = Geo.Convert(s.Lon, s.Lat, input, CoordinateSystem.Wgs84);
            return (s.Time, Lon: lon, Lat: lat, LongitudeScale: Math.Cos(lat * Math.PI / 180));
        }).ToArray();

        var first = targets[0];
        double Distance(double x, double y, (double Time, double Lon, double Lat, double LongitudeScale) target)
        {
            double dx = Math.IEEERemainder(x - target.Lon, 360) * target.LongitudeScale;
            return 111320 * Math.Sqrt(dx * dx + Math.Pow(y - target.Lat, 2));
        }

        double Score(double offset)
        {
            double total = 0;
            int matched = 0;
            foreach (var target in targets)
            {
                var point = At(target.Time + offset);
                if (point?.Lon is not double lon || point?.Lat is not double lat || (lon == 0 && lat == 0))
                {
                    total += 25;
                    continue;
                }
                // A few GPS jumps or dropped frames should not outweigh the whole route.
                total += Math.Min(50, Distance(lon, lat, target));
                matched++;
            }
            return matched >= count * .85 ? total / count : double.PositiveInfinity;
        }

        (double Offset, double Error) Refine(double offset, double radius)
        {
            var best = (Offset: offset, Error: Score(offset));
            double coarse = Math.Min(.1, radius / 4);
            for (double candidate = offset - radius; candidate <= offset + radius + 1e-9; candidate += coarse)
            {
                double error = Score(candidate);
                if (error < best.Error) best = (candidate, error);
            }
            double center = best.Offset;
            for (int tick = -20; tick <= 20; tick++)
            {
                double candidate = center + tick * .005;
                if (Math.Abs(candidate - offset) > radius) continue;
                double error = Score(candidate);
                if (error < best.Error) best = (candidate, error);
            }
            return best;
        }

        bool moving = targets.Max(p => Distance(p.Lon, p.Lat, first)) >= 25;
        var recordings = RecordingSegments().Where(s => Math.Abs((s.End - s.Start) - flight.Duration) <=
            Math.Clamp(flight.Duration * .025, 3, 10)).ToArray();
        var eventScores = recordings.Select(s =>
        {
            var origin = s.Start;
            return moving ? Refine(origin, 3) : (Offset: origin, Error: Score(origin));
        }).Where(s => s.Error <= 18).OrderBy(s => s.Error).ToArray();
        if (eventScores.Length > 0 && !eventScores.Skip(1).Any(s =>
            Math.Abs(s.Offset - eventScores[0].Offset) > 1 && s.Error < eventScores[0].Error + 4))
            return (eventScores[0].Offset, true);

        if (!moving) return null;
        var scores = new List<(double Offset, double Error)>();
        foreach (var candidate in frames)
        {
            if (candidate.Lon is not double lon || candidate.Lat is not double lat ||
                Distance(lon, lat, first) > 40) continue;
            double offset = candidate.Time - first.Time;
            double score = Score(offset);
            if (score <= 25) scores.Add((offset, score));
        }
        if (scores.Count == 0) return null;
        var best = scores.MinBy(s => s.Error);
        if (scores.Any(s => Math.Abs(s.Offset - best.Offset) > 3 && s.Error < best.Error + 4))
            return null;
        return (Refine(best.Offset, .3).Offset, false);
    }

    private IEnumerable<(double Start, double End)> RecordingSegments()
    {
        double? start = null;
        bool? previous = null;
        foreach (var frame in frames)
        {
            if (frame.Recording is not bool recording) continue;
            if (previous == false && recording) start = frame.Time;
            if (previous == true && !recording && start is double begin)
            {
                yield return (begin, frame.Time);
                start = null;
            }
            previous = recording;
        }
    }
}
