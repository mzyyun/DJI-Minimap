using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace DjiMinimap;

internal static class MapDiskCache
{
    internal static string PathFor(string provider, string url)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DJI-Minimap", provider);
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        return Path.Combine(folder, digest + ".png");
    }

    // Keep the existing OSM on-disk format. The file's write timestamp stores its HTTP expiry.
    internal static bool IsFresh(string path)
    {
        try { return File.GetLastWriteTimeUtc(path) > DateTime.UtcNow; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static DateTime? Expiry(HttpResponseMessage response, DateTime now, int defaultDays)
    {
        var cache = response.Headers.CacheControl;
        if (cache?.NoStore == true || cache?.NoCache == true || response.Headers.Vary.Contains("*")) return null;
        var age = response.Headers.Age ?? TimeSpan.Zero;
        if (response.Headers.Date is { } date && now - date.UtcDateTime > age)
            age = now - date.UtcDateTime;
        if (cache?.MaxAge is { } lifetime)
            return lifetime > age ? now + TimeSpan.FromDays(Math.Min(36500, (lifetime - age).TotalDays)) : null;
        if (response.Headers.Pragma.Any(value => value.Name.Equals("no-cache", StringComparison.OrdinalIgnoreCase))) return null;
        if (response.Content.Headers.Expires is { } expires)
            return expires.UtcDateTime > now ? expires.UtcDateTime : null;
        return now.AddDays(defaultDays);
    }

    internal static async Task<byte[]?> Read(string path, CancellationToken ct)
    {
        try
        {
            if (IsFresh(path))
                return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    internal static async Task Write(string path, byte[] bytes, DateTime? expiry, CancellationToken ct)
    {
        if (expiry is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
                File.SetLastWriteTimeUtc(temp, expiry.Value);
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
