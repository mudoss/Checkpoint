using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Checkpoint;

public sealed record GameMeta(string Description, string Genres, string Developer, string Publisher, string ReleaseDate, string Website, string[] Screenshots, string Header = "", string Capsule = "", string Hero = "", string Name = "");

// Exe aramasında klasör ağacı bir tur boyunca bir kez gezilir; her oyun için yeniden dolaşılmaz.
public sealed class FolderIndex
{
    private readonly Dictionary<string, List<string>> _dirs = new(), _exes = new();
    private readonly Dictionary<string, string?> _largest = new();
    private readonly Dictionary<string, string> _ids = new();

    public List<string> Dirs(string root)
    {
        if (_dirs.TryGetValue(root, out var cached)) return cached;
        var dirs = new List<string> { root };
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        try
        {
            foreach (var d in Directory.EnumerateDirectories(root, "*", options))
            {
                dirs.Add(d);
                try { dirs.AddRange(Directory.EnumerateDirectories(d, "*", options)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { dirs.Clear(); }
        return _dirs[root] = dirs;
    }

    public string? Exe(string dir)
    {
        if (_largest.TryGetValue(dir, out var cached)) return cached;
        string? exe = null;
        try { exe = Scanner.LargestExe(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return _largest[dir] = exe;
    }

    public string AppId(string dir) =>
        _ids.TryGetValue(dir, out var id) ? id : _ids[dir] = Game.FindAppId(Path.Combine(dir, "x.exe"));

    public List<string> Exes(string root)
    {
        if (_exes.TryGetValue(root, out var cached)) return cached;
        var list = new List<string>();
        var deep = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true };
        try { list.AddRange(Directory.EnumerateFiles(root, "*.exe", deep).Where(Scanner.IsGameExe)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return _exes[root] = list;
    }
}

// Emülatör kayıt klasörlerinden ve oyun klasörlerinden oyun bulur.
public static class Scanner
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string SteamGridDbApi = "https://www.steamgriddb.com/api/v2";
    private static readonly string[] NotGames = { "unins", "setup", "crash", "redist", "vcredist", "dxsetup", "easyanticheat", "launcher_helper" };

    public static string? AppIdFromPath(string root, string file)
    {
        var id = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)[0];
        return uint.TryParse(id, out var n) && n > 0 ? id : null;
    }

    public static List<Game> FromSaves()
    {
        var ids = new List<string>();
        foreach (var root in Tracker.Roots.Where(Directory.Exists))
        {
            // Erişilemeyen bir klasör diğer kayıt klasörlerinin taranmasını engellemez.
            try { ids.AddRange(Directory.EnumerateDirectories(root).Select(d => AppIdFromPath(root, d)).OfType<string>()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var games = ids.Distinct().Select(id => new Game { AppId = id, Name = id }).ToList();
        // Uplay kimlikleri Steam AppID değildir: kayıt klasörüyle eklenir.
        foreach (var root in Tracker.UplayRoots.Where(r => !Tracker.IsMuted(r) && Directory.Exists(r)))
        {
            try { games.AddRange(Directory.EnumerateDirectories(root).Select(d => new Game { SavePath = d, Name = "Uplay " + Path.GetFileName(d) })); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // Kullanıcının eklediği klasörün kendisinde kayıt dosyası varsa tek oyun sayılır.
        foreach (var root in Settings.Current.ExtraSaves.Where(Directory.Exists).Where(r => !Tracker.IsMuted(r)))
            if (new[] { "achievements.json", "achievements.ini", "achievements.cfg" }.Any(n => File.Exists(Path.Combine(root, n))))
                games.Add(new Game { SavePath = root, Name = Path.GetFileName(root) });
        games.AddRange(Official.Find());
        games.AddRange(Emulators.Find());
        return games;
    }

    public static string Key(Game g) => g.SaveFile.Length > 0 ? g.SaveFile + g.EaSet : g.AppId.Length > 0 ? g.AppId : g.SavePath;

    // Seçilen klasörün kendisi ve her alt klasörü bir oyun sayılır.
    // knownExes: içinde bunlardan biri bulunan klasör zaten biliniyor, yeniden gezilmez.
    public static List<Game> FromFolder(string folder, IReadOnlyCollection<string>? knownExes = null)
    {
        var found = new List<Game>();
        if (!Directory.Exists(folder)) return found;
        foreach (var dir in Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { IgnoreInaccessible = true }).Prepend(folder))
        {
            try
            {
                var prefix = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (knownExes?.Any(e => e.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) == true) continue;
                // Önce ucuz denetim: oyun kimliği olmayan klasörde en büyük exe aranmaz.
                var id = Game.FindAppId(Path.Combine(dir, "x.exe"));
                var universe = id.Length == 0 && (File.Exists(Path.Combine(dir, "UniverseLAN.ini"))
                    || File.Exists(Path.Combine(dir, "UniverseLANData", "Achievements.ini")));
                if (id.Length == 0 && !universe) continue;
                var exe = LargestExe(dir);
                if (exe == null) continue;
                found.Add(universe ? new Game { SavePath = dir, ExePath = exe, Name = Path.GetFileName(dir) }
                    : new Game { AppId = id, ExePath = exe, Name = Path.GetFileName(dir) });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    // Ayarlarda izlenen klasörlerdeki oyunlar.
    public static List<Game> FromWatched(IReadOnlyCollection<string>? knownExes = null) =>
        Settings.Current.Folders.Where(Directory.Exists).SelectMany(f => FromFolder(f, knownExes)).ToList();

    private static string Norm(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    // Ad benzerliği: birebir aynı ya da biri diğerine sürüm/ek ad eklenmiş hali.
    // "Borderlands 3" ile "Borderlands" karıştırılmaz; ek ad rakamla başlayamaz.
    private static bool NameLike(string folder, string target) =>
        folder.Length > 0 && target.Length > 0 && (folder == target
            || (folder.Length >= 4 && target.StartsWith(folder, StringComparison.Ordinal) && !char.IsDigit(target[folder.Length]))
            || (target.Length >= 4 && folder.StartsWith(target, StringComparison.Ordinal) && !char.IsDigit(folder[target.Length])));

    // İzlenen klasörlerde oyun adına ya da AppID'ye uygun exe arar.
    public static string? FindExeFor(string name, string appId, FolderIndex? index = null)
    {
        index ??= new FolderIndex();
        var target = Norm(name);
        var idKnown = uint.TryParse(appId, out _);
        var roots = Settings.Current.Folders.Where(Directory.Exists).ToList();
        foreach (var root in roots)
        {
            // Aday klasörler: izlenen klasörün kendisi, alt ve torun klasörleri.
            var dirs = index.Dirs(root);
            // 1) Klasör adı oyun adıyla aynı.
            if (target.Length > 0)
                foreach (var dir in dirs)
                    if (NameLike(Norm(Path.GetFileName(dir)), target) && index.Exe(dir) is string exe) return exe;
            // 2) Klasördeki steam_appid.txt oyunun AppID'siyle aynı.
            if (idKnown)
                foreach (var dir in dirs)
                    if (index.AppId(dir) == appId && index.Exe(dir) is string exe) return exe;
        }
        // 3) Son çare: izlenen klasörlerde adı oyun adıyla aynı olan exe (ör. Borderlands3.exe).
        if (target.Length > 0)
            foreach (var root in roots)
                foreach (var file in index.Exes(root))
                    if (NameLike(Norm(Path.GetFileNameWithoutExtension(file)), target)) return file;
        return null;
    }

    public static bool IsGameExe(string file) =>
        !NotGames.Any(n => Path.GetFileName(file).Contains(n, StringComparison.OrdinalIgnoreCase));

    public static string? LargestExe(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        return Directory.EnumerateFiles(dir, "*.exe", options)
            .Where(IsGameExe)
            .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
    }

    public static async Task<string?> SearchAsync(string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://store.steampowered.com/api/storesearch/?cc=us&l=english&term={Uri.EscapeDataString(name)}"));
            var items = doc.RootElement.GetProperty("items");
            // Yanlış eşleşmeyi önlemek için ad birebir aynı olmalı (boşluk ve işaretler yok sayılır).
            static string Norm(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
            foreach (var i in items.EnumerateArray())
                if (i.TryGetProperty("name", out var title) && title.ValueKind == JsonValueKind.String
                    && Norm(title.GetString() ?? "") == Norm(name)
                    && i.TryGetProperty("id", out var app) && app.TryGetInt32(out var n)) return n.ToString();
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    // Steam mağazasından metadata ve mağazanın gerçekten yayımladığı görsel URL'lerini alır.
    public static async Task<GameMeta?> MetaAsync(string appId, string lang)
    {
        try
        {
            // Filters parametresi bazı yeni/özel alanları yanıttan çıkarabiliyor.
            // Tek oyun isteğinde tam veri alıp yalnızca kullandığımız alanları ayrıştırıyoruz.
            var url = $"https://store.steampowered.com/api/appdetails?appids={Uri.EscapeDataString(appId)}&cc=us&l={Uri.EscapeDataString(string.IsNullOrWhiteSpace(lang) ? "english" : lang)}";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty(appId, out var app)
                || !app.TryGetProperty("success", out var success)
                || success.ValueKind != JsonValueKind.True
                || !app.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object) return null;

            static string Text(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static string List(JsonElement e, string name, string key) =>
                e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", arr.EnumerateArray().Select(x => Text(x, key)).Where(s => s.Length > 0)) : "";

            var name = Text(data, "name");
            var description = Text(data, "short_description");
            var genres = List(data, "genres", "description");
            var developers = List(data, "developers", "name");
            var publishers = List(data, "publishers", "name");
            var date = data.TryGetProperty("release_date", out var rd) ? Text(rd, "date") : "";
            var website = Text(data, "website");
            var shots = data.TryGetProperty("screenshots", out var ss) && ss.ValueKind == JsonValueKind.Array
                ? ss.EnumerateArray().Select(x => Text(x, "path_full") is { Length: > 0 } full ? full : Text(x, "path_thumbnail"))
                    .Where(s => s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToArray()
                : Array.Empty<string>();
            var header = Text(data, "header_image");
            var capsule = Text(data, "capsule_image");
            if (capsule.Length == 0) capsule = Text(data, "capsule_imagev5");
            var hero = Text(data, "background_raw");
            if (hero.Length == 0) hero = Text(data, "background");

            if (description.Length == 0 && genres.Length == 0 && developers.Length == 0 && date.Length == 0
                && header.Length == 0 && capsule.Length == 0 && hero.Length == 0 && shots.Length == 0) return null;
            return new GameMeta(description, genres, developers, publishers, date, website, shots, header, capsule, hero, name);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Error($"Steam mağaza verisi alınamadı: {appId}", e);
            return null;
        }
    }

    // Oyun adından Steam mağaza aramasıyla AppID bulur. Önce birebir, sonra güvenli yakın eşleşme.
    private static string NormalizeStoreName(string value) =>
        string.Concat((value ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    internal static double StoreNameScore(string left, string right)
    {
        var a = NormalizeStoreName(left);
        var b = NormalizeStoreName(right);
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        if (Math.Min(a.Length, b.Length) >= 6 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)))
            return (double)Math.Min(a.Length, b.Length) / Math.Max(a.Length, b.Length);

        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            previous = current;
        }
        return 1.0 - (double)previous[b.Length] / Math.Max(a.Length, b.Length);
    }

    public static async Task<string> StoreAppIdAsync(string name, bool loose = false)
    {
        try
        {
            name = name.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
            if (NormalizeStoreName(name).Length == 0) return "";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://store.steampowered.com/api/storesearch/?cc=us&l=english&term={Uri.EscapeDataString(name)}"));
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return "";

            var candidates = new List<(string Id, string Name, double Score)>();
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("name", out var title) || title.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("id", out var id) || !id.TryGetUInt32(out var appId) || appId == 0) continue;
                var candidateName = title.GetString() ?? "";
                candidates.Add((appId.ToString(), candidateName, StoreNameScore(name, candidateName)));
            }
            if (candidates.Count == 0) return "";
            var ordered = candidates.OrderByDescending(c => c.Score).ToList();
            if (ordered[0].Score >= 0.94 && (ordered.Count == 1 || ordered[0].Score > ordered[1].Score))
                return ordered[0].Id;
            if (ordered[0].Score >= 0.84 && (ordered.Count == 1 || ordered[0].Score - ordered[1].Score >= 0.06))
                return ordered[0].Id;

            // Kapak penceresinde seçim kullanıcıda: en yakın sonuç gösterilir.
            if (loose && (ordered[0].Score >= 0.5 || NormalizeStoreName(ordered[0].Name).StartsWith(NormalizeStoreName(name), StringComparison.Ordinal)))
                return ordered[0].Id;

            // Birden fazla benzer sürüm/edition varsa yanlış oyunun görselini bağlama.
            return "";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            Log.Error($"Steam oyun araması: {name}", e);
            return "";
        }
    }

    // GOG aramasıyla oyun görseli bulur.
    public static async Task<string> GogImageAsync(string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://embed.gog.com/games/ajax/filtered?mediaType=game&search={Uri.EscapeDataString(name)}&limit=10"));
            if (doc.RootElement.TryGetProperty("products", out var products) && products.ValueKind == JsonValueKind.Array)
            {
                static string Norm(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
                static string ImageUrl(JsonElement product)
                {
                    if (!product.TryGetProperty("image", out var img) || img.ValueKind != JsonValueKind.String) return "";
                    var url = img.GetString() ?? "";
                    if (url.StartsWith("//")) url = "https:" + url;
                    return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? url : "";
                }
                var target = Norm(name);
                var partialUrl = "";
                var partialScore = int.MaxValue;
                // Önce birebir başlık; mağaza sürüm eki kullanıyorsa en yakın ad eşleşmesi.
                foreach (var p in products.EnumerateArray())
                {
                    var title = p.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                    var normalized = Norm(title);
                    var url = ImageUrl(p);
                    if (url.Length == 0 || normalized.Length == 0) continue;
                    if (normalized == target) return url;
                    if (target.Length >= 4 && (normalized.StartsWith(target, StringComparison.Ordinal)
                        || target.StartsWith(normalized, StringComparison.Ordinal)))
                    {
                        var score = Math.Abs(normalized.Length - target.Length);
                        if (score < partialScore) { partialScore = score; partialUrl = url; }
                    }
                }
                if (partialUrl.Length > 0) return partialUrl;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { Log.Error($"GOG görsel arama: {name}", e); }
        return "";
    }

    private static async Task<bool> ExistsAsync(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var res = await Http.SendAsync(req);
            return res.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    private static async Task<string?> FirstExistingAsync(IEnumerable<string> urls)
    {
        // CDN alternatiflerini aynı anda kontrol et; en hızlı erişilebilir olanı kullan.
        var candidates = urls.Take(6).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (candidates.Length == 0) return null;
        var checks = await Task.WhenAll(candidates.Select(async url => (url, exists: await ExistsAsync(url))));
        return checks.FirstOrDefault(x => x.exists).url;
    }

    // GOG GamesDB: Steam veya GOG kimliğiyle dikey kapak, geniş görsel ve arka plan.
    public static async Task<(string Cover, string Banner, string Hero)> GogGamesDbAsync(string platform, string id)
    {
        if (platform.Length == 0 || id.Length == 0) return ("", "", "");
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://gamesdb.gog.com/platforms/{platform}/external_releases/{Uri.EscapeDataString(id)}"));
            if (!doc.RootElement.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object) return ("", "", "");
            static string Img(JsonElement g, string key)
            {
                if (!g.TryGetProperty(key, out var o) || o.ValueKind != JsonValueKind.Object) return "";
                if (!o.TryGetProperty("url_format", out var u) || u.ValueKind != JsonValueKind.String) return "";
                var url = (u.GetString() ?? "").Replace("{formatter}", "").Replace("{ext}", "jpg");
                return url.StartsWith("http") ? url : "";
            }
            var cover = Img(game, "vertical_cover");
            var banner = Img(game, "horizontal_artwork");
            if (banner.Length == 0) banner = Img(game, "background");
            var hero = Img(game, "background");
            if (hero.Length == 0) hero = banner;
            return (cover, banner, hero);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        { Log.Error($"GOG GamesDB: {platform}/{id}", e); return ("", "", ""); }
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

    // SteamGridDB: Önce doğrudan Steam AppID uç noktalarını kullanır; sonuç yoksa oyun adıyla arar.
    public static async Task<(string Cover, string Hero)> SteamGridDbAsync(string name, string appId, string key)
    {
        if (key.Length == 0) return ("", "");
        try
        {
            static string First(string json)
            {
                if (json.Length == 0) return "";
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True
                    && doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var it in arr.EnumerateArray())
                        if (it.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                            && u.GetString() is { Length: > 0 } url) return url;
                return "";
            }
            static string? GameId(string json)
            {
                if (json.Length == 0) return null;
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
                if (!doc.RootElement.TryGetProperty("data", out var data)) return null;
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var id)) return id.GetInt32().ToString();
                if (data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0 && data[0].TryGetProperty("id", out var first)) return first.GetInt32().ToString();
                return null;
            }

            var cover = "";
            var hero = "";
            var hasSteamAppId = uint.TryParse(appId, out var steamId) && steamId > 0;
            if (hasSteamAppId)
            {
                // SGDB bu iki platform uç noktasında oyunu önceden aratmadan içerik döndürebilir.
                var direct = await Task.WhenAll(
                    SgdbGet($"{SteamGridDbApi}/grids/steam/{appId}?dimensions=600x900&limit=1", key),
                    SgdbGet($"{SteamGridDbApi}/heroes/steam/{appId}?limit=1", key));
                cover = First(direct[0]);
                hero = First(direct[1]);
            }

            if (cover.Length == 0 || hero.Length == 0)
            {
                string? gameId = null;
                if (hasSteamAppId)
                    gameId = GameId(await SgdbGet($"{SteamGridDbApi}/games/steam/{appId}", key));
                if (gameId == null && name.Length > 0)
                    gameId = GameId(await SgdbGet($"{SteamGridDbApi}/search/autocomplete/{Uri.EscapeDataString(name)}", key));
                if (gameId != null)
                {
                    var fallback = new List<Task<string>>();
                    if (cover.Length == 0) fallback.Add(SgdbGet($"{SteamGridDbApi}/grids/game/{gameId}?dimensions=600x900&limit=1", key));
                    if (hero.Length == 0) fallback.Add(SgdbGet($"{SteamGridDbApi}/heroes/game/{gameId}?limit=1", key));
                    var results = await Task.WhenAll(fallback);
                    var index = 0;
                    if (cover.Length == 0) cover = First(results[index++]);
                    if (hero.Length == 0) hero = First(results[index]);
                }
            }
            return (cover, hero);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        { Log.Error($"SteamGridDB: {name}", e); return ("", ""); }
    }

    // Görselleri dener: Steam CDN, mağaza API görselleri (header/capsule/hero), GOG GamesDB, SteamGridDB, GOG araması.
    // Her kaynağa kısa bir süre tanınır; yavaş ya da yanıt vermeyen kaynak beklenmez, sıradaki kaynak hemen kullanılır.
    public static async Task<(string ArtId, string CoverUrl, string BannerUrl, string HeroUrl)> ResolveArtAsync(string name, string appId, string sgdbKey,
        string headerUrl = "", string heroUrl = "", string capsuleUrl = "")
    {
        // Steam artık yeni oyun görsellerinde hash klasörleri kullanabiliyor.
        // Store API'nin header adresi varsa aynı klasördeki kardeş görselleri de dene.
        var no = Task.FromResult<string?>(null);
        var assets = await SteamArtwork.AssetsAsync(appId);
        if (assets != null && assets.Cover.Length > 0 && assets.Header.Length > 0 && assets.Hero.Length > 0)
            return (appId, assets.Cover2x.Length > 0 ? assets.Cover2x : assets.Cover, assets.Header, assets.Hero);
        if (assets != null)
        {
            if (assets.Header.Length > 0) headerUrl = assets.Header;
            if (assets.Hero.Length > 0) heroUrl = assets.Hero;
        }
        var coverTask = appId.Length > 0
            ? FirstExistingAsync(SteamArtwork.Candidates(appId, "library_600x900.jpg", headerUrl)) : no;
        var headerTask = appId.Length > 0
            ? FirstExistingAsync(SteamArtwork.Candidates(appId, "header.jpg", headerUrl)) : no;
        var heroTask = appId.Length > 0
            ? FirstExistingAsync(SteamArtwork.Candidates(appId, "library_hero.jpg", headerUrl)) : no;

        // CDN kontrolü 3 saniyeyi aşarsa diğer kaynakları bekletme.
        await Task.WhenAny(Task.WhenAll(coverTask, headerTask, heroTask), Task.Delay(TimeSpan.FromSeconds(3)));
        var steamCover = coverTask.IsCompletedSuccessfully ? coverTask.Result : null;
        var steamHeader = headerTask.IsCompletedSuccessfully ? headerTask.Result : null;
        var steamHero = heroTask.IsCompletedSuccessfully ? heroTask.Result : null;

        var cover = assets?.Cover is { Length: > 0 } listed ? listed : steamCover ?? "";
        var banner = assets?.Header is { Length: > 0 } listedHeader ? listedHeader
            : steamHeader ?? (headerUrl.Length > 0 ? headerUrl : capsuleUrl);
        var hero = assets?.Hero is { Length: > 0 } listedHero ? listedHero : steamHero ?? (heroUrl.Length > 0 ? heroUrl : "");
        if (cover.Length > 0 && banner.Length > 0 && hero.Length > 0)
            return (appId, cover, banner, hero);

        // GOG, SteamGridDB ve GOG mağaza araması birbirinden bağımsızdır.
        Task<(string Cover, string Banner, string Hero)> gogTask = appId.Length > 0
            ? GogGamesDbAsync("steam", appId) : Task.FromResult(("", "", ""));
        var sgdbTask = SteamGridDbAsync(name, appId, sgdbKey);
        var gogSearchTask = GogImageAsync(name);

        // SGDB'de kimlik bulma + kapak + hero istekleri seri yapılır; 6 saniyelik
        // eski süre başarılı API yanıtı gelmeden görevi kesebiliyordu.
        await Task.WhenAny(Task.WhenAll(gogTask, sgdbTask, gogSearchTask), Task.Delay(TimeSpan.FromSeconds(12)));
        var gog = gogTask.IsCompletedSuccessfully ? gogTask.Result : ("", "", "");
        var sgdb = sgdbTask.IsCompletedSuccessfully ? sgdbTask.Result : ("", "");
        var store = gogSearchTask.IsCompletedSuccessfully ? gogSearchTask.Result : "";

        if (cover.Length == 0)
        {
            cover = gog.Item1;
            if (cover.Length == 0) cover = sgdb.Item1;
            if (cover.Length == 0) cover = store;
            if (cover.Length == 0) cover = capsuleUrl;
            if (cover.Length == 0) cover = headerUrl;
            if (cover.Length == 0 && appId.Length > 0)
                cover = SteamArtwork.Candidates(appId, "header.jpg", headerUrl).FirstOrDefault() ?? "";
        }
        if (banner.Length == 0)
        {
            banner = gog.Item2;
            if (banner.Length == 0) banner = sgdb.Item2;
            if (banner.Length == 0) banner = store;
            if (banner.Length == 0 && appId.Length > 0)
                banner = SteamArtwork.Candidates(appId, "header.jpg", headerUrl).FirstOrDefault() ?? "";
        }
        if (hero.Length == 0)
        {
            hero = gog.Item3;
            if (hero.Length == 0) hero = sgdb.Item2;
            if (hero.Length == 0) hero = store;
            if (hero.Length == 0) hero = banner;
            if (hero.Length == 0 && appId.Length > 0)
                hero = SteamArtwork.Candidates(appId, "header.jpg", headerUrl).FirstOrDefault() ?? "";
        }

        var hasSteamArt = steamCover != null || steamHeader != null || steamHero != null;
        return (hasSteamArt || headerUrl.Length > 0 || heroUrl.Length > 0 || cover.Length > 0 || banner.Length > 0 ? appId : "",
            cover, banner, hero);
    }

    public static async Task<string?> NameAsync(string appId)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://store.steampowered.com/api/appdetails?appids={appId}&filters=basic"));
            var app = doc.RootElement.GetProperty(appId);
            return app.GetProperty("success").GetBoolean() ? app.GetProperty("data").GetProperty("name").GetString() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}
