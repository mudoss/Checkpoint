using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Checkpoint;

public sealed record GameMeta(string Description, string Genres, string Developer, string Publisher, string ReleaseDate, string Website, string[] Screenshots, string Header = "", string Capsule = "", string Hero = "");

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
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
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

    // Steam mağazasından kısa açıklama, tür, geliştirici, yayıncı ve çıkış tarihi.
    public static async Task<GameMeta?> MetaAsync(string appId, string lang)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://store.steampowered.com/api/appdetails?appids={appId}&l={lang}&filters=basic,genres,release_date,developers,publishers,screenshots,website,header_image,capsule_image,library_hero,background_raw"));
            var app = doc.RootElement.GetProperty(appId);
            if (!app.GetProperty("success").GetBoolean()) return null;
            var data = app.GetProperty("data");
            static string Text(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static string List(JsonElement e, string name, string key) =>
                e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", arr.EnumerateArray().Select(x => Text(x, key)).Where(s => s.Length > 0)) : "";
            var description = Text(data, "short_description");
            var genres = List(data, "genres", "description");
            var developers = List(data, "developers", "name");
            var publishers = List(data, "publishers", "name");
            var date = data.TryGetProperty("release_date", out var rd) ? Text(rd, "date") : "";
            var website = Text(data, "website");
            var shots = data.TryGetProperty("screenshots", out var ss) && ss.ValueKind == JsonValueKind.Array
                ? ss.EnumerateArray().Select(x => Text(x, "path_thumbnail") is { Length: > 0 } t ? t : Text(x, "path_full")).Where(s => s.Length > 0).Take(12).ToArray()
                : Array.Empty<string>();
            var header = Text(data, "header_image");
            var capsule = Text(data, "capsule_image");
            var hero = Text(data, "library_hero");
            if (hero.Length == 0) hero = Text(data, "background_raw");
            if (description.Length == 0 && genres.Length == 0 && developers.Length == 0 && date.Length == 0 && header.Length == 0) return null;
            return new GameMeta(description, genres, developers, publishers, date, website, shots, header, capsule, hero);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    // Oyun adından Steam mağaza aramasıyla AppID bulur (Steam dışı oyunların görselleri için).
    public static async Task<string> StoreAppIdAsync(string name)
    {
        try
        {
            // İlk sonuç yanlış oyun olabilir: ad birebir aynı olmalı (boşluk ve işaretler yok sayılır).
            static string Norm(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
            var target = Norm(name);
            if (target.Length == 0) return "";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(name)}&cc=us&l=english"));
            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var item in items.EnumerateArray())
                    if (item.TryGetProperty("name", out var title) && title.ValueKind == JsonValueKind.String
                        && Norm(title.GetString() ?? "") == target
                        && item.TryGetProperty("id", out var id) && id.TryGetUInt32(out var n) && n > 0) return n.ToString();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { Log.Error($"Steam görsel arama: {name}", e); }
        return "";
    }

    // GOG aramasıyla oyun görseli bulur.
    public static async Task<string> GogImageAsync(string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://www.gog.com/games/ajax/filtered?mediaType=game&search={Uri.EscapeDataString(name)}&limit=3"));
            if (doc.RootElement.TryGetProperty("products", out var products) && products.ValueKind == JsonValueKind.Array)
                foreach (var p in products.EnumerateArray())
                    if (p.TryGetProperty("image", out var img) && img.ValueKind == JsonValueKind.String)
                    {
                        var url = img.GetString() ?? "";
                        if (url.StartsWith("//")) url = "https:" + url;
                        if (url.Length > 0) return url;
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
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var res = await Http.SendAsync(req);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync() : "";
    }

    // SteamGridDB: ücretsiz API anahtarı varsa dikey kapak ve kahraman görseli.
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
                        if (it.TryGetProperty("url", out var u) && u.GetString() is { Length: > 0 } url) return url;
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
            string? gameId = null;
            if (appId.Length > 0) gameId = GameId(await SgdbGet($"https://steamgriddb.com/api/v2/games/steam/{appId}", key));
            if (gameId == null) gameId = GameId(await SgdbGet($"https://steamgriddb.com/api/v2/search/autocomplete/{Uri.EscapeDataString(name)}", key));
            if (gameId == null) return ("", "");
            var cover = First(await SgdbGet($"https://steamgriddb.com/api/v2/grids/game/{gameId}?dimensions=600x900&limit=1", key));
            var hero = First(await SgdbGet($"https://steamgriddb.com/api/v2/heroes/game/{gameId}?limit=1", key));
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
        var root = appId.Length > 0 ? $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/" : "";
        // 1) Steam CDN: üç adres paralel denenir, en fazla 3 saniye beklenir.
        var no = Task.FromResult(false);
        var lcT = root.Length > 0 ? ExistsAsync(root + "library_600x900.jpg") : no;
        var lhT = root.Length > 0 ? ExistsAsync(root + "header.jpg") : no;
        var lheroT = root.Length > 0 ? ExistsAsync(root + "library_hero.jpg") : no;
        await Task.WhenAny(Task.WhenAll(lcT, lhT, lheroT), Task.Delay(TimeSpan.FromSeconds(3)));
        var legacyCover = lcT.IsCompletedSuccessfully && lcT.Result;
        var legacyHeader = lhT.IsCompletedSuccessfully && lhT.Result;
        var legacyHero = lheroT.IsCompletedSuccessfully && lheroT.Result;
        var cover = legacyCover ? root + "library_600x900.jpg" : "";
        var banner = legacyHeader ? root + "header.jpg" : (headerUrl.Length > 0 ? headerUrl : "");
        var hero = legacyHero ? root + "library_hero.jpg" : (heroUrl.Length > 0 ? heroUrl : "");
        if (cover.Length > 0 && banner.Length > 0 && hero.Length > 0) return (appId, cover, banner, hero);
        // 2) Yedek kaynaklar aynı anda başlar; hepsine birlikte en fazla 6 saniye tanınır (süreler toplanmaz).
        Task<(string Cover, string Banner, string Hero)> gogT = appId.Length > 0 ? GogGamesDbAsync("steam", appId) : Task.FromResult(("", "", ""));
        var sgdbT = SteamGridDbAsync(name, appId, sgdbKey);
        var storeT = GogImageAsync(name);
        await Task.WhenAny(Task.WhenAll(gogT, sgdbT, storeT), Task.Delay(TimeSpan.FromSeconds(6)));
        (string Cover, string Banner, string Hero) gog = gogT.IsCompletedSuccessfully ? gogT.Result : ("", "", "");
        (string Cover, string Hero) sgdb = sgdbT.IsCompletedSuccessfully ? sgdbT.Result : ("", "");
        var store = storeT.IsCompletedSuccessfully ? storeT.Result : "";
        if (cover.Length == 0)
        {
            cover = gog.Cover;
            if (cover.Length == 0) cover = sgdb.Cover;
            if (cover.Length == 0) cover = store;
            if (cover.Length == 0) cover = capsuleUrl;
            if (cover.Length == 0) cover = headerUrl;
            if (cover.Length == 0 && root.Length > 0) cover = root + "header.jpg";
        }
        if (banner.Length == 0)
        {
            banner = gog.Banner;
            if (banner.Length == 0) banner = sgdb.Hero;
            if (banner.Length == 0) banner = store;
            if (banner.Length == 0 && root.Length > 0) banner = root + "header.jpg";
        }
        if (hero.Length == 0)
        {
            hero = gog.Hero;
            if (hero.Length == 0) hero = sgdb.Hero;
            if (hero.Length == 0) hero = store;
            if (hero.Length == 0) hero = banner;
            if (hero.Length == 0 && root.Length > 0) hero = root + "header.jpg";
        }
        return (legacyCover || legacyHeader || legacyHero || headerUrl.Length > 0 || heroUrl.Length > 0 || cover.Length > 0 || banner.Length > 0 ? appId : "", cover, banner, hero);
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
