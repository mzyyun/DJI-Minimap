using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace DjiMinimap;

internal static class AlphaVideo
{
    public static string Executable => Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");

    public static string[] Arguments(int size, double fps, string destination)
    {
        string frameRate = new[] { 24000, 30000, 60000, 120000 }
            .Where(numerator => Math.Abs(fps - numerator / 1001d) < 1e-7)
            .Select(numerator => FormattableString.Invariant($"{numerator}/1001"))
            .FirstOrDefault() ?? fps.ToString("0.#########", CultureInfo.InvariantCulture);
        return
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "rawvideo", "-pixel_format", "bgra",
            "-video_size", FormattableString.Invariant($"{size}x{size}"), "-framerate", frameRate,
            "-i", "pipe:0", "-an", "-c:v", "prores_ks", "-profile:v", "4",
            "-pix_fmt", "yuva444p10le", "-alpha_bits", "16", "-threads", "2",
            "-movflags", "+faststart", "-f", "mov", destination
        ];
    }

    public static void Encode(string destination, int size, double fps, Action<Action<Bitmap>> frames,
        CancellationToken ct)
    {
        var start = new ProcessStartInfo(Executable)
        {
            RedirectStandardInput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (string argument in Arguments(size, fps, destination))
            start.ArgumentList.Add(argument);

        ct.ThrowIfCancellationRequested();
        using var process = Start(start);
        using var cancellation = ct.Register(() => Terminate(process));
        var output = process.StandardError.ReadToEndAsync();
        var data = new byte[checked(size * size * 4)];
        try
        {
            frames(bitmap =>
            {
                ct.ThrowIfCancellationRequested();
                var pixels = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = size * 4;
                    if (pixels.Stride == rowBytes) Marshal.Copy(pixels.Scan0, data, 0, data.Length);
                    else for (int row = 0; row < size; row++)
                        Marshal.Copy(IntPtr.Add(pixels.Scan0, row * pixels.Stride), data, row * rowBytes, rowBytes);
                }
                finally { bitmap.UnlockBits(pixels); }
                process.StandardInput.BaseStream.Write(data);
            });
            process.StandardInput.Close();
            process.WaitForExit();
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw EncodingError(output.GetAwaiter().GetResult());
        }
        catch (IOException) when (ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw;
        }
        catch (IOException ex)
        {
            if (process.HasExited && process.ExitCode != 0)
                throw EncodingError(output.GetAwaiter().GetResult(), ex);
            throw;
        }
        finally
        {
            Terminate(process);
            process.WaitForExit();
        }
    }

    private static Process Start(ProcessStartInfo info)
    {
        try { return Process.Start(info) ?? throw new IOException("无法启动 MOV 编码器。"); }
        catch (Win32Exception ex) { throw new IOException("无法启动 MOV 编码器。请完整解压便携包后重试。", ex); }
    }

    private static IOException EncodingError(string output, Exception? inner = null)
    {
        string details = output.Trim();
        if (details.Length > 320) details = details[..320];
        return new(details.Length == 0 ? "MOV 编码器异常退出。" : $"MOV 编码失败 · {details}", inner);
    }

    private static void Terminate(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }
}
