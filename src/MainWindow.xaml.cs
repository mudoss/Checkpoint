using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Checkpoint;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private readonly Settings _settings = Settings.Current;
    private double _scale = 1;
    private bool _maximized; // simge durumuna küçültülse de büyütülmüş hali hatırlanır

    public MainWindow()
    {
        L.I.Lang = _settings.Language;
        InitializeComponent();
        ApplyScale();
        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaxButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();
        // Özel başlık çubuğunda büyütülen pencere ekran dışına taşar; kenar payı eklenir.
        StateChanged += (_, _) =>
        {
            FitMaximized();
            if (WindowState != WindowState.Minimized) _maximized = WindowState == WindowState.Maximized;
        };
        RestoreSize();
        TabGames.Checked += (_, _) => Show(false);
        TabSettings.Checked += (_, _) => Show(true);
        SettingsPage.HotKeyChanged += RegisterHotKey;
        SettingsPage.PadChanged += UpdatePad;
        LibraryPage.ScanStateChanged += SettingsPage.SetScanning;
        RegisterHotKey(); // pencere gizli başlasa da çalışır
        StartGamepad();
    }

    public static double ScaleFactor(int index) => new[] { 0.75, 1.0, 1.1, 1.25, 1.5 }[Math.Clamp(index, 0, 4)];

    // Tüm arayüzü ölçekler; pencere boyutunu da yeni ölçeğe göre ayarlar.
    public void ApplyScale()
    {
        var scale = ScaleFactor(_settings.UiScale);
        if (Math.Abs(scale - _scale) < 0.001) return;
        _scale = scale;
        Root.LayoutTransform = new ScaleTransform(scale, scale);
        MinWidth = 880 * scale; MinHeight = 580 * scale;
        if (WindowState == WindowState.Normal)
        {
            Width = Math.Min(SystemParameters.WorkArea.Width * 0.95, 1120 * scale);
            Height = Math.Min(SystemParameters.WorkArea.Height * 0.95, 740 * scale);
        }
    }

    private void FitMaximized() => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);

    private void RestoreSize()
    {
        if (_settings.WindowWidth > 0 && _settings.WindowHeight > 0)
        {
            // Ekran küçüldüyse pencere dışarı taşmaz.
            Width = Math.Max(MinWidth, Math.Min(_settings.WindowWidth, SystemParameters.WorkArea.Width));
            Height = Math.Max(MinHeight, Math.Min(_settings.WindowHeight, SystemParameters.WorkArea.Height));
        }
        if (!_settings.WindowMaximized) return;
        _maximized = true;
        WindowState = WindowState.Maximized;
        FitMaximized(); // gösterilmemiş pencerede StateChanged gelmeyebilir
    }

    private void SaveSize()
    {
        // Tepside başlayıp hiç açılmamış pencerenin ölçüsü yoktur; kayıtlı boyut korunur.
        if (ActualWidth <= 0) return;
        var size = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
        if (size.IsEmpty) return;
        _settings.WindowWidth = size.Width;
        _settings.WindowHeight = size.Height;
        _settings.WindowMaximized = _maximized;
        _settings.Save();
    }

    private void Show(bool settings)
    {
        LibraryPage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
    }

    public Task RefreshAll() => LibraryPage.RefreshAll();

    public void ScanWatched() => LibraryPage.ScanWatched();

    public void ScanAll() => LibraryPage.ScanAll();

    // Kayıt klasörü sessize alınınca ya da geri açılınca izleme yenilenir; geri açılınca oyunlar yeniden taranır.
    public void SaveRootsChanged(bool rescan) => LibraryPage.SaveRootsChanged(rescan);

    public void ScanFolder() => LibraryPage.ScanFolder();

    public void AddGame() => LibraryPage.AddGame();

    // Tepsi menüsündeki "Ayarlar": pencereyi Ayarlar sekmesinde öne getirir.
    public void OpenSettings()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        TabSettings.IsChecked = true;
        Topmost = true; Topmost = false;
        Activate();
    }

    public void ApplyCardSize() => LibraryPage.ApplyCardSize();

    // Başarım dili değişince açık oyunu ve ilerlemeleri yeniler.
    public void ReloadAchievements()
    {
        LibraryPage.ReloadCurrent();
        _ = LibraryPage.RefreshAll();
    }

    public async Task ShowAchievement(Game g, string id)
    {
        TabGames.IsChecked = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true; Topmost = false; // gizliyken de öne gelsin
        Activate();
        await LibraryPage.OpenAchievement(g, id);
    }

    public void Cleanup() { _pad?.Dispose(); LibraryPage.Cleanup(); }

    private void RegisterHotKey() => SettingsPage.ShowKeyError(!Overlay.Register(LibraryPage.ToggleOverlay, LibraryPage.ToggleOverlayInteractive,
        () => LibraryPage.OverlayVisible || LibraryPage.IsGameForeground()));

    public void PreviewOverlay() => LibraryPage.PreviewOverlay();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SaveSize(); // tepsiye gizlenirken de, çıkışta da
        if (!((App)Application.Current).Exiting && _settings.CloseToTray) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        int dark = 1; // koyu kenarlık
        DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        ApplyWindowCorners();
    }

    // Pencere köşesi yalnızca Windows 11'de değiştirilebilir; Windows 10 bu özniteliği yok sayar.
    public void ApplyWindowCorners()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var corner = Theme.Rounded ? 2 : 1;
        DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
    }
}
