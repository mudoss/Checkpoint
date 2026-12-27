using System.IO;
using System.Text.Json;

namespace Checkpoint;

public sealed class ManualState
{
    public bool Unlocked { get; set; }
    public DateTime? Time { get; set; }
}

public sealed class ManualData
{
    public Dictionary<string, Dictionary<string, ManualState>> Games { get; set; } = new();
}

// Kullanıcının elle açtığı ya da kilitlediği başarımlar. Oyun kayıt dosyalarına dokunulmaz.
public static class Manual
{
    private static string FilePath => Path.Combine(Settings.Dir, "manual.json");
    private static readonly ManualData Data = LoadAll();
    // Panel listesi arka planda da okuyabildiği için işaretler kilitle korunur.
    private static readonly object Gate = new();

    private static ManualData LoadAll()
    {
        var text = AtomicFile.ReadJsonText(FilePath, "Manuel işaretler okunamadı");
        if (text == null) return new();
        try
        {
            var data = JsonSerializer.Deserialize<ManualData>(text) ?? new();
            // Bozuk ya da elle düzenlenmiş dosyadaki boş kayıtlar atılır.
            data.Games ??= new();
            foreach (var (gameKey, map) in data.Games.ToList())
            {
                if (map == null) { data.Games.Remove(gameKey); continue; }
                foreach (var id in map.Where(p => p.Value == null).Select(p => p.Key).ToList()) map.Remove(id);
            }
            return data;
        }
        catch (JsonException e) { Log.Error("Manuel işaretler okunamadı", e); return new(); }
    }

    private static void Save()
    {
        if (Settings.Frozen) return; // geri yüklenen dosyanın üzerine eski veri yazılmaz
        try { AtomicFile.Write(FilePath, JsonSerializer.Serialize(Data)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Manuel işaretler yazılamadı", e); }
    }

    // Okunacak işaretlerin kopyası döner; çağıran listeyi arka planda güvenle gezebilir.
    public static Dictionary<string, ManualState> For(Game g)
    {
        var key = Scanner.Key(g);
        lock (Gate)
            return key.Length > 0 && Data.Games.TryGetValue(key, out var map) && map != null
                ? new Dictionary<string, ManualState>(map) : new();
    }

    public static void Set(Game g, string id, bool unlocked)
    {
        var key = Scanner.Key(g);
        if (key.Length == 0 || id.Length == 0) return;
        lock (Gate)
        {
            if (!Data.Games.TryGetValue(key, out var map) || map == null) Data.Games[key] = map = new();
            map[id] = new ManualState { Unlocked = unlocked, Time = unlocked ? DateTime.Now : null };
            Save();
        }
    }

    public static void Clear(Game g, string id)
    {
        var key = Scanner.Key(g);
        lock (Gate)
        {
            if (Data.Games.TryGetValue(key, out var map) && map != null && map.Remove(id)) Save();
        }
    }

    // Kaldırılan oyunun manuel işaretleri silinir; yeniden eklenince eski işaretler dönmez.
    public static void Remove(Game g)
    {
        var key = Scanner.Key(g);
        lock (Gate) { if (key.Length > 0 && Data.Games.Remove(key)) Save(); }
    }
}
