using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Checkpoint;

// Windows ile gelen SQLite (winsqlite3) üzerinden salt okunur sorgu.
public static class Sqlite
{
    private const string Lib = "winsqlite3";
    [DllImport(Lib)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib)] private static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib)] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib)] private static extern IntPtr sqlite3_column_text(IntPtr stmt, int column);

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    // Veritabanı açılamazsa ya da meşgulse boş liste döner; sonraki değişiklikte yeniden okunur.
    public static List<string[]> Query(string file, string sql, int columns) => Query(file, sql, columns, out _);

    // ok: sorgu baştan sona hatasız çalıştı. Açılamayan ya da meşgul veritabanında false olur.
    public static List<string[]> Query(string file, string sql, int columns, out bool ok)
    {
        ok = false;
        var rows = new List<string[]>();
        if (!File.Exists(file)) return rows;
        var db = IntPtr.Zero;
        var stmt = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Utf8(file), out db, 1, IntPtr.Zero) != 0) return rows;
            if (sqlite3_prepare_v2(db, Utf8(sql), -1, out stmt, IntPtr.Zero) != 0) return rows;
            int rc;
            while ((rc = sqlite3_step(stmt)) == 100)
                rows.Add(Enumerable.Range(0, columns).Select(i => Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, i)) ?? "").ToArray());
            ok = rc == 101; // SQLITE_DONE: tüm satırlar okundu
            return rows;
        }
        catch (DllNotFoundException) { return rows; }
        finally
        {
            if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }
}

public static class Official
{
    public static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static bool IsGog(string file) => Path.GetFileName(file).Equals("gameplay.db", StringComparison.OrdinalIgnoreCase);
    public static bool IsUbisoft(string file) => file.EndsWith(".spool", StringComparison.OrdinalIgnoreCase);

    // Spool protobuf: alan 1 = kayıt { 1: başarım no, 2: açılma zamanı }
    // complete: dosya baştan sona eksiksiz ayrıştı. Yarım ya da bozuk veride false olur.
    public static List<string> Spool(byte[] data, out bool complete)
    {
        complete = true;
        var ids = new List<string>();
        var pos = 0;
        while (pos < data.Length)
        {
            if (Varint(data, ref pos) is not ulong tag) { complete = false; break; }
            if ((tag & 7) == 0) { if (Varint(data, ref pos) == null) { complete = false; break; } continue; }
            if ((tag & 7) != 2 || Varint(data, ref pos) is not ulong length || length > (ulong)(data.Length - pos)) { complete = false; break; }
            var end = pos + (int)length;
            if (tag >> 3 == 1)
            {
                ulong id = 0, time = 0;
                while (pos < end && Varint(data, ref pos) is ulong inner && (inner & 7) == 0 && Varint(data, ref pos) is ulong value)
                {
                    if (inner >> 3 == 1) id = value;
                    if (inner >> 3 == 2) time = value;
                }
                if (pos != end) { complete = false; break; }
                if (id > 0 && time > 0) ids.Add(id.ToString());
            }
            pos = end;
        }
        return ids;
    }

    private static ulong? Varint(byte[] data, ref int pos)
    {
        ulong result = 0;
        for (var shift = 0; shift < 64 && pos < data.Length; shift += 7)
        {
            var b = data[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return result;
        }
        return null;
    }

    public static List<string> GogUnlocked(string db, out bool ok) =>
        Sqlite.Query(db, "SELECT key FROM achievement WHERE unlock_time IS NOT NULL AND unlock_time NOT IN ('', '0')", 1, out ok).Select(r => r[0]).ToList();

    public static List<Achievement> GogSchema(string db) =>
        Sqlite.Query(db, "SELECT key, name, description, image_url_unlocked, rarity FROM achievement", 5).Select(r => new Achievement
        {
            Id = r[0], Name = r[1], Description = r[2], Icon = r[3].Length > 0 ? r[3] : null,
            Percent = double.TryParse(r[4], System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null,
        }).ToList();

    // Ubisoft tanımları: <dil>_loc.txt (no, ad, açıklama; sekmeyle) ve <no>.png
    public static List<Achievement> UbisoftSchema(string spool, string lang, string? root = null)
    {
        root ??= Path.Combine(ProgramData, "Ubisoft", "Ubisoft Game Launcher", "cache", "achievements");
        var id = Path.GetFileNameWithoutExtension(spool);
        var list = new List<Achievement>();
        var archive = new[] { Path.Combine(root, id), Path.Combine(root, id + ".zip") }.FirstOrDefault(File.Exists);
        if (archive == null) return list;
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            ZipArchiveEntry? Find(string prefix) => zip.Entries.FirstOrDefault(e => e.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith("_loc.txt", StringComparison.OrdinalIgnoreCase));
            var entry = Find(lang + "-") ?? Find(lang + "_") ?? Find("en-") ?? Find("en_");
            if (entry == null) return list;
            var icons = Path.Combine(Settings.Dir, "cache", "ubisoft", id);
            Directory.CreateDirectory(icons);
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            while (reader.ReadLine() is string line)
            {
                var parts = line.Split('\t', 3);
                if (parts.Length < 3 || !ulong.TryParse(parts[0].Trim(), out var number)) continue;
                var icon = Path.Combine(icons, number + ".png");
                // Tek simge yazılamazsa (aynı anda çıkarılıyor, kilitli) listenin kalanı yine okunur.
                if (!File.Exists(icon))
                    try { zip.GetEntry(number + ".png")?.ExtractToFile(icon); }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
                list.Add(new Achievement { Id = number.ToString(), Name = parts[1].Trim(), Description = parts[2].Trim(), Icon = File.Exists(icon) ? icon : null });
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return list;
    }

    public static List<Game> Find(string? local = null)
    {
        local ??= Local;
        var games = new List<Game>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var spool = Path.Combine(local, "Ubisoft Game Launcher", "spool");
        if (Directory.Exists(spool))
            games.AddRange(Directory.EnumerateFiles(spool, "*.spool", options)
                .Select(f => new Game { SaveFile = f, Name = "Ubisoft " + Path.GetFileNameWithoutExtension(f) }));

        var apps = Path.Combine(local, "GOG.com", "Galaxy", "Applications");
        var storage = Path.Combine(ProgramData, "GOG.com", "Galaxy", "storage", "galaxy-2.0.db");
        if (Directory.Exists(apps))
            foreach (var file in Directory.EnumerateFiles(apps, "gameplay.db", options))
            {
                var client = Path.GetRelativePath(apps, file).Split(Path.DirectorySeparatorChar)[0];
                if (!ulong.TryParse(client, out _)) continue;
                var title = Sqlite.Query(storage, "SELECT l.title FROM ProductAuthorizations pa JOIN LimitedDetails l ON l.productId = pa.productId " +
                    $"WHERE pa.clientId = '{client}' AND l.title <> '' LIMIT 1", 1).FirstOrDefault()?[0];
                games.Add(new Game { SaveFile = file, Name = title ?? "GOG " + client });
            }
        var log = Path.Combine(local, "Electronic Arts", "EA Desktop", "Logs", Ea.LogName);
        games.AddRange(Ea.Read(log).Values.Where(s => s.Items.Count > 0)
            .Select(s => new Game { SaveFile = log, EaSet = s.Set, ExePath = s.Exe, Name = s.Game.Length > 0 ? s.Game : "EA " + s.Set }));
        return games;
    }
}
