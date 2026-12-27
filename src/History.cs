using System.IO;
using System.Text.Json;

namespace Checkpoint;

public sealed class HistoryData
{
    public Dictionary<string, Dictionary<string, DateTime?>> Games { get; set; } = new();
}

// Checkpoint'nın kendi belleği: açılan başarımların kimlikleri ve zamanları.
// Kayıt dosyası silinse bile bu bilgi korunur; yedeğe de girer.
public static class History
{
    private static string FilePath => Path.Combine(Settings.Dir, "history.json");
    private static readonly HistoryData Data = LoadAll();
    private static readonly object Gate = new();

    private static HistoryData LoadAll()
    {
        var text = AtomicFile.ReadJsonText(FilePath, "Başarım geçmişi okunamadı");
        if (text == null) return new();
        try
        {
            var data = JsonSerializer.Deserialize<HistoryData>(text) ?? new();
            data.Games ??= new();
            foreach (var (gameKey, map) in data.Games.ToList())
            {
                if (map == null) { data.Games.Remove(gameKey); continue; }
                // Eski sürüm zamanı bilinmeyen başarıma 01.01.0001 yazıyordu; "bilinmiyor" olarak okunur.
                foreach (var id in map.Where(p => p.Value?.Year < 1971).Select(p => p.Key).ToList()) map[id] = null;
            }
            return data;
        }
        catch (JsonException e) { Log.Error("Başarım geçmişi okunamadı", e); return new(); }
    }

    private static void Save()
    {
        if (Settings.Frozen) return; // geri yüklenen dosyanın üzerine eski veri yazılmaz
        try { AtomicFile.Write(FilePath, JsonSerializer.Serialize(Data)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Başarım geçmişi yazılamadı", e); }
    }

    // Okunacak geçmişin kopyası döner; panel arka planda güvenle gezebilir.
    public static Dictionary<string, DateTime?> For(Game g)
    {
        var key = Scanner.Key(g);
        lock (Gate)
            return key.Length > 0 && Data.Games.TryGetValue(key, out var map) && map != null
                ? new Dictionary<string, DateTime?>(map) : new();
    }

    public static void Record(Game g, IEnumerable<string> ids, IReadOnlyDictionary<string, DateTime> times)
    {
        var key = Scanner.Key(g);
        if (key.Length == 0) return;
        lock (Gate)
        {
            if (!Data.Games.TryGetValue(key, out var map) || map == null) Data.Games[key] = map = new();
            var changed = false;
            foreach (var id in ids)
            {
                if (id.Length == 0) continue;
                DateTime? time = times.TryGetValue(id, out var known) ? known : null;
                if (!map.TryGetValue(id, out var existing)) { map[id] = time; changed = true; }
                else if (existing == null && time != null) { map[id] = time; changed = true; }
            }
            if (changed) Save();
        }
    }

    // Kayıt dosyasında artık açık olmayan başarımlar geçmişten de çıkarılır.
    public static void Forget(Game g, IEnumerable<string> ids)
    {
        var key = Scanner.Key(g);
        if (key.Length == 0) return;
        lock (Gate)
        {
            if (!Data.Games.TryGetValue(key, out var map) || map == null) return;
            var changed = false;
            foreach (var id in ids) changed |= map.Remove(id);
            if (changed) Save();
        }
    }

    // Kaldırılan oyunun geçmişi de silinir; yeniden eklenince eski kayıtlar dönmez.
    public static void Remove(Game g)
    {
        var key = Scanner.Key(g);
        lock (Gate) { if (key.Length > 0 && Data.Games.Remove(key)) Save(); }
    }
}
