using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Checkpoint;

// Kayıt dosyalarını olay tabanlı izler; bekleme ve zamanlayıcı yoktur.
public sealed class Tracker
{
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string Public = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    // Eski sürümlerin sabit listesi: eski yedeklerdeki klasör numaraları bu sıraya göre çözülür.
    public static readonly string[] LegacyRoots =
    {
        Path.Combine(AppData, "Goldberg SteamEmu Saves"), Path.Combine(AppData, "GSE Saves"),
        Path.Combine(Public, "Steam", "CODEX"), Path.Combine(Public, "Steam", "RUNE"), Path.Combine(Public, "OnlineFix"),
        Path.Combine(AppData, "SmartSteamEmu"),
        Path.Combine(AppData, "Steam", "CODEX"), Path.Combine(AppData, "Steam", "RUNE"),
    };
    // Bilinen kayıt klasörleri; ilk sekizi LegacyRoots sırasındadır.
    public static readonly string[] DefaultRoots = LegacyRoots.Concat(new[]
    {
        Path.Combine(Public, "EMPRESS"), Path.Combine(AppData, "EMPRESS"),
        Path.Combine(Local, "anadius", "LSX emu", "achievement_watcher"),
    }).ToArray();
    // Klasör adı Steam AppID'si olmayan emülatör klasörleri.
    public static readonly string[] UplayRoots =
    {
        Path.Combine(AppData, "Goldberg UplayEmu Saves"), Path.Combine(AppData, "R1 UplayEmu Saves"),
    };
    public static readonly string[] EmulatorRoots =
    {
        Path.Combine(AppData, "NemirtingasGalaxyEmu"), Path.Combine(AppData, "NemirtingasEpicEmu"),
    };

    // Ayarlardaki kayıt klasörleri sekmesinde görünen tüm klasörler.
    public static string[] AllRoots => DefaultRoots.Concat(UplayRoots).Concat(EmulatorRoots).Concat(Settings.Current.ExtraSaves)
        .Where(r => r.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // Sessize alınmayan AppID klasörleri taranır, izlenir ve okunur.
    public static string[] Roots => DefaultRoots.Concat(Settings.Current.ExtraSaves)
        .Where(r => r.Trim().Length > 0 && !IsMuted(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static bool IsMuted(string root) => Settings.Current.MutedSaves.Any(m => SamePath(m, root));

    public static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return false; }
    }

    private readonly IReadOnlyCollection<Game> _games;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Dictionary<Game, (string Source, HashSet<string> Ids, Dictionary<string, double> Progress)> _known = new();

    public event Action<Game, List<string>>? Unlocked;
    public event Action<Game, List<string>>? Locked;
    public event Action<string>? Discovered;
    public event Action<Game, string, double, double>? Progressed;

    // İzleme sırasında ilk kez görülen oyun: mevcut açılanlar da bildirilir.
    public void AddNew(Game g)
    {
        _known[g] = (SourceOf(g), new HashSet<string>(), new());
        Restart();
    }

    public Tracker(IReadOnlyCollection<Game> games) { _games = games; Restart(); }

    public void Restart()
    {
        _watchers.ForEach(w => w.Dispose());
        _watchers.Clear();
        foreach (var g in _games)
        {
            Check(g);
        }
        foreach (var dir in Roots.Concat(_games.Select(g => g.SavePath)).Distinct().Where(Directory.Exists))
            AddWatcher(dir, w =>
            {
                w.IncludeSubdirectories = true;
                w.Filters.Add("achievements.*");
                w.Filters.Add("user_stats.ini");
                w.Filters.Add("stats.bin");
                w.Filters.Add("stats.ini");
                w.Changed += OnFile;
                w.Created += OnFile;
                w.Renamed += OnFile;
            });
        WatchNewGames();
        WatchMissingRoots();
        WatchGameFolders();
        foreach (var dir in _games.Select(g => Path.GetDirectoryName(g.SaveFile)).Distinct())
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            AddWatcher(dir, w =>
            {
                w.Filters.Add("*.spool");
                w.Filters.Add(Ea.LogName);
                w.Filters.Add("gameplay.db*"); // SQLite değişiklikleri -wal dosyasına da yazar
                FileSystemEventHandler changed = (_, e) => _ui.BeginInvoke(() =>
                    Handle(e.FullPath.EndsWith("-wal") || e.FullPath.EndsWith("-journal") ? e.FullPath[..e.FullPath.LastIndexOf('-')] : e.FullPath));
                w.Changed += changed;
                w.Created += changed;
                w.Renamed += (s, e) => changed(s, e);
            });
        }
    }

    // İzleyici kurar; erişilemeyen ya da aniden kalkan klasör taramayı ve izlemeyi bozmaz.
    private void AddWatcher(string dir, Action<FileSystemWatcher> setup)
    {
        FileSystemWatcher? w = null;
        try
        {
            w = new FileSystemWatcher(dir);
            setup(w);
            w.EnableRaisingEvents = true;
            _watchers.Add(w);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            w?.Dispose();
            Log.Error($"Klasör izlenemedi: {dir}", e);
        }
    }

    // Yeni AppID klasörü açılır açılmaz oyun tanınır; liste ilk başarımdan önce hazırlanır.
    private void WatchNewGames()
    {
        foreach (var root in Roots.Where(Directory.Exists))
            AddWatcher(root, w =>
            {
                w.NotifyFilter = NotifyFilters.DirectoryName;
                w.Created += (_, e) => _ui.BeginInvoke(() => DiscoverFolder(root, e.FullPath));
                w.Renamed += (_, e) => _ui.BeginInvoke(() => DiscoverFolder(root, e.FullPath));
            });
    }

    private void DiscoverFolder(string root, string folder)
    {
        if (Scanner.AppIdFromPath(root, folder) is string id && _games.All(g => g.AppId != id)) Discovered?.Invoke(id);
    }

    private static readonly HashSet<string> TenokeFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _searched = new(StringComparer.OrdinalIgnoreCase);

    private static string? GameDir(Game g) => Path.GetDirectoryName(g.ExePath) is string d && d.Length > 3 ? d : null;

    // Tenoke kaydı oyun klasöründedir: bir kez aranır, sonrasını izleyici bildirir.
    private void WatchGameFolders()
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        var scan = new List<string>();
        foreach (var g in _games)
        {
            if (GameDir(g) is not string dir || !Directory.Exists(dir)) continue;
            if (_searched.Add(dir)) scan.Add(dir);
            AddWatcher(dir, w =>
            {
                w.Filter = "user_stats.ini";
                w.IncludeSubdirectories = true;
                FileSystemEventHandler found = (_, e) => _ui.BeginInvoke(() => { lock (TenokeFiles) TenokeFiles.Add(e.FullPath); Handle(e.FullPath); });
                w.Changed += found;
                w.Created += found;
                w.Renamed += (s, e) => found(s, e);
            });
        }
        if (scan.Count == 0) return;
        // Derin klasör araması ilk kez arka planda yapılır: açılışta arayüz donmaz.
        Task.Run(() =>
        {
            var withSaves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in scan)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "user_stats.ini", options))
                    {
                        lock (TenokeFiles) TenokeFiles.Add(file);
                        withSaves.Add(dir);
                    }
                }
                // Kalkan ya da erişilemeyen oyun klasörü taramayı bozmaz.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            // Bulunan dosyalardaki açılmış başarımlar sessizce bilinir yapılır; bildirim üretmez.
            _ui.BeginInvoke(() =>
            {
                foreach (var g in _games)
                    if (GameDir(g) is string dir && withSaves.Contains(dir)) { _silent.Add(g); Check(g); }
            });
        });
    }

    // Henüz olmayan kayıt klasörü için var olan en yakın üst klasör izlenir.
    private void WatchMissingRoots()
    {
        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Roots.Where(r => Path.IsPathRooted(r) && !Directory.Exists(r)))
        {
            var dir = Path.GetDirectoryName(root);
            while (dir != null && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
            if (dir != null) parents.Add(dir);
        }
        foreach (var parent in parents)
            AddWatcher(parent, w =>
            {
                w.NotifyFilter = NotifyFilters.DirectoryName;
                w.Created += (_, e) =>
                {
                    if (Roots.Any(r => (r + Path.DirectorySeparatorChar).StartsWith(e.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                        _ui.BeginInvoke(() => OnRootCreated(e.FullPath));
                };
            });
    }

    private void OnRootCreated(string created)
    {
        Restart();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var root in Roots.Where(r => r.StartsWith(created, StringComparison.OrdinalIgnoreCase) && Directory.Exists(r)))
        {
            foreach (var folder in Directory.GetDirectories(root)) DiscoverFolder(root, folder);
            foreach (var file in Directory.EnumerateFiles(root, "achievements.*", options)) Handle(file);
        }
    }

    private void OnFile(object sender, FileSystemEventArgs e) => _ui.BeginInvoke(() => Handle(e.FullPath));

    private void Handle(string path)
    {
        var matched = _games.Where(g => Files(g).Contains(path, StringComparer.OrdinalIgnoreCase)).ToList();
        matched.ForEach(Check);
        if (matched.Count > 0) return;
        var root = Roots.FirstOrDefault(r => path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (root != null && Scanner.AppIdFromPath(root, path) is string id && _games.All(g => g.AppId != id)) Discovered?.Invoke(id);
    }

    // Sunucu kaynaklı oyunlar: ilk eşitleme sessizdir, sonrakiler bildirilir.
    public void Silence(Game g) { if (g == _current) _stale = true; if (_known.TryGetValue(g, out var k)) k.Ids.UnionWith(Read(g).Keys); }

    // Bildirimi susturmak için kimliği bilinenlerden çıkarır.
    public void Forget(Game g, string id) { if (g == _current) _stale = true; if (_known.TryGetValue(g, out var k)) k.Ids.Remove(id); }

    // Kayıt okuma arka planda, sırayla yapılır: açılışta ve pencere öne gelince arayüz donmaz.
    private readonly Queue<Game> _queue = new();
    private readonly HashSet<Game> _pending = new();
    private readonly HashSet<Game> _silent = new(); // ilk okuması bildirim üretmeyecekler
    private Game? _current;
    private bool _stale, _reading;

    public void Check(Game g)
    {
        if (_pending.Add(g)) _queue.Enqueue(g);
        if (!_reading) _ = Drain();
    }

    private static string SourceOf(Game g) => g.AppId + "|" + g.SavePath + "|" + g.SaveFile;

    private async Task Drain()
    {
        _reading = true;
        try
        {
            while (_queue.TryDequeue(out var g))
            {
                _pending.Remove(g);
                if (!_games.Contains(g)) continue;
                try
                {
                    var source = SourceOf(g);
                    _current = g;
                    _stale = false;
                    var (earned, ok, progress) = await Task.Run(() =>
                    {
                        var e = Read(g, out var complete);
                        return (e, complete, ReadProgress(g));
                    });
                    _current = null;
                    // Okurken elle işaretleme yapıldıysa sonuç eskidir; yeniden okunur.
                    if (_stale) Check(g);
                    else if (_games.Contains(g)) Apply(g, source, earned, ok, progress);
                }
                catch (Exception e) { Log.Error($"Kayıt denetlenemedi: {g.Name}", e); }
            }
        }
        finally { _reading = false; _current = null; }
    }

    private void Apply(Game g, string source, Dictionary<string, bool> earned, bool ok, Dictionary<string, (double Value, double Max)> progress)
    {
        var silent = _silent.Remove(g);
        if (!_known.TryGetValue(g, out var k) || k.Source != source)
        {
            _known[g] = (source, earned.Keys.ToHashSet(), progress.ToDictionary(p => p.Key, p => p.Value.Value));
            return;
        }
        if (silent)
        {
            // Sessiz eşitleme: dosyadaki durum aynen alınır, bildirim üretilmez.
            var dropped = ok ? k.Ids.Where(id => !earned.ContainsKey(id)).ToList() : new List<string>();
            if (ok) k.Ids.IntersectWith(earned.Keys);
            k.Ids.UnionWith(earned.Keys);
            if (dropped.Count > 0) Locked?.Invoke(g, dropped);
            return;
        }
        // Okuma tamamsa false yapılan başarımlar bilinenlerden çıkar; tekrar true olunca yeniden bildirilir.
        if (ok)
        {
            var removed = k.Ids.Where(id => !earned.ContainsKey(id)).ToList();
            k.Ids.IntersectWith(earned.Keys);
            if (removed.Count > 0) Locked?.Invoke(g, removed);
        }
        var added = earned.Keys.Where(k.Ids.Add).ToList();
        if (added.Count > 0) Unlocked?.Invoke(g, added);
        foreach (var (id, p) in progress)
        {
            var old = k.Progress.GetValueOrDefault(id);
            k.Progress[id] = p.Value;
            if (p.Value > old && p.Value < p.Max && !k.Ids.Contains(id)) Progressed?.Invoke(g, id, p.Value, p.Max);
        }
    }

    private static IEnumerable<string> Files(Game g)
    {
        var dirs = new List<string>();
        if (uint.TryParse(g.AppId, out _)) dirs.AddRange(Roots.Select(r => Path.Combine(r, g.AppId)));
        if (g.SaveFile.Length > 0) return new[] { g.SaveFile };
        if (g.SavePath.Length > 0) dirs.Add(g.SavePath);
        var names = new[] { "achievements.json", "achievements.ini", "achievements.cfg", "stats.bin", "user_stats.ini", "stats.ini",
            Path.Combine("Stats", "achievements.ini"), Path.Combine("SteamData", "user_stats.ini"),
            Path.Combine("UniverseLANData", "Achievements.ini") };
        var files = dirs.SelectMany(d => names.Select(n => Path.Combine(d, n)));
        if (GameDir(g) is not string game) return files;
        // Tenoke listesi panel arka planda okurken de değişebilir: kopya üzerinden gezilir.
        List<string> tenoke;
        lock (TenokeFiles) tenoke = TenokeFiles.ToList();
        return files.Concat(tenoke.Where(f => f.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    // Açılmış başarımların kimlikleri.
    public static Dictionary<string, bool> Read(Game g) => Read(g, out _);

    // ok: tüm dosyalar hatasız okundu. Yarım ya da kilitli dosyada false olur.
    private static Dictionary<string, bool> Read(Game g, out bool ok)
    {
        ok = true;
        // İzlenen kayıt dosyası hatasız okunduysa açık/kilitli durumun tek kaynağı odur.
        var fromSave = false;
        var earned = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (g.EaSet.Length > 0)
        {
            // Günlük ya da önbellek okunamazsa ok=false olur; bilinenler silinmez.
            var eaItems = Ea.Items(g, out var eaOk);
            foreach (var item in eaItems.Where(i => i.Earned)) earned[item.Id] = true;
            if (!eaOk) ok = false;
            fromSave = ok && eaItems.Count > 0;
        }
        else
        {
            // Resmi kayıt dosyası geçici olarak yoksa (güncelleme, kilit) bilinenler korunur.
            if (g.SaveFile.Length > 0 && !File.Exists(g.SaveFile)) ok = false;
            var files = Files(g).Where(File.Exists).ToList();
            fromSave = ok && files.Count > 0;
            foreach (var file in files)
            {
                try
                {
                    if (Official.IsGog(file))
                    {
                        var gogIds = Official.GogUnlocked(file, out var gogOk);
                        foreach (var id in gogIds) earned[id] = true;
                        if (!gogOk) ok = false; // veritabanı açılamadı ya da meşgul: temizlik yapılmaz
                        continue;
                    }
                    using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    var name = Path.GetFileName(file).ToLowerInvariant();
                    if (Official.IsUbisoft(file))
                    {
                        using var raw = new MemoryStream();
                        reader.BaseStream.CopyTo(raw);
                        var ids = Official.Spool(raw.ToArray(), out var complete);
                        if (!complete) ok = false; // yarım yazılmış spool: temizlik yapılmaz
                        foreach (var id in ids) earned[id] = true;
                        continue;
                    }
                    if (name == "stats.bin")
                    {
                        using var bytes = new MemoryStream();
                        reader.BaseStream.CopyTo(bytes);
                        foreach (var id in Formats.StatsBin(bytes.ToArray())) earned[id] = true;
                        continue;
                    }
                    var text = reader.ReadToEnd();
                    if (name.EndsWith(".json")) ReadJson(text, earned);
                    else if (name.EndsWith(".cfg")) foreach (var id in Formats.UplayCfg(text)) earned[id] = true;
                    else if (name == "user_stats.ini") foreach (var id in Formats.Tenoke(text)) earned[id] = true;
                    else ReadIni(text, earned);
                }
                // Yarım yazılmış dosya bir sonraki değişiklik olayında yeniden okunur.
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { ok = false; Log.Error($"Kayıt okunamadı: {Path.GetFileName(file)}", e); }
            }
        }
        // Checkpoint'nın kendi belleği: kayıt dosyası silinse bile açılan başarımlar hatırlanır.
        var fileTimes = FileTimes(g);
        History.Record(g, earned.Keys.ToList(), fileTimes);
        // Dosyalardan biri yarım ya da kilitli okunduysa geçmiş silinmez, bilinenler korunur.
        if (fromSave && ok)
        {
            // Kayıt dosyası okunabildiyse dosya önceliklidir: false yapılan başarım kilitli kalır.
            var stale = History.For(g).Keys.Where(id => !earned.ContainsKey(id)).ToList();
            if (stale.Count > 0) History.Forget(g, stale);
        }
        else foreach (var id in History.For(g).Keys) earned[id] = true;
        // Elle işaretlenen başarımlar en son uygulanır.
        foreach (var (id, state) in Manual.For(g))
            if (state.Unlocked) earned[id] = true;
            // SmartSteamEmu kaydı kimlik yerine CRC32 yazar; kilidi kaldırırken iki biçim de silinir.
            else { earned.Remove(id); earned.Remove("crc:" + Formats.Crc32(id).ToString("x8")); }
        return earned;
    }

    private static string ReadText(string file)
    {
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    // Goldberg / GSE biçimi: {"ID": {"earned": false, "progress": 3, "max_progress": 10}}
    public static Dictionary<string, (double Value, double Max)> ReadProgress(Game g)
    {
        var result = new Dictionary<string, (double, double)>();
        if (g.EaSet.Length > 0)
            foreach (var i in Ea.Items(g).Where(i => !i.Earned && i.Total > 1)) result[i.Id] = (i.Progress, i.Total);
        foreach (var file in Files(g).Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(f)))
        {
            try
            {
                using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                using var doc = JsonDocument.Parse(reader.ReadToEnd());
                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                foreach (var a in doc.RootElement.EnumerateObject())
                    if (a.Value.ValueKind == JsonValueKind.Object && !IsEarned(a.Value)
                        && Number(a.Value, "progress") is double value && Number(a.Value, "max_progress") is double max && max > 0)
                        result[a.Name] = (value, max);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Error($"İlerleme okunamadı: {Path.GetFileName(file)}", e); }
        }
        // Tenoke ve Online-Fix sayaçları.
        foreach (var file in Files(g).Where(f => Path.GetFileName(f).Equals("user_stats.ini", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(f).Equals("stats.ini", StringComparison.OrdinalIgnoreCase)).Where(File.Exists))
        {
            try
            {
                var text = ReadText(file);
                var found = Path.GetFileName(file).Equals("user_stats.ini", StringComparison.OrdinalIgnoreCase)
                    ? Formats.TenokeProgress(text) : Formats.StatsIni(text);
                foreach (var (id, value, max) in found) result[id] = (value, max);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error($"İlerleme okunamadı: {Path.GetFileName(file)}", e); }
        }
        return result;
    }

    private static double? Number(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    // Yalnızca kayıt dosyalarındaki açılma zamanları: Goldberg/GSE earned_time, CODEX UnlockTime, resmi Steam AchievementTimes.
    private static Dictionary<string, DateTime> FileTimes(Game g)
    {
        var times = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files(g).Where(f => (f.EndsWith(".json") || f.EndsWith(".ini")) && File.Exists(f)))
        {
            try
            {
                var text = ReadText(file); // emülatör dosyayı açık tutarken de okunur
                if (file.EndsWith(".json"))
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                    foreach (var p in doc.RootElement.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.Object && Number(p.Value, "earned_time") is double t && t > 0) times[p.Name] = (long)t;
                }
                else
                    foreach (System.Text.RegularExpressions.Match section in System.Text.RegularExpressions.Regex.Matches(text, @"^\[([^\]\r\n]+)\][^\[]*?^UnlockTime=(\d+)", System.Text.RegularExpressions.RegexOptions.Multiline))
                        if (long.TryParse(section.Groups[2].Value, out var t) && t > 0) times[section.Groups[1].Value] = t;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Error($"Açılma zamanı okunamadı: {Path.GetFileName(file)}", e); }
        }
        return times.Where(p => p.Value < 4_000_000_000)
            .ToDictionary(p => p.Key, p => DateTimeOffset.FromUnixTimeSeconds(p.Value).LocalDateTime, StringComparer.OrdinalIgnoreCase);
    }

    // Açılma zamanları: kayıt dosyaları, Checkpoint geçmişi ve manuel işaretler.
    public static Dictionary<string, DateTime> Times(Game g)
    {
        var result = FileTimes(g);
        foreach (var (id, time) in History.For(g))
            if (time is DateTime t && !result.ContainsKey(id)) result[id] = t;
        foreach (var (id, state) in Manual.For(g))
            if (state.Unlocked)
                result[id] = state.Time ?? (result.TryGetValue(id, out var existing) ? existing : DateTime.Now);
        return result;
    }

    // Liste ile açılanları birleştirir; listede olmayan kimlikler ham adıyla eklenir.
    public static List<Achievement> Merge(List<Achievement> schema, Game g)
    {
        var earned = Read(g);
        var times = Times(g);
        foreach (var a in schema) { a.Unlocked = earned.Keys.Any(a.Is); a.Time = times.TryGetValue(a.Id, out var t) ? t : null; }
        return schema.Concat(earned.Keys.Where(id => !schema.Any(a => a.Is(id)))
            .Select(id => new Achievement { Id = id, Name = id, Unlocked = true, Time = times.TryGetValue(id, out var time) ? time : null }))
            .OrderByDescending(a => a.Unlocked).ToList();
    }

    private static bool Truthy(string v) => v.Trim().ToLowerInvariant() is "1" or "true";

    private static bool IsEarned(JsonElement o) => o.ValueKind == JsonValueKind.Object && o.EnumerateObject().Any(p =>
        (p.Name.ToLowerInvariant() is "earned" or "achieved" or "unlocked" && Truthy(p.Value.ToString()))
        || (p.Name.ToLowerInvariant() == "unlocktime" && p.Value.ToString() is not ("" or "0")));

    private static void ReadJson(string text, Dictionary<string, bool> earned)
    {
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in doc.RootElement.EnumerateObject())
                if (IsEarned(p.Value)) earned[p.Name] = true;
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var a in doc.RootElement.EnumerateArray())
                if (IsEarned(a))
                    foreach (var key in new[] { "AchievementId", "name", "id" })
                        if (a.TryGetProperty(key, out var id)) { earned[id.ToString()] = true; break; }
    }

    private static void ReadIni(string text, Dictionary<string, bool> earned)
    {
        var section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
            var parts = line.Split('=', 2);
            if (parts.Length == 2 && section.Length > 0
                && parts[0].Trim().ToLowerInvariant() is "achieved" or "earned" or "unlocked" && Truthy(parts[1]))
                earned[section] = true;
        }
    }
}
