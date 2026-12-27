using System.Globalization;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Checkpoint;

public sealed class Achievement : INotifyPropertyChanged
{
    private string? _icon;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value) return;
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }
    public double? Percent { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string TierColor => Settings.Current.TrophyMode
        ? Percent switch { < 20 => "#F2B84B", < 50 => "#C9D1DE", null => "#4A4E5A", _ => "#C08457" }
        : Percent switch { < 10 => "#F2B84B", < 30 => "#C9D1DE", null => "#4A4E5A", _ => "#C08457" };
    public bool Hidden { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayDescription => Hidden && !Settings.Current.ShowHidden ? "" : Description;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Unlocked { get; set; }
    // SmartSteamEmu kimlik yerine adın CRC32 değerini yazar.
    public bool Is(string id) => Id.Equals(id, StringComparison.OrdinalIgnoreCase)
        || (id.StartsWith("crc:") && id == "crc:" + Formats.Crc32(Id).ToString("x8"));
    public string Rarity => Percent is double p ? "%" + p.ToString("0.0") : "–";
    [System.Text.Json.Serialization.JsonIgnore] public DateTime? Time { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Status => Unlocked ? "✔ " + L.I["Done1"] : L.I["Locked"];
    [System.Text.Json.Serialization.JsonIgnore]
    public string When => !Unlocked ? "" : Time is DateTime t ? t.ToString("dd.MM.yyyy HH:mm") : "—";
}

public static class AchievementService
{
    public static HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Api = "https://api.steampowered.com/ISteamUserStats/";

    // Sıra: önbellek, Steam Web API, oyunun yanındaki steam_settings\achievements.json
    public static async Task<List<Achievement>> GetAsync(Game game, string lang, string key)
    {
        // Liste simgeler beklenmeden döner; diskte olanlar yerel yoldan gösterilir.
        var list = await SchemaAsync(game, lang, key);
        await IconCache.UseCachedAsync(list);
        // Oyun klasörü taraması arayüz iş parçacığında yapılmaz.
        await Task.Run(() => UseGameImages(list, game, lang));
        // Yerel ikonların ilk decode işlemini kaydırma sırasında değil, arka planda tamamla.
        await CardImageConverter.PreloadLocalAsync(list.Select(a => a.Icon), 48, 48);
        return list;
    }

    // Bildirim için: yalnızca ilgili başarımın simgesi indirilir, diğerleri beklenmez.
    public static async Task<Achievement?> GetOneAsync(Game game, string lang, string key, string id)
    {
        var found = (await SchemaAsync(game, lang, key)).FirstOrDefault(a => a.Is(id));
        if (found != null) UseGameImages(new() { found }, game, lang);
        if (found?.Icon is string icon) found.Icon = await IconCache.LocalAsync(icon, urgent: true);
        return found;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<List<Achievement>>>> Pending = new();

    // Aynı oyun için eşzamanlı istekler tek indirmeyi paylaşır; her çağıran kendi kopyasını alır.
    private static async Task<List<Achievement>> SchemaAsync(Game game, string lang, string key)
    {
        var request = $"{game.AppId}|{game.EaSet}|{game.SaveFile}|{game.SavePath}|{lang}";
        var shared = Pending.GetOrAdd(request, _ => new(() => GetCoreAsync(game, lang, key)));
        try { return JsonSerializer.Deserialize<List<Achievement>>(JsonSerializer.Serialize(await shared.Value)) ?? new(); }
        finally { Pending.TryRemove(request, out _); }
    }

    private static async Task<List<Achievement>> GetCoreAsync(Game game, string lang, string key)
    {
        if (game.EaSet.Length > 0)
            return Ea.Items(game).Select(i => new Achievement { Id = i.Id, Name = i.Name, Description = i.Description, Icon = i.Icon.Length > 0 ? i.Icon : null }).ToList();
        if (Official.IsGog(game.SaveFile)) return Official.GogSchema(game.SaveFile);
        if (Official.IsUbisoft(game.SaveFile)) return Official.UbisoftSchema(game.SaveFile, UbisoftLocale(lang));
        var steamLang = lang;
        var cache = uint.TryParse(game.AppId, out var id)
            ? Path.Combine(Settings.Dir, "cache", $"{id}_{steamLang}.json") : null;
        List<Achievement>? cached = null;
        if (cache != null && File.Exists(cache))
        {
            try { cached = JsonSerializer.Deserialize<List<Achievement>>(await File.ReadAllTextAsync(cache)) ?? new(); }
            catch (Exception e) when (e is IOException or JsonException) { Log.Error($"Önbellek okunamadı: {Path.GetFileName(cache)}", e); }
            // Önbellek 30 günden yeniyse ağa gidilmez; eskiyse yenilenir, ağ yoksa eskisi kullanılır.
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(cache);
            if (cached is { Count: > 0 } && age < TimeSpan.FromDays(30)) return cached;
            // Başarımı olmayan oyun her açılışta yeniden sorulmaz; günde bir kez denenir.
            if (cached is { Count: 0 } && age < TimeSpan.FromDays(1)) return cached;
        }
        if (cache == null) return ReadLocal(game, steamLang);

        List<Achievement> list;
        try
        {
            list = await FetchKeylessAsync(id, steamLang);
            if (list.Count == 0 && key.Length > 0) list = await FetchAsync(id, steamLang, key);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Error($"Başarımlar alınamadı ({game.AppId})", e);
            if (cached is { Count: > 0 }) return cached;
            var local = ReadLocal(game, steamLang);
            if (local.Count > 0) return local;
            throw;
        }
        if (list.Count == 0)
        {
            if (cached is { Count: > 0 }) return cached;
            var fallback = ReadLocal(game, steamLang);
            if (fallback.Count > 0) await AddPercentagesAsync(fallback, id);
            // Yerel liste de boş sonuç da saklanır; her açılışta ve tıklamada yeniden aranmaz.
            Store(cache, fallback, DateTime.UtcNow);
            return fallback;
        }
        Store(cache, list, DateTime.UtcNow);
        return list;
    }

    private static void Store(string cache, List<Achievement> list, DateTime written)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            File.WriteAllText(cache, JsonSerializer.Serialize(list));
            File.SetLastWriteTimeUtc(cache, written);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error($"Önbellek yazılamadı: {cache}", e); }
    }

    private static string UbisoftLocale(string steam) => steam switch
    {
        "turkish" => "tr", "german" => "de", "french" => "fr", "spanish" => "es", "russian" => "ru", _ => "en",
    };

    // IPlayerService/GetGameAchievements anahtar istemez.
    private static async Task<List<Achievement>> FetchKeylessAsync(uint id, string lang)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(
            $"https://api.steampowered.com/IPlayerService/GetGameAchievements/v1/?appid={id}&language={lang}"));
        var list = new List<Achievement>();
        if (!doc.RootElement.GetProperty("response").TryGetProperty("achievements", out var items)) return list;
        foreach (var a in items.EnumerateArray())
        {
            var icon = Str(a, "icon", lang);
            list.Add(new Achievement
            {
                Id = Str(a, "internal_name", lang), Name = Str(a, "localized_name", lang), Description = Str(a, "localized_desc", lang),
                Icon = icon.Length == 0 ? null : icon.StartsWith("http") ? icon : $"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{id}/{icon}",
                Percent = a.TryGetProperty("player_percent_unlocked", out var p) && double.TryParse(p.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null,
                Hidden = IsHidden(a),
            });
        }
        return list;
    }

    private static async Task<List<Achievement>> FetchAsync(uint id, string lang, string key)
    {
        var list = new List<Achievement>();
        using var schema = JsonDocument.Parse(await Http.GetStringAsync(
            $"{Api}GetSchemaForGame/v2/?appid={id}&l={lang}&key={Uri.EscapeDataString(key)}"));
        if (!schema.RootElement.GetProperty("game").TryGetProperty("availableGameStats", out var stats)
            || !stats.TryGetProperty("achievements", out var items)) return list;
        foreach (var a in items.EnumerateArray())
        {
            // Anahtarlı şema simgesi tam adres değil, dosya adıdır (40 karakterlik özet).
            var icon = Str(a, "icon", lang);
            if (icon.Length > 0 && !icon.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                icon = $"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{id}/{icon}";
            list.Add(new Achievement { Id = Str(a, "name", lang), Name = Str(a, "displayName", lang),
                Description = Str(a, "description", lang), Icon = icon.Length > 0 ? icon : null, Hidden = IsHidden(a) });
        }

        await AddPercentagesAsync(list, id);
        return list;
    }

    // Steam gizli başarım bilgisi: true/false ya da 0/1 olabilir.
    private static bool IsHidden(JsonElement a)
    {
        if (!a.TryGetProperty("hidden", out var h)) return false;
        return h.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => h.TryGetInt32(out var n) && n != 0,
            JsonValueKind.String => h.GetString()?.ToLowerInvariant() is "1" or "true",
            _ => false,
        };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, Dictionary<string, double>> Rates = new();

    // Nadirlik oranı anahtarsız uç noktadan gelir; alınamazsa boş kalır.
    private static async Task AddPercentagesAsync(List<Achievement> list, uint id)
    {
        try
        {
            if (!Rates.TryGetValue(id, out var map))
            {
                using var rates = JsonDocument.Parse(await Http.GetStringAsync($"{Api}GetGlobalAchievementPercentagesForApp/v2/?gameid={id}"));
                map = new Dictionary<string, double>();
                foreach (var a in rates.RootElement.GetProperty("achievementpercentages").GetProperty("achievements").EnumerateArray())
                    if (double.TryParse(a.GetProperty("percent").ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                        map[a.GetProperty("name").GetString()!] = p;
                Rates[id] = map;
            }
            foreach (var a in list) if (map.TryGetValue(a.Id, out var p)) a.Percent = p;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { }
    }

    // Değer düz metin ya da {"english": "...", "turkish": "..."} olabilir.
    private static string Str(JsonElement obj, string name, string lang)
    {
        if (!obj.TryGetProperty(name, out var v)) return "";
        if (v.ValueKind == JsonValueKind.Object && !v.TryGetProperty(lang, out v) && !obj.GetProperty(name).TryGetProperty("english", out v)) return "";
        return v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    }

    // Yapılandırmada adı geçen resim klasörde yoksa, Steam dosya adıyla (40 karakterlik özet) indirilir.
    private static string? LocalIcon(string dir, string icon, string appId)
    {
        if (icon.Length == 0) return null;
        if (icon.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return icon;
        var path = Path.Combine(dir, icon);
        if (File.Exists(path)) return path;
        var name = Path.GetFileName(icon);
        var stem = Path.GetFileNameWithoutExtension(name);
        return stem.Length == 40 && stem.All(Uri.IsHexDigit) && uint.TryParse(appId, out var id)
            ? $"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{id}/{name}" : null;
    }

    // Yedek kaynak: Steam simgesi diskte yoksa oyunun steam_settings klasöründeki resim kullanılır.
    private static void UseGameImages(List<Achievement> list, Game game, string lang)
    {
        bool Missing(Achievement a) => a.Icon == null || a.Icon.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        if (!list.Any(Missing)) return;
        var local = ReadLocal(game, lang).Where(a => a.Icon != null && File.Exists(a.Icon))
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Icon, StringComparer.OrdinalIgnoreCase);
        foreach (var a in list.Where(Missing))
            if (local.TryGetValue(a.Id, out var path)) a.Icon = path;
    }

    private static List<Achievement> ReadLocal(Game game, string lang)
    {
        var list = new List<Achievement>();
        var root = Path.GetDirectoryName(game.ExePath);
        if (!Directory.Exists(root)) return list;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        try
        {
            var file = Directory.EnumerateFiles(root, "achievements.json", options)
                .FirstOrDefault(f => Path.GetFileName(Path.GetDirectoryName(f)) == "steam_settings");
            if (file == null) return list;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var a in doc.RootElement.EnumerateArray())
            {
                var icon = Str(a, "icon", lang);
                list.Add(new Achievement { Id = Str(a, "name", lang), Name = Str(a, "displayName", lang),
                    Description = Str(a, "description", lang),
                    Icon = LocalIcon(Path.GetDirectoryName(file)!, icon, game.AppId) });
            }
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { Log.Error($"Yerel başarım dosyası okunamadı ({game.AppId})", e); }
        return list;
    }
}
