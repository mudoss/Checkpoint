using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace Checkpoint;

public partial class SettingsView : UserControl
{
    public event Action? HotKeyChanged;
    public event Action? PadChanged;

    public void ShowKeyError(bool show) => KeyError.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    // Tarama sürerken oyun düğmeleri kapanır.
    public void SetScanning(bool scanning) => ScanAllButton.IsEnabled = ScanFolderButton.IsEnabled = AddGameButton.IsEnabled = !scanning;

    public SettingsView()
    {
        InitializeComponent();
        SmoothScroll.AttachInstant(Scroll);
        var s = Settings.Current;
        var categories = Cats.Children.OfType<RadioButton>().ToList();
        for (var i = 0; i < categories.Count; i++)
        {
            var page = Pages.Children[i];
            categories[i].Checked += (_, _) =>
            {
                foreach (UIElement p in Pages.Children) p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
                ShowFolders();
                SmoothScroll.Cancel(Scroll);
                Scroll.ScrollToTop();
            };
        }
        categories[0].IsChecked = true;
        BindCombo(Langs, s.UiLanguage == "tr" ? 1 : s.UiLanguage == "en" ? 2 : 0, i =>
        {
            s.UiLanguage = i == 1 ? "tr" : i == 2 ? "en" : "";
            L.I.Lang = s.Language;
        }, () => L.I["FromSystem"], () => "Türkçe", () => "English");
        var achCodes = new[] { "", "turkish", "english", "german", "french", "spanish", "russian" };
        BindCombo(AchLangs, achCodes.Contains(s.AchievementLang) ? Array.IndexOf(achCodes, s.AchievementLang) : 0, i =>
        {
            s.AchievementLang = achCodes[i];
            if (Window.GetWindow(this) is MainWindow window) window.ReloadAchievements();
        }, () => L.I["Auto"], () => "Türkçe", () => "English", () => "Deutsch", () => "Français", () => "Español", () => "Русский");
        BindCombo(Corners, s.ToastCorner, i => s.ToastCorner = i, () => L.I["TopLeft"], () => L.I["TopRight"], () => L.I["BottomLeft"], () => L.I["BottomRight"], () => L.I["TopCenter"], () => L.I["BottomCenter"]);
        BindCombo(HotKeys, s.HotKey, i => { s.HotKey = i; HotKeyChanged?.Invoke(); }, () => "Shift+Tab", () => "Ctrl+Shift+K", () => "Ctrl+Shift+O", () => "F8");
        ShowHiddenBox.IsChecked = s.ShowHidden;
        ShowHiddenBox.Click += (_, _) =>
        {
            s.ShowHidden = ShowHiddenBox.IsChecked == true;
            s.Save();
            if (Window.GetWindow(this) is MainWindow window) window.ReloadAchievements();
        };
        TrayBox.IsChecked = s.CloseToTray;
        TrayBox.Click += (_, _) => { s.CloseToTray = TrayBox.IsChecked == true; s.Save(); };
        MinPlayBox.IsChecked = s.MinimizeOnPlay;
        MinPlayBox.Click += (_, _) => { s.MinimizeOnPlay = MinPlayBox.IsChecked == true; s.Save(); };
        StartBox.IsChecked = Tray.AutoStart;
        StartBox.Click += (_, _) => Tray.AutoStart = StartBox.IsChecked == true;
        ShowFolders();
        L.I.PropertyChanged += (_, _) => ShowFolders();
        FolderAddButton.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() != true) return;
            if (s.Folders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase)) return;
            s.Folders.Add(dialog.FolderName);
            s.Save();
            ShowFolders();
            if (Window.GetWindow(this) is MainWindow window) window.ScanWatched();
        };
        FolderClearButton.Click += (_, _) =>
        {
            s.Folders.Clear();
            s.Save();
            ShowFolders();
        };
        SaveFolderAdd.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() != true) return;
            var folder = dialog.FolderName;
            if (Tracker.AllRoots.Any(r => Tracker.SamePath(r, folder))) return;
            s.ExtraSaves.Add(folder);
            s.MutedSaves.RemoveAll(m => Tracker.SamePath(m, folder));
            s.Save();
            ShowSaveFolders();
            if (Window.GetWindow(this) is MainWindow window) window.SaveRootsChanged(true);
        };
        ScanAllButton.Click += (_, _) => { if (Window.GetWindow(this) is MainWindow window) window.ScanAll(); };
        ScanFolderButton.Click += (_, _) => { if (Window.GetWindow(this) is MainWindow window) window.ScanFolder(); };
        AddGameButton.Click += (_, _) => { if (Window.GetWindow(this) is MainWindow window) window.AddGame(); };
        BindCombo(SoundPacks, s.SoundPack, i => s.SoundPack = i, () => L.I["Default"], () => "SFX", () => "SFX 2", () => L.I["CustomFile"]);
        SoundBox.IsChecked = s.Sound;
        SoundBox.Click += (_, _) => { s.Sound = SoundBox.IsChecked == true; s.Save(); };
        SoundButton.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "WAV|*.wav" };
            if (dialog.ShowDialog() == true)
            {
                s.SoundFile = LocalAssets.Sound(dialog.FileName);
                s.Save();
                SoundPacks.SelectedIndex = 3; // seçilen WAV "Özel dosya" paketi olarak çalınır
            }
        };
        VolumeSlider.Value = Math.Clamp(s.SoundVolume, 0, 100);
        s.SoundVolume = (int)VolumeSlider.Value; // eski 100 üstü ayar
        VolumeText.Text = $"%{s.SoundVolume}";
        VolumeSlider.ValueChanged += (_, _) => { s.SoundVolume = (int)Math.Round(VolumeSlider.Value); VolumeText.Text = $"%{s.SoundVolume}"; s.Save(); };
        // Her düğme kendi nadirlik sesini ve kartını anında gösterir.
        void Preview(double percent)
        {
            Toast.PlaySound(SteamToastView.RarityOf(percent));
            Toast.Show(new Achievement { Name = L.I["PreviewName"], Description = L.I["PreviewDesc"], Percent = percent }, L.I["PreviewHeader"]);
        }
        TestBronze.Click += (_, _) => Preview(62.40);
        TestSilver.Click += (_, _) => Preview(23.62);
        TestGold.Click += (_, _) => Preview(4.15);
        TestProgress.Click += (_, _) =>
        {
            Toast.PlaySound(progress: true);
            Toast.Show(new Achievement { Id = "test", Name = L.I["PreviewName"], Percent = 30 }, L.I["PreviewProgress"], 30, null, 3, 10);
        };
        KeyBox.Password = s.ApiKey;
        KeyBox.LostFocus += (_, _) => { s.ApiKey = KeyBox.Password.Trim(); s.Save(); };
        SgdbKeyBox.Text = s.SgdbKey;
        // Girilen anahtar anında bellekte güncellenir; odak kaybolunca diske kaydedilir.
        SgdbKeyBox.TextChanged += (_, _) => s.SgdbKey = SgdbKeyBox.Text.Trim();
        SgdbKeyBox.LostFocus += (_, _) => { s.SgdbKey = SgdbKeyBox.Text.Trim(); s.Save(); };
        DataPath.Text = Settings.Dir;
        BindCombo(Combos, s.PadCombo, i => s.PadCombo = i, () => "View + Y", () => "View + Menu", () => "LB + RB + View");
        PadBox.IsChecked = s.Controller;
        PadBox.Click += (_, _) => { s.Controller = PadBox.IsChecked == true; s.Save(); PadChanged?.Invoke(); };
        BindCombo(WinStyles, s.WindowStyleMode, i => s.WindowStyleMode = i, () => L.I["FromSystem"], () => "Windows 10", () => "Windows 11");
        BindCombo(Themes, s.Theme, i => s.Theme = i, () => L.I["Night"], () => "OLED", () => L.I["Navy"]);
        BindCombo(Colors, s.AccentMode, i => s.AccentMode = i, () => L.I["FromSystem"], () => L.I["AccentGold"], () => L.I["AccentGreen"], () => L.I["AccentBlue"], () => L.I["AccentRed"]);
        BindCombo(Sizes, s.ToastScale, i => s.ToastScale = i, () => L.I["Small"], () => L.I["Medium"], () => L.I["Large"]);
        var durationReady = false;
        DurationSlider.Value = s.ToastSeconds;
        DurationText.Text = string.Format(L.I["Seconds"], s.ToastSeconds);
        L.I.PropertyChanged += (_, _) => DurationText.Text = string.Format(L.I["Seconds"], s.ToastSeconds);
        DurationSlider.ValueChanged += (_, _) =>
        {
            // Açılışta kaydırıcının sınır kırpması eski ayarı bozmasın.
            if (!durationReady) return;
            s.ToastDuration = (int)Math.Round(DurationSlider.Value);
            DurationText.Text = string.Format(L.I["Seconds"], s.ToastDuration);
            s.Save();
        };
        durationReady = true;
        BindCombo(CardSizes, s.CardSize, i => s.CardSize = i, () => L.I["Small"], () => L.I["Medium"], () => L.I["Large"]);
        BindCombo(UiScales, s.UiScale, i => s.UiScale = i, () => "75%", () => "100%", () => "110%", () => "125%", () => "150%");
        BindCombo(OverlayViews, s.OverlayView, i => s.OverlayView = i, () => L.I["ViewFull"], () => L.I["ViewCompact"], () => L.I["ViewUnlocked"]);
        BindCombo(OverlaySorts, s.OverlaySort, i => s.OverlaySort = i, () => L.I["SortNewest"], () => L.I["SortOldest"], () => L.I["SortRarest"], () => L.I["SortName"]);
        BindCombo(OverlayScreens, s.OverlayMonitor, i => s.OverlayMonitor = i, () => "1", () => "2", () => "3", () => "4");
        BindCombo(OverlayCorners, s.OverlayCorner, i => { s.OverlayCorner = i; s.OverlayLeft = int.MinValue; s.OverlayTop = int.MinValue; }, () => L.I["TopLeft"], () => L.I["TopRight"], () => L.I["BottomLeft"], () => L.I["BottomRight"]);
        BindCombo(OverlaySizes, s.OverlayScale, i => s.OverlayScale = i, () => L.I["Small"], () => L.I["Medium"], () => L.I["Large"]);
        L.I.PropertyChanged += (_, _) => RefreshCombos();
        OverlayOpacitySlider.Value = Math.Clamp(s.OverlayOpacity, 10, 100);
        OverlayOpacityText.Text = $"%{s.OverlayOpacity}";
        OverlayOpacitySlider.ValueChanged += (_, _) =>
        {
            s.OverlayOpacity = (int)Math.Round(OverlayOpacitySlider.Value);
            OverlayOpacityText.Text = $"%{s.OverlayOpacity}";
            s.Save();
            if (Window.GetWindow(this) is MainWindow window) window.PreviewOverlay();
        };
        TrophyBox.IsChecked = s.TrophyMode;
        TrophyBox.Click += (_, _) =>
        {
            s.TrophyMode = TrophyBox.IsChecked == true;
            s.Save();
            if (Window.GetWindow(this) is MainWindow window) window.ReloadAchievements();
        };
        BindCombo(ToastPresets, s.ToastPreset, i => s.ToastPreset = i, () => L.I["PresetStroke"], () => L.I["PresetTrophy"]);
        PercentBox.IsChecked = s.ShowPercent;
        PercentBox.Click += (_, _) => { s.ShowPercent = PercentBox.IsChecked == true; s.Save(); };
        ProgressBox.IsChecked = s.ProgressNotify;
        ProgressBox.Click += (_, _) => { s.ProgressNotify = ProgressBox.IsChecked == true; s.Save(); };
        ProgressSoundBox.IsChecked = s.ProgressSound;
        ProgressSoundBox.Click += (_, _) => { s.ProgressSound = ProgressSoundBox.IsChecked == true; s.Save(); };
        PlayBox.IsChecked = s.PlayNotify;
        PlayBox.Click += (_, _) => { s.PlayNotify = PlayBox.IsChecked == true; s.Save(); };
        ClickBox.IsChecked = s.ToastClick;
        ClickBox.Click += (_, _) => { s.ToastClick = ClickBox.IsChecked == true; s.Save(); };
        ClickOverlayBox.IsChecked = s.ClickOverlay;
        ClickOverlayBox.Click += (_, _) => { s.ClickOverlay = ClickOverlayBox.IsChecked == true; s.Save(); };
        NativeBox.IsChecked = s.ToastNative;
        NativeBox.Click += (_, _) => { s.ToastNative = NativeBox.IsChecked == true; s.Save(); };
        BackupButton.Click += (_, _) => CreateBackup();
        RestoreButton.Click += (_, _) => RestoreBackup();
        var autoHours = new[] { 1, 6, 12, 24, 72, 168 };
        Func<string> HourLabel(int h) => () => h >= 24 ? string.Format(L.I["AutoDays"], h / 24) : string.Format(L.I["AutoHours"], h);
        var hourIndex = Array.FindIndex(autoHours, h => h >= s.AutoBackupHours);
        BindCombo(AutoBackupHours, hourIndex < 0 ? 3 : hourIndex, i =>
        {
            s.AutoBackupHours = autoHours[i];
            AutoBackup.Start();
        }, autoHours.Select(h => HourLabel(h)).ToArray());
        AutoBackupBox.IsChecked = s.AutoBackup;
        AutoBackupBox.Click += (_, _) =>
        {
            s.AutoBackup = AutoBackupBox.IsChecked == true;
            s.Save();
            AutoBackup.Start();
            UpdateAutoStatus();
        };
        AutoBackupFolderButton.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog();
            if (Directory.Exists(s.AutoBackupFolder)) dialog.InitialDirectory = s.AutoBackupFolder;
            if (dialog.ShowDialog() != true) return;
            s.AutoBackupFolder = dialog.FolderName;
            s.Save();
            AutoBackup.Start();
            UpdateAutoStatus();
        };
        void UpdateAutoStatus()
        {
            var folder = s.AutoBackupFolder;
            AutoBackupStatus.Text = folder.Length == 0 ? L.I["AutoFolderNone"]
                : folder + "\n" + (s.AutoBackupLast is DateTime t ? string.Format(L.I["AutoLast"], t.ToString("dd.MM.yyyy HH:mm")) : L.I["AutoNever"]);
        }
        UpdateAutoStatus();
        AutoBackup.Changed += UpdateAutoStatus;
        L.I.PropertyChanged += (_, _) => UpdateAutoStatus();
        void ShowCache()
        {
            var size = CacheTools.Size();
            CacheText.Text = size.Files == 0 ? "0 MB" : string.Format(L.I["CacheSize"], size.Files, size.Bytes / 1024.0 / 1024.0);
        }
        ShowCache();
        L.I.PropertyChanged += (_, _) => ShowCache();
        CacheButton.Click += (_, _) =>
        {
            if (!ThemedDialog.Show(L.I["CacheConfirm"], okCancel: true)) return;
            CacheTools.Clear();
            ShowCache();
            if (Window.GetWindow(this) is MainWindow window) _ = window.RefreshAll();
        };
        LogButton.Click += (_, _) => Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Log.FilePath)!);
            Log.Info(L.I["LogOpen"]);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(Log.FilePath)}\"") { UseShellExecute = true });
        });
    }

    private void ShowFolders()
    {
        var folders = Settings.Current.Folders;
        FoldersText.Text = folders.Count == 0 ? L.I["FolderNone"] : string.Join("\n", folders);
        ShowSaveFolders();
    }

    private static Brush Res(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.White;

    // Kayıt klasörleri: her klasör tek satırda; zil açıkken izlenir, kapalıyken sessize alınır.
    private void ShowSaveFolders()
    {
        SaveFolderList.Children.Clear();
        var s = Settings.Current;
        var radius = Application.Current.TryFindResource("R8") is CornerRadius r ? r : new CornerRadius(8);
        foreach (var root in Tracker.AllRoots)
        {
            var muted = Tracker.IsMuted(root);
            var extra = s.ExtraSaves.Any(e => Tracker.SamePath(e, root));
            var dock = new DockPanel();
            var bell = new Button
            {
                Padding = new Thickness(9, 7, 9, 7),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = L.I[muted ? "UnmuteSave" : "MuteSave"],
                Content = BellIcon(muted),
            };
            var path = root;
            bell.Click += (_, _) =>
            {
                if (Tracker.IsMuted(path)) s.MutedSaves.RemoveAll(m => Tracker.SamePath(m, path));
                else if (!s.MutedSaves.Any(m => Tracker.SamePath(m, path))) s.MutedSaves.Add(path);
                s.Save();
                ShowSaveFolders();
                if (Window.GetWindow(this) is MainWindow window) window.SaveRootsChanged(!Tracker.IsMuted(path));
            };
            DockPanel.SetDock(bell, Dock.Right);
            dock.Children.Add(bell);
            if (extra)
            {
                var remove = new Button
                {
                    Content = L.I["Remove"],
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                remove.Click += (_, _) =>
                {
                    s.ExtraSaves.RemoveAll(e => Tracker.SamePath(e, path));
                    s.MutedSaves.RemoveAll(m => Tracker.SamePath(m, path));
                    s.Save();
                    ShowSaveFolders();
                    if (Window.GetWindow(this) is MainWindow window) window.SaveRootsChanged(false);
                };
                DockPanel.SetDock(remove, Dock.Right);
                dock.Children.Add(remove);
            }
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            text.Inlines.Add(new Run(root));
            if (!Directory.Exists(root)) text.Inlines.Add(new Run(" " + L.I["Missing"]) { Foreground = Res("Accent") });
            dock.Children.Add(text);
            SaveFolderList.Children.Add(new Border
            {
                Background = Res("Panel"),
                BorderBrush = Res("Hover"),
                BorderThickness = new Thickness(1),
                CornerRadius = radius,
                Padding = new Thickness(14, 8, 8, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Opacity = muted ? 0.6 : 1,
                Child = dock,
            });
        }
    }

    private static UIElement BellIcon(bool muted)
    {
        var grid = new Grid { Width = 16, Height = 16 };
        grid.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M12,22c1.1,0 2,-0.9 2,-2h-4c0,1.1 0.9,2 2,2zM18,16v-5c0,-3.07 -1.63,-5.64 -4.5,-6.32V4c0,-0.83 -0.67,-1.5 -1.5,-1.5s-1.5,0.67 -1.5,1.5v0.68C7.64,5.36 6,7.92 6,11v5l-2,2v1h16v-1l-2,-2z"),
            Fill = Res(muted ? "Muted" : "Text"),
            Width = 14, Height = 14, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        if (muted)
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M2,2 L14,14"),
                Stroke = Res("Accent"),
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        return grid;
    }

    private readonly List<(ComboBox Box, Func<string>[] Labels)> _combos = new();
    private bool _refreshingCombos;

    // Açılır menü: seçenek adları dil değişince yenilenir.
    private void BindCombo(ComboBox box, int selected, Action<int> set, params Func<string>[] labels)
    {
        _combos.Add((box, labels));
        foreach (var label in labels) box.Items.Add(label());
        box.SelectedIndex = Math.Clamp(selected, 0, labels.Length - 1);
        box.SelectionChanged += (_, _) =>
        {
            if (_refreshingCombos || box.SelectedIndex < 0) return;
            set(box.SelectedIndex);
            Settings.Current.Save();
            Theme.Apply();
        };
    }

    private void RefreshCombos()
    {
        _refreshingCombos = true;
        try
        {
            foreach (var (box, labels) in _combos)
            {
                var selected = box.SelectedIndex;
                box.Items.Clear();
                foreach (var label in labels) box.Items.Add(label());
                box.SelectedIndex = Math.Clamp(selected, 0, labels.Length - 1);
            }
        }
        finally { _refreshingCombos = false; }
    }

    private static void CreateBackup()
    {
        var dialog = new SaveFileDialog { Filter = "ZIP|*.zip", FileName = $"Checkpoint-yedek-{DateTime.Now:yyyy-MM-dd}.zip" };
        if (dialog.ShowDialog() != true) return;
        Run(() => { Backup.Create(dialog.FileName); ThemedDialog.Show(L.I["Done"]); });
    }

    private static void RestoreBackup()
    {
        var dialog = new OpenFileDialog { Filter = "ZIP|*.zip" };
        if (dialog.ShowDialog() != true) return;
        Run(() =>
        {
            // Dosyalar açılırken de arka plan işleri bellekteki eski veriyi geri yazamaz.
            Settings.Frozen = true;
            try { Backup.Restore(dialog.FileName); }
            catch { Settings.Frozen = false; throw; }
            ThemedDialog.Show(L.I["Restored"]);
            Application.Current.Shutdown();
        });
    }

    private static void Run(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("Ayarlar işlemi başarısız", e);
            ThemedDialog.Show(e.Message);
        }
    }
}
