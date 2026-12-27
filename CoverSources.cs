using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Checkpoint;

// "Kapak seç" penceresi için görsel kaynakları: Steam, SteamGridDB ve GOG.
public static class CoverSources
{
    // Width/Height bilinmiyorsa 0 kalır; bilinmeyen görseller dikey ve yatay listede de görünür.
    public sealed record Art(string Thumb, string Url, int Width = 0, int Height = 0);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly SemaphoreSlim Gate = new(8);

    private static string ThumbDir => Path.Combine(Settings.Dir, "cache", "thumbs");

    // Görseli indirir; hata sayfası ya da bozuk veri kabul edilmez.
    public static async Task<byte[]?> BytesAsync(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            return IconCache.IsImage(bytes) ? bytes : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    private static string Extension(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && Path.GetExtension(uri.AbsolutePath) is { Length: > 1 and < 6 } ext
            ? ext.ToLowerInvariant() : ".jpg";

    // Küçük önizlemeyi önbelleğe indirir; listede yalnızca yerel dosya gösterilir.
    private static async Task<string?> ThumbAsync(string url)
    {
        await Gate.WaitAsync();
        try
        {
            var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant();
            var path = Path.Combine(ThumbDir, name + Extension(url));
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            var bytes = await BytesAsync(url);
            if (bytes == null) return null;
            Directory.CreateDirectory(ThumbDir);
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException) { return null; }
        finally { Gate.Release(); }
    }

    // Adayları indirir; inmeyen görseller listede görünmez.
    private static async Task<List<Art>> ThumbsAsync(IEnumerable<(string Thumb, string Full, int Width, int Height)> pairs)
    {
        var unique = pairs.Where(p => p.Full.Length > 0)
            .GroupBy(p => p.Full, StringComparer.OrdinalIgnoreCase)
            .Select(g => (p: g.First(), g.Key)).ToList();
        var found = await Task.WhenAll(unique.Select(async x => (x.p, path: await ThumbAsync(x.p.Thumb))));
        return found.Where(x => x.path != null).Select(x => new Art(x.path!, x.p.Full, x.p.Width, x.p.Height)).ToList();
    }

    private static string ArtId(Game g) => uint.TryParse(g.ArtId, out _) ? g.ArtId : uint.TryParse(g.AppId, out _) ? g.AppId : "";

    public static async Task<List<Art>> SteamAsync(Game g)
    {
        var id = ArtId(g);
        if (id.Length == 0) id = await Scanner.StoreAppIdAsync(g.Name);
        if (id.Length == 0) return new();
        var root = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/";
        var pairs = new List<(string, string, int, int)>
        {
            (root + "library_600x900.jpg", root + "library_600x900.jpg", 600, 900),
            (root + "library_600x900_2x.jpg", root + "library_600x900_2x.jpg", 1200, 1800),
        };
        var meta = await Scanner.MetaAsync(id, Settings.Current.AchLang);
        if (meta != null)
        {
            if (meta.Header.Length > 0) pairs.Add((meta.Header, meta.Header, 460, 215));
            if (meta.Capsule.Length > 0) pairs.Add((meta.Capsule, meta.Capsule, 616, 353));
            if (meta.Hero.Length > 0) pairs.Add((meta.Hero, meta.Hero, 1920, 620));
            foreach (var shot in meta.Screenshots.Take(12))
                pairs.Add((shot, shot.Replace("600x338", "1920x1080"), 1920, 1080));
        }
        else
        {
            pairs.Add((root + "header.jpg", root + "header.jpg", 460, 215));
            pairs.Add((root + "library_hero.jpg", root + "library_hero.jpg", 1920, 620));
        }
        return await ThumbsAsync(pairs);
    }

    private static async Task<string> SgdbGet(string url, string key)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var res = await Http.SendAsync(req);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync() : "";
    }

    private static string? SgdbGameId(string json)
    {
        if (json.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
            if (!doc.RootElement.TryGetProperty("data", out var data)) return null;
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var id)) return id.GetInt32().ToString();
            if (data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0 && data[0].TryGetProperty("id", out var first)) return first.GetInt32().ToString();
        }
        catch (JsonException) { }
        return null;
    }

    public static async Task<List<Art>> SteamGridDbAsync(Game g)
    {
        var key = Settings.Current.EffectiveSgdbKey;
        if (key.Length == 0) return new();
        try
        {
            var id = ArtId(g);
            string? gameId = null;
            if (id.Length > 0) gameId = SgdbGameId(await SgdbGet($"https://steamgriddb.com/api/v2/games/steam/{id}", key));
            if (gameId == null && g.Name.Length > 0) gameId = SgdbGameId(await SgdbGet($"https://steamgriddb.com/api/v2/search/autocomplete/{Uri.EscapeDataString(g.Name)}", key));
            if (gameId == null) return new();
            var pairs = new List<(string, string, int, int)>();
            foreach (var (path, count) in new[] { ($"grids/game/{gameId}?limit=30", 30), ($"heroes/game/{gameId}?limit=12", 12) })
            {
                using var doc = JsonDocument.Parse(await SgdbGet($"https://steamgriddb.com/api/v2/{path}", key));
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) continue;
                foreach (var it in data.EnumerateArray().Take(count))
                {
                    var full = it.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
                    var thumb = it.TryGetProperty("thumb", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : full;
                    var w = it.TryGetProperty("width", out var pw) && pw.TryGetInt32(out var wi) ? wi : 0;
                    var h = it.TryGetProperty("height", out var ph) && ph.TryGetInt32(out var hi) ? hi : 0;
                    if (full.Length > 0) pairs.Add((thumb.Length > 0 ? thumb : full, full, w, h));
                }
            }
            return await ThumbsAsync(pairs);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Log.Error($"SteamGridDB görselleri: {g.Name}", e);
            return new();
        }
    }

    public static async Task<List<Art>> GogAsync(Game g)
    {
        var pairs = new List<(string, string, int, int)>();
        var id = ArtId(g);
        if (id.Length > 0)
        {
            var (cover, banner, hero) = await Scanner.GogGamesDbAsync("steam", id);
            if (cover.Length > 0) pairs.Add((cover, cover, 600, 900));
            if (banner.Length > 0) pairs.Add((banner, banner, 1280, 720));
            if (hero.Length > 0 && hero != banner) pairs.Add((hero, hero, 1920, 620));
        }
        var store = await Scanner.GogImageAsync(g.Name);
        if (store.Length > 0) pairs.Add((store, store, 300, 400));
        return await ThumbsAsync(pairs);
    }
}
