using System.IO;
using Microsoft.Win32;
using Controls = System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace Checkpoint;

public sealed class Tray : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private readonly Forms.NotifyIcon _icon = new() { Icon = TrayIcon(), Text = "Checkpoint", Visible = true };
    // Tepsi için .ico içinden ekran ölçeğine uygun boyutu seç (32px'i küçültmek bulanıklaştırır).
    private static System.Drawing.Icon TrayIcon()
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Tray.ico")).Stream;
        return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
    private static Forms.NotifyIcon? _instance;
    private static Action? _balloonClick;

    // Windows bildirim alanındaki balon bildirimi.
    public static void ShowBalloon(string title, string text, Action? click, int ms = 5000)
    {
        _balloonClick = click;
        _instance?.ShowBalloonTip(Math.Clamp(ms, 1000, 60000), title, text, Forms.ToolTipIcon.Info);
    }

    private readonly Func<IEnumerable<Game>> _games;
    private readonly Action<Game> _play;
    private readonly Action _settings;

    public Tray(Action open, Action exit, Func<IEnumerable<Game>> games, Action<Game> play, Action settings)
    {
        _games = games; _play = play; _settings = settings;
        _instance = _icon;
        _icon.BalloonTipClicked += (_, _) => { var click = _balloonClick; _balloonClick = null; click?.Invoke(); };
        // Sağ tıkta uygulamanın kendi menü stili açılır (hover ve ayraçlar kenardan kenara).
        _icon.MouseUp += (_, e) => { if (e.Button == Forms.MouseButtons.Right) ShowMenu(exit); };
        _icon.DoubleClick += (_, _) => open();
    }

    private void ShowMenu(Action exit)
    {
        var app = System.Windows.Application.Current;
        var menu = new Controls.ContextMenu
        {
            Style = (System.Windows.Style)app.FindResource("CardMenu"),
            Placement = Controls.Primitives.PlacementMode.MousePoint,
        };
        void Add(object header, Action click, bool last = false)
        {
            var item = new Controls.MenuItem { Header = header, Style = (System.Windows.Style)app.FindResource("CardItem"), Tag = last ? "Last" : null };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        foreach (var g in _games().ToList()) Add(GameHeader(g), () => _play(g));
        Add(L.I["Settings"], _settings);
        Add(L.I["Exit"], exit, last: true);
        menu.IsOpen = true;
        // Öne alınmazsa menü dışına tıklayınca kapanmaz.
        if (System.Windows.PresentationSource.FromVisual(menu) is System.Windows.Interop.HwndSource source)
            SetForegroundWindow(source.Handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);

    private static object GameHeader(Game g)
    {
        var row = new Controls.StackPanel { Orientation = Controls.Orientation.Horizontal };
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(g.ExePath);
            if (icon != null)
                row.Children.Add(new Controls.Image
                {
                    Width = 20, Height = 20, Margin = new System.Windows.Thickness(0, 0, 9, 0),
                    Source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle,
                        System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()),
                });
        }
        // Simge alınamazsa oyun simgesiz görünür.
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception) { }
        row.Children.Add(new Controls.TextBlock { Text = g.Name, VerticalAlignment = System.Windows.VerticalAlignment.Center });
        return row;
    }

    public static bool AutoStart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return (k?.GetValue("Checkpoint") ?? k?.GetValue("Kupa")) != null && !DisabledByWindows();
        }
        set
        {
            if (value)
            {
                RegisterAutoStart();
                // Görev Yöneticisi'nden kapatıldıysa o engel de kaldırılır.
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                approved?.DeleteValue("Checkpoint", false);
            }
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                k.DeleteValue("Checkpoint", false);
                k.DeleteValue("Kupa", false);
            }
        }
    }

    private static string StartCommand => $"\"{Environment.ProcessPath}\" --tray";

    public static void RegisterAutoStart()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue("Checkpoint", StartCommand);
        k.DeleteValue("Kupa", false);
    }

    // Kayıt exe'nin tam yolunu tutar. Program taşınır, yeni klasörde derlenir ya da kurulum yapılırsa
    // eski yol kalır; bu yüzden her açılışta çalışan exe'ye güncellenir.
    public static void RepairAutoStart()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            var current = k?.GetValue("Checkpoint") as string;
            if (current == null && k?.GetValue("Kupa") == null) return; // başlangıçta açma kapalı
            if (string.Equals(current, StartCommand, StringComparison.OrdinalIgnoreCase)) return;
            RegisterAutoStart();
            Log.Info($"Başlangıç kaydı güncellendi: {current} -> {StartCommand}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("Başlangıç kaydı güncellenemedi", e);
        }
    }

    // Görev Yöneticisi'nde kapatılan girdi Run anahtarında kalır ama başlatılmaz (ilk bayt tek sayıdır).
    private static bool DisabledByWindows()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return k?.GetValue("Checkpoint") is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    public void Dispose() { _instance = null; _icon.Visible = false; _icon.Dispose(); }
}
