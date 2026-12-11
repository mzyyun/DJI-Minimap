using System.Text.Json;

namespace DjiMinimap;

internal sealed class AmapException(string message, string? code = null) : Exception(message)
{
    public bool IsQpsLimit => code is "10019" or "10020" or "10021";

    public static AmapException? FromResponse(ReadOnlyMemory<byte> response)
    {
        var bytes = response.Span;
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) response = response[3..];
        bytes = response.Span;
        int start = 0;
        while (start < bytes.Length && bytes[start] is 9 or 10 or 13 or 32) start++;
        if (start == bytes.Length || bytes[start] != '{') return null;

        try
        {
            using var json = JsonDocument.Parse(response[start..]);
            if (!json.RootElement.TryGetProperty("infocode", out var value))
                return new("高德返回了错误信息");
            string code = value.ToString();
            if (code.Length != 5 || !code.All(char.IsAsciiDigit))
                return new("高德返回了错误信息");
            string reason = code switch
            {
                "10001" => "Key 无效或过期",
                "10002" or "10012" => "静态地图服务未授权",
                "10003" => "日访问量超限",
                "10004" => "分钟访问频率超限",
                "10010" => "IP 访问量超限",
                "10019" => "服务总 QPS 超限",
                "10020" => "Key 的接口 QPS 超限",
                "10021" => "账号的接口 QPS 超限",
                "10005" => "出口 IP 未获授权",
                "10007" => "数字签名校验失败",
                "10009" => "Key 需选择 Web 服务平台",
                "10013" => "Key 已删除",
                _ => "服务请求失败"
            };
            return new($"高德 {code} · {reason}", code);
        }
        catch (JsonException) { return new("高德返回格式异常"); }
    }
}
