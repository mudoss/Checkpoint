using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Checkpoint;

public sealed record EaItem(string Id, string Name, string Description, string Icon, bool Earned, double Progress, double Total);
public sealed record EaSetInfo(string Set, string Game, string Exe, List<EaItem> Items);

// EA Desktop, başarım listesini EADesktopVerbose.log içine XML olarak yazar.
public static class Ea
{
    public const string LogName = "EADesktopVerbose.log";
    private static (string Stamp, Dictionary<string, EaSetInfo> Sets) _cache = ("", new());

    public static Dictionary<string, EaSetInfo> Parse(string text)
    {
        var exes = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(text, @"Processing launch request:\s+offerId\[[^\]]*\]\s+contentId\[(\d+)\]\s+exe\[([^\]]+)\]"))
            exes[m.Groups[1].Value] = m.Groups[2].Value.Replace("\\\\", "\\").Replace('/', '\\');

        var sets = new Dictionary<string, EaSetInfo>();
        foreach (Match set in Regex.Matches(text, @"<AchievementSet\b([^>]*)>(.*?)</AchievementSet>", RegexOptions.Singleline))
        {
            var head = Attributes(set.Groups[1].Value);
            if (!head.TryGetValue("Name", out var name) || name.Length == 0) continue;
            var items = new List<EaItem>();
            foreach (Match a in Regex.Matches(set.Groups[2].Value, @"<Achievement\b([^>]*?)/>", RegexOptions.Singleline))
            {
                var at = Attributes(a.Groups[1].Value);
                string Get(string k) => at.GetValueOrDefault(k, "");
                double Num(string k) => double.TryParse(Get(k), System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
                var image = Regex.Replace(Get("ImageId"), "^achieve:", "", RegexOptions.IgnoreCase);
                var id = Get("Id").Length > 0 ? Get("Id") : Regex.Match(image, @"-(\d+)$").Groups[1].Value;
                if (id.Length == 0) continue;
                double progress = Num("Progress"), total = Num("Total");
                items.Add(new EaItem(id, Get("Name"), Get("Description"),
                    image.Length > 0 ? $"https://achievements.gameservices.ea.com/achievements/icons/{image}-208.png" : "",
                    Num("Count") > 0 || (total > 0 && progress >= total), progress, total));
            }
            var parts = name.Split('_');
            var exe = parts.Length > 1 ? exes.GetValueOrDefault(parts[1], "") : "";
            sets[name] = new EaSetInfo(name, head.GetValueOrDefault("GameName", ""), exe, items); // son kayıt geçerli
        }
        return sets;
    }

    private static Dictionary<string, string> Attributes(string text) =>
        Regex.Matches(text, @"(\w+)=""([^""]*)""").GroupBy(m => m.Groups[1].Value)
            .ToDictionary(g => g.Key, g => WebUtility.HtmlDecode(g.Last().Groups[2].Value));

    // Dosya değişmediyse yeniden ayrıştırılmaz.
    public static Dictionary<string, EaSetInfo> Read(string log) => Read(log, out _);

    // ok: günlük hatasız okundu. Okuma hatasında son önbellek döner, ok=false olur.
    public static Dictionary<string, EaSetInfo> Read(string log, out bool ok)
    {
        lock (CacheGate) return ReadLocked(log, out ok);
    }

    private static readonly object CacheGate = new();

    private static Dictionary<string, EaSetInfo> ReadLocked(string log, out bool ok)
    {
        ok = false;
        try
        {
            var files = new[] { Path.ChangeExtension(log, ".bak"), log }.Where(File.Exists).Select(f => new FileInfo(f)).ToList();
            var stamp = string.Join(";", files.Select(f => $"{f.FullName}:{f.Length}:{f.LastWriteTimeUtc.Ticks}"));
            if (stamp == _cache.Stamp) { ok = true; return _cache.Sets; }
            var text = string.Concat(files.Select(f =>
            {
                using var reader = new StreamReader(new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            })).Replace("\0", "");
            _cache = (stamp, Parse(text));
            ok = true;
            return _cache.Sets;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return _cache.Sets; }
    }

    public static List<EaItem> Items(Game g) => Items(g, out _);

    // Günlük döndürülüp set silinirse son bilinen durum önbellekten gelir.
    // ok: liste eksiksiz okundu. Günlük okunamazsa önbellek döner, ok=false olur.
    public static List<EaItem> Items(Game g, out bool ok)
    {
        ok = false;
        var cache = Path.Combine(Settings.Dir, "cache", "ea_" + string.Concat(g.EaSet.Split(Path.GetInvalidFileNameChars())) + ".json");
        try
        {
            if (Read(g.SaveFile, out var readOk).TryGetValue(g.EaSet, out var set))
            {
                var json = JsonSerializer.Serialize(set.Items);
                // Önbellek yazılamazsa (kilit, izin) liste yine de gösterilir.
                try
                {
                    if (!File.Exists(cache) || File.ReadAllText(cache) != json)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                        File.WriteAllText(cache, json);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("EA önbelleği yazılamadı", e); }
                ok = readOk;
                return set.Items;
            }
            return File.Exists(cache) ? JsonSerializer.Deserialize<List<EaItem>>(File.ReadAllText(cache)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
}
