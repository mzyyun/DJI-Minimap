namespace DjiMinimap;

internal enum ExportKind { Image, Sequence, Video }

internal readonly record struct ExportProgress(int Completed, int Total, TimeSpan Elapsed)
{
    public int Percent => 100 * Completed / Total;

    public static string Unit(ExportKind kind) => kind == ExportKind.Video ? "帧" : "张";

    public string Describe(ExportKind kind)
    {
        string count = $"{Completed:N0}/{Total:N0} {Unit(kind)}";
        if (Completed == Total)
        {
            string lastStep = kind == ExportKind.Video ? "正在完成 MOV 编码和封装…" : "正在完成文件保存…";
            return $"{count}\n{lastStep}";
        }

        if (Completed == 0) return $"{count}\n正在准备导出…";
        string action = kind == ExportKind.Video ? "已送入编码器" : "已写入";
        string elapsed = FormatSeconds(Elapsed.TotalSeconds);
        string estimate = Completed >= 3 && Elapsed.TotalSeconds >= 1
            ? $"预计还需要 {FormatSeconds(Elapsed.TotalSeconds * (Total - Completed) / Completed)}"
            : "正在估算剩余时间…";
        return $"{action} {count} · {Percent}%\n已用 {elapsed} · {estimate}";
    }

    private static string FormatSeconds(double value)
    {
        long seconds = (long)Math.Ceiling(value);
        if (seconds >= 3600) return $"{seconds / 3600:N0} 小时 {seconds % 3600 / 60:00} 分钟";
        if (seconds >= 60) return $"{seconds / 60} 分 {seconds % 60:00} 秒";
        return $"{seconds} 秒";
    }
}
