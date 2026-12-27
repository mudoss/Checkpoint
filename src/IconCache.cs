using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Checkpoint;

// Başarım ikonlarını diske indirir; çevrimdışıyken de ikonlar görünür.
public static class IconCache
{
    private static readonly SemaphoreSlim Gate = new(6);

    public static string Dir => Path.Combine(Settings.Dir, "cache", "icons");

    private static string PathFor(string url)
    {
        var ext = ".img";
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && Path.GetExtension(uri.AbsolutePath) is { Length: > 1 and < 6 } e)
            ext = e.ToLowerInvariant();
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant();
        return Path.Combine(Dir, name + ext);
    }

    // Tek bir görsel adresini diske indirir; başarısız olursa adresi olduğu gibi döndürür.
    public static async Task<string> LocalAsync(string url, bool urgent = false)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return url;
        return await FetchAsync(url, urgent) ?? url;
    }

    // Diskte hazır olan simgeleri ağ kullanmadan yerel yola çevirir; disk okuma arka planda yapılır.
    public static async Task UseCachedAsync(List<Achievement> list)
    {
        var pending = list.Where(a => a.Icon != null && a.Icon.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pending.Count == 0) return;
        var found = await Task.Run(() =>
        {
            var hits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in pending)
                if (IsImage(PathFor(a.Icon!))) hits.Add(a.Icon!);
            return hits;
        });
        foreach (var a in pending)
            if (found.Contains(a.Icon!)) a.Icon = PathFor(a.Icon!);
    }

    // Eksik simgeleri indirir. urgent: ekrandaki liste, arka plan sırasını beklemez.
    public static async Task<bool> LocalizeAsync(List<Achievement> list, bool urgent = false)
    {
        var urls = list.Select(a => a.Icon).OfType<string>()
            .Where(i => i.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        if (urls.Count == 0) return false;
        var found = await Task.Run(() => Task.WhenAll(urls.Select(async url => (url, path: await FetchAsync(url, urgent)))));
        var map = found.Where(p => p.path != null).ToDictionary(p => p.url, p => p.path!);
        // Yeni indirilen ikonları UI'ya yerel yol olarak vermeden önce arka planda çöz.
        // Böylece sanallaştırma yeni satırları üretirken senkron disk/decode işi yapmaz.
        if (map.Count > 0)
            await CardImageConverter.PreloadLocalAsync(map.Values, 48, 48);
        foreach (var a in list)
            if (a.Icon != null && map.TryGetValue(a.Icon, out var path)) a.Icon = path;
        return map.Count > 0;
    }

    private static readonly SemaphoreSlim Front = new(8);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> Failed = new();

    public static void RetryFailed() => Failed.Clear();

    // Bozuk ya da hata sayfası olan önbellek dosyaları geçerli sayılmaz, yeniden indirilir.
    internal static bool IsImage(byte[] b) => b.Length > 4
        && ((b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 0x89 && b[1] == 0x50) || (b[0] == 0x47 && b[1] == 0x49)
            || (b[0] == 0x42 && b[1] == 0x4D) || (b[0] == 0 && b[1] == 0 && b[2] == 1));

    private static bool IsImage(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[8];
            return IsImage(head[..stream.Read(head, 0, head.Length)]);
        }
        // Okunamayan (kilitli, izinsiz) dosya geçerli sayılmaz.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // Steam simgeleri birkaç sunucuda durur: biri yanıt vermezse sıradaki denenir.
    private static async Task<byte[]?> DownloadAsync(string url)
    {
        const string main = "cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/";
        var urls = url.Contains(main)
            ? new[] { url, url.Replace(main, "cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/"),
                url.Replace(main, "shared.akamai.steamstatic.com/community_assets/images/apps/") }
            : new[] { url };
        foreach (var candidate in urls)
        {
            try
            {
                var bytes = await AchievementService.Http.GetByteArrayAsync(candidate);
                if (IsImage(bytes)) return bytes;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Log.Error($"Simge indirilemedi: {candidate}", e); }
        }
        return null;
    }

    private static async Task<string?> FetchAsync(string url, bool urgent = false)
    {
        try
        {
            var path = PathFor(url);
            if (IsImage(path)) return path;
            // İnmeyen simge 10 dakika boyunca yeniden denenmez, liste bekletilmez.
            if (Failed.TryGetValue(url, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10)) return null;
            var gate = urgent ? Front : Gate;
            await gate.WaitAsync();
            try
            {
                if (IsImage(path)) return path;
                var bytes = await DownloadAsync(url);
                if (bytes == null) { Failed[url] = DateTime.UtcNow; return null; }
                Directory.CreateDirectory(Dir);
                var temp = $"{path}.{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes);
                    File.Move(temp, path, true);
                }
                // Yarım kalan geçici dosya önbellekte birikmez.
                finally
                {
                    if (File.Exists(temp))
                        try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                return path;
            }
            finally { gate.Release(); }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
