using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text;

namespace DjiMinimap;

internal static class AlphaVideo
{
    public static string Executable => Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");

    public static void Encode(string destination, Rectangle crop, double fps, Action<Action<Bitmap>> frames,
        CancellationToken ct)
    {
        var start = new ProcessStartInfo(Executable)
        {
            RedirectStandardInput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (string argument in VideoFrame.Arguments(crop.Size, fps, destination))
            start.ArgumentList.Add(argument);

        ct.ThrowIfCancellationRequested();
        using var process = Start(start);
        using var cancellation = ct.Register(() => Terminate(process));
        var output = process.StandardError.ReadToEndAsync();
        var data = new byte[checked(crop.Width * crop.Height * 4)];
        try
        {
            frames(bitmap =>
            {
                ct.ThrowIfCancellationRequested();
                var pixels = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    VideoFrame.CopyBgra(pixels.Scan0, pixels.Stride, crop, data);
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
