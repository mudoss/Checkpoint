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
    private const string SteamGridDbApi = "https://www.steamgriddb.com/api/v2";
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
        var language = Settings.Current.AchLang;
        var assets = await SteamArtwork.AssetsAsync(id);

        // Kimlik yoksa, mağazada bulunamıyorsa ya da adı uyuşmuyorsa oyun adından ara.
        // Arama sonuç vermezse kayıttaki kimlik kullanılır; görseli kullanıcı kendisi seçer.
        if (assets == null || Scanner.StoreNameScore(g.Name, assets.Name) < 0.62)
        {
            var searchedId = await Scanner.StoreAppIdAsync(g.Name, loose: true);
            if (searchedId.Length > 0 && searchedId != id)
            {
                var searched = await SteamArtwork.AssetsAsync(searchedId);
                // Kayıtlı kimlik geçerliyse yalnızca adı gerçekten uyan sonuç onun yerine geçer.
                if (searched != null && (assets == null || Scanner.StoreNameScore(g.Name, searched.Name) >= 0.62))
                {
                    id = searchedId;
                    assets = searched;
                }
                else if (assets == null) id = searchedId;
            }
        }
        if (id.Length == 0) return new();
        var meta = await Scanner.MetaAsync(id, language);

        var pairs = new List<(string Thumb, string Full, int Width, int Height)>();
        static void Add(List<(string Thumb, string Full, int Width, int Height)> list, string url, int width, int height, string thumb = "")
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                list.Add((thumb.Length > 0 ? thumb : url, url, width, height));
        }

        if (assets != null)
        {
            Add(pairs, assets.Cover2x.Length > 0 ? assets.Cover2x : assets.Cover, 600, 900, assets.Cover);
            Add(pairs, assets.Header, 460, 215);
            Add(pairs, assets.Capsule, 616, 353);
            Add(pairs, assets.Hero2x.Length > 0 ? assets.Hero2x : assets.Hero, 1920, 620, assets.Hero);
        }
        else
        {
            // GetItems yanıt vermezse eski CDN yolu; olmayan dosya listede görünmez.
            Add(pairs, SteamArtwork.Candidates(id, "library_600x900.jpg")[0], 600, 900);
            Add(pairs, SteamArtwork.Candidates(id, "header.jpg")[0], 460, 215);
            Add(pairs, SteamArtwork.Candidates(id, "library_hero.jpg")[0], 1920, 620);
        }
        if (meta != null)
        {
            if (assets == null) { Add(pairs, meta.Header, 460, 215); Add(pairs, meta.Capsule, 616, 353); }
            Add(pairs, meta.Hero, 1920, 620);
            foreach (var shot in meta.Screenshots.Take(16)) Add(pairs, shot, 1920, 1080);
        }

        return await ThumbsAsync(pairs);
    }

    private static async Task<string> SgdbGet(string url, string key)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key.Trim());
        req.Headers.Accept.ParseAdd("application/json");
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!res.IsSuccessStatusCode)
        {
            // API anahtarını asla günlüğe yazma; yalnızca HTTP durumu ve uç nokta kaydedilir.
            Log.Info($"SteamGridDB API HTTP {(int)res.StatusCode} ({res.StatusCode}): {req.RequestUri?.AbsolutePath}");
            return "";
        }
        return await res.Content.ReadAsStringAsync();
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

    private static void AddSgdbImages(string json, int limit, List<(string Thumb, string Full, int Width, int Height)> pairs)
    {
        if (json.Length == 0) return;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True
            || !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return;
        foreach (var it in data.EnumerateArray().Take(limit))
        {
            var full = it.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            var thumb = it.TryGetProperty("thumb", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : full;
            var width = it.TryGetProperty("width", out var pw) && pw.TryGetInt32(out var wi) ? wi : 0;
            var height = it.TryGetProperty("height", out var ph) && ph.TryGetInt32(out var hi) ? hi : 0;
            if (full.Length > 0) pairs.Add((thumb.Length > 0 ? thumb : full, full, width, height));
        }
    }

    public static async Task<List<Art>> SteamGridDbAsync(Game g)
    {
        var key = Settings.Current.EffectiveSgdbKey;
        if (key.Length == 0) return new();
        try
        {
            var id = ArtId(g);
            var pairs = new List<(string Thumb, string Full, int Width, int Height)>();
            var hasSteamAppId = uint.TryParse(id, out var steamId) && steamId > 0;
            var directGridCount = 0;
            var directHeroCount = 0;
            if (hasSteamAppId)
            {
                // Steam AppID üzerinden doğrudan arama; gereksiz oyun-ID isteğini atlar.
                var direct = await Task.WhenAll(
                    SgdbGet($"{SteamGridDbApi}/grids/steam/{id}?limit=30", key),
                    SgdbGet($"{SteamGridDbApi}/heroes/steam/{id}?limit=12", key));
                var beforeGrid = pairs.Count;
                AddSgdbImages(direct[0], 30, pairs);
                directGridCount = pairs.Count - beforeGrid;
                var beforeHero = pairs.Count;
                AddSgdbImages(direct[1], 12, pairs);
                directHeroCount = pairs.Count - beforeHero;
            }

            // Direkt platform sonuçlarından biri boşsa yalnızca eksik türü oyun-ID yolundan tamamla.
            if (!hasSteamAppId || directGridCount == 0 || directHeroCount == 0)
            {
                string? gameId = null;
                if (hasSteamAppId)
                    gameId = SgdbGameId(await SgdbGet($"{SteamGridDbApi}/games/steam/{id}", key));
                if (gameId == null && g.Name.Length > 0)
                    gameId = SgdbGameId(await SgdbGet($"{SteamGridDbApi}/search/autocomplete/{Uri.EscapeDataString(g.Name)}", key));
                if (gameId != null)
                {
                    var fallbackTasks = new List<Task<string>>();
                    if (!hasSteamAppId || directGridCount == 0)
                        fallbackTasks.Add(SgdbGet($"{SteamGridDbApi}/grids/game/{gameId}?limit=30", key));
                    if (!hasSteamAppId || directHeroCount == 0)
                        fallbackTasks.Add(SgdbGet($"{SteamGridDbApi}/heroes/game/{gameId}?limit=12", key));
                    var fallback = await Task.WhenAll(fallbackTasks);
                    var index = 0;
                    if (!hasSteamAppId || directGridCount == 0)
                        AddSgdbImages(fallback[index++], 30, pairs);
                    if (!hasSteamAppId || directHeroCount == 0)
                        AddSgdbImages(fallback[index], 12, pairs);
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
