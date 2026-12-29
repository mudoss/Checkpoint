using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace Checkpoint;

public static class Theme
{
    private static readonly (string Bg, string Panel, string Hover)[] Backs =
        { ("#18191E", "#212329", "#2F323C"), ("#000000", "#0D0D10", "#1D1D22"), ("#0C1220", "#141C2E", "#222E48") };
    private static readonly (string Color, string On)[] Accents =
        { ("#F2B84B", "#17130A"), ("#4FD08A", "#08180F"), ("#5B8CFF", "#FFFFFF"), ("#FF7A6B", "#1F0B08") };

    private static void ApplyCorners()
    {
        var res = System.Windows.Application.Current.Resources;
        res["R14_0_14_0"] = Corner(14, 0, 14, 0);
        res["R14_0_0_14"] = Corner(14, 0, 0, 14);
        res["R10"] = Corner(10, 10, 10, 10);
        res["R12"] = Corner(12, 12, 12, 12);
        res["R14"] = Corner(14, 14, 14, 14);
        res["R16"] = Corner(16, 16, 16, 16);
        res["R3"] = Corner(3, 3, 3, 3);
        res["R4"] = Corner(4, 4, 4, 4);
        res["R6"] = Corner(6, 6, 6, 6);
        res["R8"] = Corner(8, 8, 8, 8);
    }

    public static void Apply()
    {
        ApplyCorners();
        var s = Settings.Current;
        var back = Backs[Math.Clamp(s.Theme, 0, Backs.Length - 1)];
        Set("Bg", back.Bg); Set("Panel", back.Panel); Set("Hover", back.Hover);
        var accent = s.AccentMode <= 0 ? SystemAccent() : Accents[Math.Clamp(s.AccentMode - 1, 0, Accents.Length - 1)];
        Set("Accent", accent.Color); Set("OnAccent", accent.On);
        if (System.Windows.Application.Current?.MainWindow is MainWindow window) { window.ApplyScale(); window.ApplyCardSize(); window.ApplyWindowCorners(); }
    }

    // Windows 11 yumuşak, Windows 10 keskin köşeli.
    public static bool Rounded => Settings.Current.WindowStyleMode switch
    {
        1 => false,
        2 => true,
        _ => Environment.OSVersion.Version.Build >= 22000,
    };

    public static System.Windows.CornerRadius Corner(double tl, double tr, double br, double bl) =>
        Rounded ? new(tl, tr, br, bl) : new(0);

    // Windows vurgu rengi kayıt defterinde ABGR olarak durur; okunamazsa Windows mavisi kullanılır.
    private static (string Color, string On) SystemAccent()
    {
        var value = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
        int abgr = value is int v ? v : unchecked((int)0xFFD47800);
        int r = abgr & 0xFF, g = (abgr >> 8) & 0xFF, b = (abgr >> 16) & 0xFF;
        var light = 0.299 * r + 0.587 * g + 0.114 * b > 150;
        return ($"#{r:X2}{g:X2}{b:X2}", light ? "#111216" : "#FFFFFF");
    }

    private static void Set(string key, string color) => System.Windows.Application.Current.Resources[key] =
        new Media.SolidColorBrush((Media.Color)Media.ColorConverter.ConvertFromString(color));
}

// Uygulamadaki listeler için tek, kesintisiz ve güvenilir fare tekerleği kaydırması.
public static class SmoothScroll
{
    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint param, out uint value, uint ini);

    private const uint SpiWheelLines = 104;
    private const uint SpiWheelChars = 108;
    private const uint PageScroll = uint.MaxValue;
    private const double PixelsPerLine = 64d;
    // Yayın sertliği: büyüdükçe daha hızlı tepki, küçüldükçe daha uzun süzülme.
    private const double Stiffness = 24d;
    private const double StopDistance = 0.35d;
    private const double DefaultSpeed = 0.75d; // ana panodaki adım

    // Ayrıca bağlanmamış her ScrollViewer (açılır listeler, pencereler, sonradan eklenenler) aynı hareketi kullanır.
    public static void AttachEverywhere() => EventManager.RegisterClassHandler(typeof(ScrollViewer),
        UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnAnyMouseWheel));

    private static void OnAnyMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Satır satır kayanlar (metin kutusu, sanal listeler) kendi davranışında kalır.
        if (e.Delta == 0 || sender is not ScrollViewer viewer || IsLogicalScroll(viewer)) return;
        Scroll(viewer, viewer, e);
    }

    private sealed class ScrollState
    {
        public double Target;
        // Ekran pikseline yuvarlanan offset yerine kesirli konumu burada tutarız; yoksa sonda takılır.
        public double Position;
        public double Velocity;
        public bool Horizontal;
        public bool Running;
        public TimeSpan LastRender;
        public EventHandler? RenderingHandler;
    }

    private sealed class AttachmentOptions
    {
        public double SpeedMultiplier = 1d;
        // Doluysa her tekerlek tıkı tam bu kadar ilerler (Windows satır ayarından bağımsız).
        public double NotchPixels;
        // Animasyonsuz: tek çizimde yerine oturur, iz bırakmaz (Ayarlar).
        public bool Instant;
    }

    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();
    private static readonly ConditionalWeakTable<UIElement, AttachmentOptions> Attached = new();
    private static readonly PropertyInfo? ScrollInfoProperty = typeof(ScrollViewer).GetProperty(
        "ScrollInfo", BindingFlags.Instance | BindingFlags.NonPublic);

    public static void Attach(UIElement element, double speedMultiplier = DefaultSpeed)
    {
        speedMultiplier = Math.Clamp(speedMultiplier, 0.1d, 2d);
        if (Attached.TryGetValue(element, out var existing))
        {
            existing.SpeedMultiplier = speedMultiplier;
            return;
        }

        Attached.Add(element, new AttachmentOptions { SpeedMultiplier = speedMultiplier });

        // ListBox'larda öğe bazlı kaydırma kesirli animasyonu tutarsızlaştırır.
        // Pixel modu sanallaştırmayı korurken tüm listelerde aynı koordinat sistemini kullanır.
        if (element is ItemsControl items)
            VirtualizingPanel.SetScrollUnit(items, ScrollUnit.Pixel);

        // handledEventsToo: Bir satır/iç kontrol tekerlek olayını önceden işaretlese de
        // liste kaydırma hareketini kaçırmayalım.
        element.AddHandler(UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel), true);
    }

    public static void AttachFixed(UIElement element, double notchPixels)
    {
        Attach(element);
        if (Attached.TryGetValue(element, out var options)) options.NotchPixels = notchPixels;
    }

    public static void AttachInstant(UIElement element)
    {
        Attach(element, 0.5d);
        if (Attached.TryGetValue(element, out var options)) options.Instant = true;
    }

    public static void Cancel(UIElement element)
    {
        var viewer = element as ScrollViewer ?? FindScrollViewer(element);
        if (viewer != null && States.TryGetValue(viewer, out var state)) Stop(state);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        int count;
        try { count = VisualTreeHelper.GetChildrenCount(root); }
        catch (InvalidOperationException) { return null; }
        catch (ArgumentException) { return null; }

        for (var i = 0; i < count; i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }

    private static ScrollViewer? FindScrollViewerFromSource(object? source, UIElement attachedRoot)
    {
        var current = source as DependencyObject;
        while (current != null)
        {
            if (current is ScrollViewer viewer) return viewer;
            if (ReferenceEquals(current, attachedRoot)) break;
            current = GetParent(current);
        }

        // Routed event kaynağı bazen ContentElement olabilir veya görsel ağacından
        // kopuk bir elementten gelebilir. Bu durumda kontrolün kendi ScrollViewer'ına dön.
        return attachedRoot as ScrollViewer ?? FindScrollViewer(attachedRoot);
    }

    private static DependencyObject? GetParent(DependencyObject element)
    {
        try
        {
            if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
                return VisualTreeHelper.GetParent(element);
            if (element is FrameworkContentElement frameworkContent)
                return frameworkContent.Parent;
            if (element is ContentElement content)
                return ContentOperations.GetParent(content) ?? LogicalTreeHelper.GetParent(content);
            return LogicalTreeHelper.GetParent(element);
        }
        catch (InvalidOperationException) { return null; }
        catch (ArgumentException) { return null; }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not UIElement element || e.Delta == 0) return;
        var viewer = FindScrollViewerFromSource(e.OriginalSource, element);
        if (viewer != null) Scroll(element, viewer, e);
    }

    private static void Scroll(UIElement element, ScrollViewer viewer, MouseWheelEventArgs e)
    {
        var horizontal = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (horizontal && viewer.ScrollableWidth <= 0.5) horizontal = false;
        if (!horizontal && viewer.ScrollableHeight <= 0.5 && viewer.ScrollableWidth > 0.5)
            horizontal = true;

        var maximum = horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
        if (maximum <= 0.01) return;

        var state = States.GetValue(viewer, sv =>
        {
            var created = new ScrollState();
            sv.PreviewMouseDown += (_, _) => Stop(created);
            sv.PreviewKeyDown += (_, _) => Stop(created);
            return created;
        });

        var current = horizontal ? viewer.HorizontalOffset : viewer.VerticalOffset;
        if (!CanMoveInDirection(current, state, horizontal, maximum, e.Delta)) return;

        var settingAction = horizontal ? SpiWheelChars : SpiWheelLines;
        var setting = SystemParametersInfo(settingAction, 0, out var configured, 0)
            ? configured
            : horizontal ? 1u : 3u;
        if (setting == 0) return;

        var pageScroll = setting == PageScroll;
        var pixelItems = element is ItemsControl items &&
                         VirtualizingPanel.GetScrollUnit(items) == ScrollUnit.Pixel;
        var logical = !pageScroll && !pixelItems && IsLogicalScroll(viewer);
        var amountPerNotch = pageScroll
            ? Math.Max(1d, (horizontal ? viewer.ViewportWidth : viewer.ViewportHeight) * 0.88d)
            : logical ? setting : setting * PixelsPerLine;

        var notches = e.Delta / 120d;
        var speedMultiplier = Attached.TryGetValue(element, out var options) ? options.SpeedMultiplier : DefaultSpeed;
        var step = options is { NotchPixels: > 0 } ? options.NotchPixels : amountPerNotch * speedMultiplier;
        var requestedDelta = -notches * step;

        if (options is { Instant: true })
        {
            var dpi = VisualTreeHelper.GetDpi(viewer);
            var scale = horizontal ? dpi.DpiScaleX : dpi.DpiScaleY;
            // Tam ekran pikseline oturt: yazılar ve düğmeler titremez.
            SetOffset(viewer, horizontal, Math.Clamp(Math.Round((current + requestedDelta) * scale) / scale, 0d, maximum));
            // Aynı karede gelen sıradaki tık güncel konumdan devam etsin.
            viewer.UpdateLayout();
            e.Handled = true;
            return;
        }

        if (!state.Running || state.Horizontal != horizontal)
        {
            Stop(state);
            state.Target = current;
            state.Position = current;
            state.Horizontal = horizontal;
        }

        var target = Math.Clamp(state.Target + requestedDelta, 0d, maximum);
        if (Math.Abs(target - state.Target) < 0.001d) return;

        state.Target = target;
        if (!state.Running)
        {
            state.Running = true;
            state.LastRender = TimeSpan.Zero;
            EventHandler handler = (s, args) => OnRendering(viewer, state, ((RenderingEventArgs)args).RenderingTime);
            state.RenderingHandler = handler;
            CompositionTarget.Rendering += handler;
        }

        e.Handled = true;
    }

    private static bool CanMoveInDirection(double current, ScrollState state, bool horizontal, double maximum, int wheelDelta)
    {
        var position = state.Running && state.Horizontal == horizontal ? state.Target : current;
        // Yarım piksel eşiği küçük/high-resolution tekerlek darbelerini yutabiliyordu.
        return wheelDelta > 0 ? position > 0.01d : position < maximum - 0.01d;
    }

    private static bool IsLogicalScroll(ScrollViewer viewer)
    {
        if (!viewer.CanContentScroll || ScrollInfoProperty == null) return false;
        try
        {
            var info = ScrollInfoProperty.GetValue(viewer);
            return info is System.Windows.Controls.Primitives.IScrollInfo && info is not ScrollContentPresenter;
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void OnRendering(ScrollViewer viewer, ScrollState state, TimeSpan renderTime)
    {
        if (!state.Running || !viewer.IsLoaded)
        {
            Stop(state);
            return;
        }

        // WPF bu olayı aynı kare için birden çok kez tetikleyebilir; yinelenen çağrı hareketi düzensizleştirir.
        if (renderTime == state.LastRender) return;
        var elapsed = state.LastRender == TimeSpan.Zero ? 1d / 60d : (renderTime - state.LastRender).TotalSeconds;
        state.LastRender = renderTime;
        elapsed = Math.Clamp(elapsed, 0d, 0.05d);

        var maximum = state.Horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
        state.Target = Math.Clamp(state.Target, 0d, Math.Max(0d, maximum));
        // Kritik sönümlü yay: yeni tekerlek darbesinde hız sıçramaz, hareket nabız gibi kesilmez.
        var limit = Math.Max(0d, maximum);
        var offset = state.Position - state.Target;
        var impulse = (state.Velocity + Stiffness * offset) * elapsed;
        var decay = Math.Exp(-Stiffness * elapsed);
        state.Velocity = (state.Velocity - Stiffness * impulse) * decay;
        var next = state.Target + (offset + impulse) * decay;

        if (Math.Abs(state.Target - next) <= StopDistance && Math.Abs(state.Velocity) < 10d)
        {
            SetOffset(viewer, state.Horizontal, state.Target);
            Stop(state);
            return;
        }

        state.Position = Math.Clamp(next, 0d, limit);
        if (state.Position != next) state.Velocity = 0d; // uçlarda dur
        SetOffset(viewer, state.Horizontal, state.Position);
    }

    private static void SetOffset(ScrollViewer viewer, bool horizontal, double value)
    {
        if (horizontal) viewer.ScrollToHorizontalOffset(value);
        else viewer.ScrollToVerticalOffset(value);
    }

    private static void Stop(ScrollState state)
    {
        if (state.RenderingHandler != null)
        {
            CompositionTarget.Rendering -= state.RenderingHandler;
            state.RenderingHandler = null;
        }
        state.Running = false;
        state.Velocity = 0d;
    }
}

// Kullanıcının seçtiği kapak ve ses dosyalarını veri klasörüne kopyalar; yedekle birlikte taşınır.
public static class LocalAssets
{
    public static bool IsLocal(string path)
    {
        try
        {
            var root = Path.GetFullPath(Settings.Dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    public static string Cover(string source) => Copy(source, "covers");

    public static string Sound(string source) => Copy(source, "sounds");

    private static string Copy(string source, string folder)
    {
        try
        {
            if (!File.Exists(source) || IsLocal(source)) return source;
            var dir = Path.Combine(Settings.Dir, folder);
            Directory.CreateDirectory(dir);
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)))[..8].ToLowerInvariant();
            var ext = Path.GetExtension(source);
            var name = Path.GetFileNameWithoutExtension(source);
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            if (name.Length == 0) name = "file";
            if (name.Length > 60) name = name[..60];
            var target = Path.Combine(dir, $"{name}-{hash}{ext}");
            if (!File.Exists(target)) File.Copy(source, target);
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error($"Dosya kopyalanamadı: {Path.GetFileName(source)}", e);
            return source;
        }
    }
}

// Yedek: ayarlar, oyun listesi, başarım geçmişi, önbellek (ikonlar), özel kapak/sesler, emülatör ve resmi kayıtlar.
public static class Backup
{
    private static readonly string[] DataFiles = { "settings.json", "games.json", "manual.json", "history.json" };
    private static readonly string[] SaveNames = { "achievements.json", "achievements.ini", "achievements.cfg", "stats.bin", "user_stats.ini", "stats.ini" };
    private static readonly string[] SavePatterns = { "achievements.*", "stats.bin", "user_stats.ini", "stats.ini" };

    public static void Create(string target)
    {
        using var stream = new FileStream(target, FileMode.Create);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var name in DataFiles)
        {
            var file = Path.Combine(Settings.Dir, name);
            if (File.Exists(file)) zip.CreateEntryFromFile(file, name);
        }
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        // Önbellek (başarım listeleri, ikonlar), özel kapaklar ve özel sesler.
        foreach (var name in new[] { "cache", "covers", "sounds" })
        {
            var dir = Path.Combine(Settings.Dir, name);
            if (!Directory.Exists(dir)) continue;
            // Yazılmakta olan geçici dosyalar yedeğe alınmaz; kilitli oldukları için yedeği bozarlardı.
            foreach (var file in Directory.EnumerateFiles(dir, "*", options).Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)))
                zip.CreateEntryFromFile(file, $"{name}/{Path.GetRelativePath(dir, file).Replace('\\', '/')}");
        }
        // Emülatör kayıtları; klasör sırası da yedeğe yazılır ki sonradan klasör eklenmesi geri yüklemeyi bozmasın.
        var roots = Tracker.AllRoots;
        var saved = 0;
        // ZipArchiveMode.Create does not allow reading Entries/GetEntry.
        // Track generated save paths locally to avoid duplicate entries safely.
        var addedSaveEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (!Directory.Exists(root)) continue;
            foreach (var pattern in SavePatterns)
                foreach (var file in Directory.EnumerateFiles(root, pattern, options))
                {
                    var entry = $"saves/{i}/{Path.GetRelativePath(root, file).Replace('\\', '/')}";
                    if (addedSaveEntries.Add(entry)) { zip.CreateEntryFromFile(file, entry); saved++; }
                }
        }
        if (saved > 0)
        {
            var saveMap = zip.CreateEntry("saves.json");
            using var saveWriter = new StreamWriter(saveMap.Open());
            saveWriter.Write(JsonSerializer.Serialize(roots));
        }
    }

    // Bilinen klasörlere yazılır; oyun kayıtlarının üzerine yazılmaz.
    public static void Restore(string source)
    {
        using var zip = ZipFile.OpenRead(source);
        if (zip.GetEntry("games.json") == null && zip.GetEntry("settings.json") == null) throw new InvalidDataException();
        Directory.CreateDirectory(Settings.Dir);
        var appRoot = Path.GetFullPath(Settings.Dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        // Eski yedeklerde klasör listesi yoktu; numaralar o zamanki sabit sıraya göre çözülür.
        var saves = ReadList(zip, "saves.json") ?? Tracker.LegacyRoots.ToList();
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (entry.Name.Length == 0) continue;
            if (DataFiles.Contains(name))
            {
                entry.ExtractToFile(Path.Combine(Settings.Dir, name), true);
                continue;
            }
            if (name.StartsWith("cache/", StringComparison.Ordinal) || name.StartsWith("covers/", StringComparison.Ordinal) || name.StartsWith("sounds/", StringComparison.Ordinal))
            {
                var path = Path.GetFullPath(Path.Combine(Settings.Dir, name));
                if (!path.StartsWith(appRoot, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, true);
                continue;
            }
            var save = name.Split('/', 3);
            if (save.Length != 3 || save[0] != "saves" || !int.TryParse(save[1], out var root) || root < 0 || root >= saves.Count) continue;
            var from = saves[root];
            if (!Tracker.AllRoots.Any(r => Tracker.SamePath(r, from))) continue;
            var prefix = Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var target = Path.GetFullPath(Path.Combine(prefix, save[2]));
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !SaveNames.Contains(Path.GetFileName(target).ToLowerInvariant()) || File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target);
        }
    }

    private static List<string>? ReadList(ZipArchive zip, string fileName)
    {
        if (zip.GetEntry(fileName) is not { } map) return null;
        try
        {
            using var reader = new StreamReader(map.Open());
            return JsonSerializer.Deserialize<List<string>>(reader.ReadToEnd())?.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }
}

// Otomatik yedek: seçilen klasöre belirli aralıkla aynı adlı ZIP'i yazar, her seferinde üzerine yazar.
public static class AutoBackup
{
    private const string FileName = "Checkpoint-oto-yedek.zip";
    private static DispatcherTimer? _timer;
    private static bool _busy;
    private static DateTime _retryAfter;
    public static event Action? Changed;

    public static void Start()
    {
        Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        Check();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    public static void Check()
    {
        var s = Settings.Current;
        if (_busy || !s.AutoBackup) return;
        var folder = s.AutoBackupFolder.Trim();
        if (folder.Length == 0 || !Directory.Exists(folder)) return;
        var hours = Math.Clamp(s.AutoBackupHours, 1, 720);
        if (s.AutoBackupLast is DateTime last && DateTime.Now - last < TimeSpan.FromHours(hours)) return;
        if (DateTime.Now < _retryAfter) return;
        _busy = true;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, FileName);
                var temp = target + ".tmp";
                try { Backup.Create(temp); File.Move(temp, target, true); }
                catch
                {
                    try { File.Delete(temp); } catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { }
                    throw;
                }
                Log.Info($"Otomatik yedek alındı: {target}");
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    s.AutoBackupLast = DateTime.Now;
                    s.Save();
                    _busy = false;
                    Changed?.Invoke();
                });
            }
            catch (Exception e)
            {
                Log.Error("Otomatik yedek alınamadı", e);
                _retryAfter = DateTime.Now.AddMinutes(15);
                var app = System.Windows.Application.Current;
                if (app != null) app.Dispatcher.BeginInvoke(() => { _busy = false; });
                else _busy = false;
            }
        });
    }
}
