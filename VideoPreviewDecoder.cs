using System.Diagnostics;
using System.Globalization;

namespace DjiMinimap;

// The video preview owns one decoder. Export keeps its own independent encoder.
internal sealed class VideoPreviewDecoder : IDisposable
{
    internal const int Width = 960;
    internal const int Height = 540;
    internal const int Rate = 12;
    private readonly Process process;
    private readonly Stream output;
    private readonly Task<string> errors;
    internal double NextTime { get; private set; }

    public VideoPreviewDecoder(string file, double seconds, bool playback)
    {
        var start = new ProcessStartInfo(AlphaVideo.Executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string argument in new[] { "-nostdin", "-hide_banner", "-loglevel", "error",
            "-ss", seconds.ToString("0.000000", CultureInfo.InvariantCulture), "-i", file,
            "-map", "0:v:0", "-an", "-sn", "-dn", "-threads", "1", "-filter_threads", "1" })
            start.ArgumentList.Add(argument);
        string filter = $"scale={Width}:{Height}:force_original_aspect_ratio=decrease:force_divisible_by=2," +
            $"pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2,setsar=1";
        start.ArgumentList.Add("-vf");
        start.ArgumentList.Add(playback ? $"fps={Rate}:start_time=0:round=up,{filter}" : filter);
        if (!playback)
        {
            start.ArgumentList.Add("-frames:v");
            start.ArgumentList.Add("1");
        }
        foreach (string argument in new[] { "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1" })
            start.ArgumentList.Add(argument);
        process = Process.Start(start) ?? throw new IOException("无法启动 FFmpeg。");
        output = process.StandardOutput.BaseStream;
        errors = process.StandardError.ReadToEndAsync();
        NextTime = seconds;
    }

    internal async Task<double> Read(byte[] buffer, CancellationToken token)
    {
        double time = NextTime;
        try { await output.ReadExactlyAsync(buffer, token); }
        catch (EndOfStreamException)
        {
            await process.WaitForExitAsync(token);
            if ((await errors).Length > 0) throw new IOException("FFmpeg 无法解码该视频帧。");
            throw;
        }
        NextTime += 1d / Rate;
        return time;
    }

    public void Dispose()
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        output.Dispose();
        process.Dispose();
    }
}
