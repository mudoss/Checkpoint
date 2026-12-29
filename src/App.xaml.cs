using System.IO;
using System.Windows;

namespace Checkpoint;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private Tray? _tray;
    private MainWindow? _window;
    public bool Exiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SmoothScroll.AttachEverywhere();
        _mutex = new Mutex(true, "CheckpointSingle", out var first);
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "CheckpointShow");
        if (!first) { signal.Set(); Exiting = true; Shutdown(); return; }
        Log.Info($"Checkpoint {typeof(App).Assembly.GetName().Version} başladı");
        // Hata günlüğe yazılır, uygulama açık kalır.
        DispatcherUnhandledException += (_, args) => { Log.Error("Beklenmeyen hata", args.Exception); args.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) Log.Error("Yakalanmayan hata", ex); };

        // İlk açılışta "Windows ile başlat" açık gelir; sonrasında kullanıcının seçimine dokunulmaz.
        if (Settings.FirstRun)
        {
            Tray.RegisterAutoStart(); // Görev Yöneticisi'ndeki kapatma seçimi korunur
            Settings.Current.Save();
        }
        else Tray.RepairAutoStart();
        Theme.Apply();
        // Eski sürümde dış dosyadan seçilen ses veri klasörüne kopyalanır.
        var settings = Settings.Current;
        if (settings.SoundFile.Length > 0 && File.Exists(settings.SoundFile) && !LocalAssets.IsLocal(settings.SoundFile))
        {
            settings.SoundFile = LocalAssets.Sound(settings.SoundFile);
            settings.Save();
        }
        // Windows rengi değişince uygulama yeniden açılmadan güncellenir.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        var window = new MainWindow();
        MainWindow = window;
        _window = window;
        AutoBackup.Start();
        void Open()
        {
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.BeginInvoke(Open), null, Timeout.Infinite, false);
        _tray = new Tray(Open, () => { Exiting = true; Shutdown(); },
            () => window.LibraryPage.PlayableGames(),
            g => window.LibraryPage.PlayGame(g),
            window.OpenSettings);
        if (!e.Args.Contains("--tray")) window.Show();
    }

    private void OnPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.General) Dispatcher.BeginInvoke(Theme.Apply);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        // MainWindow özelliği kapanınca boşalabilir; pencere kendi alanımızda durur.
        AutoBackup.Stop();
        _window?.Cleanup();
        _tray?.Dispose();
        base.OnExit(e);
    }
}
