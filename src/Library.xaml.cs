using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Checkpoint;

public partial class Library : UserControl
{
    private readonly ObservableCollection<Game> _games = GameStore.Load();
    private readonly ICollectionView _view;

    private readonly Tracker _tracker;
    private readonly GameWatcher _watcher;
    private List<Achievement> _schema = new();
    private Overlay? _overlay;
    private Achievement? _contextAchievement;

    public event Action? PadStateChanged;
    // Tarama başlarken ve bitince haber verir; Ayarlar'daki düğmeler kapanır.
    public event Action<bool>? ScanStateChanged;
    public bool GameRunning => _watcher.Current != null;
    public bool OverlayVisible => _overlay?.IsVisible == true;
    public bool IsGameForeground() => _watcher.ForegroundIsGame();
    public void MoveOverlay(int step) => _overlay?.Move(step);
    public void ConfirmOverlay() => _overlay?.Details();
    public void Back() => _ = Select(null);
    public void FocusList() => List.Focus();

    public Task RefreshAll() => UpdateAllProgress();

    // İzlenen klasörleri tarar; ayarlarda klasör eklenince çağrılır.
    // quick: açılıştaki tarama; yalnız yeni eklenen oyunlarla ilgilenir, tüm listeyi yeniden taramaz.
    public void ScanWatched(bool quick = false)
    {
        // Açılışta, bilinen bir oyunun exe'sini içeren klasörler yeniden gezilmez.
        var known = quick ? _games.Select(g => g.ExePath).Where(p => p.Length > 0).ToList() : null;
        Import(() => Scanner.FromWatched(known), false, quick);
    }

    // Kayıt klasörü ayarı değişince izleyici yenilenir; klasör geri açıldıysa oyunlar yeniden bulunur.
    public void SaveRootsChanged(bool rescan)
    {
        _tracker?.Restart();
        if (rescan) ScanAll();
        _ = RefreshAll();
    }

    public void ReloadCurrent()
    {
        if (Selected is Game g) _ = Load(g);
        if (_overlay?.IsVisible == true && (_watcher.Current ?? Selected) is Game og) _ = _overlay.Refresh(og);
    }

    public void ToggleOverlay()
    {
        var overlay = EnsureOverlay();
        _ = overlay.Toggle(_watcher.Current ?? Selected ?? _games.FirstOrDefault());
        PadStateChanged?.Invoke();
    }

    private Overlay EnsureOverlay()
    {
        if (_overlay != null) return _overlay;
        _overlay = new Overlay();
        _overlay.Changed += (g, id, unlocked) =>
        {
            // Ana penceredeki sağ tık menüsüyle aynı davranış: manuel işaret bildirim üretmez.
            if (unlocked == false) _tracker.Forget(g, id);
            _tracker.Silence(g);
            if (unlocked == null) _tracker.Check(g);
            if (Selected == g) Render(g);
            _ = UpdateProgress(g);
            if (_overlay?.IsVisible == true) _ = _overlay.Refresh(g);
        };
        _overlay.VisibilityChanged += () => PadStateChanged?.Invoke();
        return _overlay;
    }

    public void ToggleOverlayInteractive() => _overlay?.ToggleInteractive();
    public void PreviewOverlay() => _overlay?.PreviewLook();

    private void OpenFromToast(Game g, string id)
    {
        if (Settings.Current.ClickOverlay) { _ = EnsureOverlay().ShowFor(g, id); return; }
        if (Window.GetWindow(this) is MainWindow window) _ = window.ShowAchievement(g, id);
    }

    // Bildirime tıklanınca oyunu ve başarımı açar.
    public async Task OpenAchievement(Game g, string id)
    {
        if (Selected != g) await Select(g);
        var item = FindAchievement(id);
        if (item == null)
        {
            FAll.IsChecked = true;
            SetAchSort("Default");
            AchSearch.Clear();
            Render(g);
            item = FindAchievement(id);
        }
        if (item != null) { AchList.SelectedItem = item; SmoothScroll.Cancel(AchList); AchList.ScrollIntoView(item); }
    }

    private Achievement? FindAchievement(string id) =>
        (AchList.ItemsSource as IEnumerable<Achievement>)?.FirstOrDefault(a => a.Is(id));

    private string _collection = "";
    private string _achSort = "Default";
    private string _sortTag = "Name";

    private Game? _selected;
    private Game? Selected => _selected;

    private void UpdateDashboard()
    {
        var d = Dashboard.Summary(_games);
        StatGames.Text = d.Games.ToString();
        StatPerfect.Text = d.Completed.ToString();
        StatAvg.Text = $"%{d.Percent}";
        Empty.Visibility = _games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Filters.Visibility = (_games.Count == 0 || CollectionBar.Children.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
        RefreshViewIfChanged();
        UpdateHeader();
    }

    // Refresh bütün kartları yıkıp yeniden kurar (kapaklar titrer). Bu yüzden yalnız
    // sıralama ya da süzgeç sonucu gerçekten değiştiyse çağrılır.
    private void RefreshViewIfChanged()
    {
        var fresh = new ListCollectionView(_games.ToList()) { Filter = _view.Filter };
        foreach (var sort in _view.SortDescriptions) fresh.SortDescriptions.Add(sort);
        if (!fresh.Cast<Game>().SequenceEqual(_view.Cast<Game>())) _view.Refresh();
    }

    // Art arda gelen değişiklikler tek kayıtta toplanır; her alan için dosya yeniden yazılmaz.
    private bool _saveQueued;
    private void QueueSave()
    {
        if (_saveQueued) return;
        _saveQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _saveQueued = false;
            GameStore.Save(_games);
        }));
    }

    private void UpdateHeader()
    {
        if (Selected is not Game g) return;
        var progress = g.Total > 0 ? $"{g.Unlocked}/{g.Total} {L.I["Achievements"]} · %{g.Percent:0}" : "–";
        Info.Text = $"{progress}   ·   {L.I["Playtime"]} {g.Seconds / 3600}:{g.Seconds / 60 % 60:00}" +
            (g.LastPlayed is DateTime t ? $"   ·   {L.I["LastPlayed"]} {t:dd.MM.yyyy HH:mm}" : "");
    }

    private async Task Select(Game? g)
    {
        ResetTilt();
        _selected = g;
        ShowHero(null); // sayfa değişince arka plan görseli kalmasın
        HomeView.Visibility = g == null ? Visibility.Visible : Visibility.Collapsed;
        GameView.Visibility = g == null ? Visibility.Collapsed : Visibility.Visible;
        GameView.DataContext = g;
        Editor.Visibility = Visibility.Collapsed;
        _schema = new();
        AchList.ItemsSource = null;
        AchSearch.Clear();
        if (g == null) { List.SelectedItem = null; return; }
        ShowMeta(g);
        Recent.Text = "";
        Recent.Visibility = Visibility.Collapsed;
        UpdateHeader();
        await Load(g);
        _ = MatchExe(g);
    }

    private readonly HashSet<string> _metaTried = new();

    private async Task Load(Game g)
    {
        AchStatus.Text = L.I["Loading"];
        try
        {
            var lang = Settings.Current.AchLang;
            var list = await Task.Run(() => AchievementService.GetAsync(g, lang, Settings.Current.ApiKey));
            if (Selected != g) return;
            _schema = list;
            Render(g);
            _ = LoadIcons(list);
            // Mağazada bilgisi olmayan oyun her tıklamada yeniden sorulmaz; oturumda bir kez denenir.
            if (_metaTried.Add(g.AppId + "|" + g.Name)) await LoadMeta(g);
        }
        catch (Exception e)
        {
            // Liste alınamasa da açılanlar gösterilir; adres ve anahtar iletiye yazılmaz.
            Log.Error($"Oyun yüklenemedi: {g.Name}", e);
            if (Selected != g) return;
            Render(g);
            AchStatus.Text = $"{L.I["FetchError"]} ({e.GetType().Name})";
        }
    }

    private static async Task LoadIcons(List<Achievement> list)
    {
        await IconCache.LocalizeAsync(list, urgent: true); // Icon değişikliği satır bazında bildirilir; tüm listeyi yenilemeyiz.
    }

    private void Render(Game g)
    {
        var merged = Tracker.Merge(_schema, g);
        IEnumerable<Achievement> list = merged;
        var total = merged.Count;
        var unlocked = merged.Count(a => a.Unlocked);
        var recent = merged.Where(a => a.Unlocked).OrderByDescending(a => a.Time ?? DateTime.MinValue)
            .Take(3).Select(a => a.Name).Where(n => n.Length > 0).ToList();
        Recent.Text = recent.Count > 0 ? $"{L.I["RecentUnlocks"]}: {string.Join(" · ", recent)}" : "";
        Recent.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (FOpen.IsChecked == true) list = list.Where(a => a.Unlocked);
        if (FLocked.IsChecked == true) list = list.Where(a => !a.Unlocked);
        var text = AchSearch.Text.Trim();
        list = list.Where(a => a.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || a.Description.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        if (_achSort == "Rare") list = list.OrderBy(a => a.Percent ?? 101);
        else if (_achSort == "Recent") list = list.OrderByDescending(a => a.Time ?? DateTime.MinValue);
        var visibleAchievements = list.ToList();

        // Oyun sayfası panodan farklı olarak VirtualizingStackPanel kullanıyordu.
        // Her piksel animasyon karesinde satırların tekrar üretilip ölçülmesi hissedilir
        // mikro takılmalara yol açabiliyor. Normal listeleri fiziksel StackPanel ile
        // bir kez oluştur; yalnızca olağan dışı büyük listelerde sanallaştırmayı koru.
        var virtualize = visibleAchievements.Count > 300;
        AchList.ItemsSource = null;
        AchList.ItemsPanel = (ItemsPanelTemplate)FindResource(
            virtualize ? "VirtualAchievementPanel" : "PhysicalAchievementPanel");
        VirtualizingPanel.SetIsVirtualizing(AchList, virtualize);
        VirtualizingPanel.SetVirtualizationMode(AchList, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(AchList, ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(AchList, virtualize);
        if (virtualize)
        {
            VirtualizingPanel.SetCacheLength(AchList, new VirtualizationCacheLength(3.0, 3.0));
            VirtualizingPanel.SetCacheLengthUnit(AchList, VirtualizationCacheLengthUnit.Page);
        }
        AchList.ItemsSource = visibleAchievements;
        AchStatus.Text = total > 0 ? $"{unlocked} / {total} {L.I["Achievements"]}" : L.I["NoAch"];
    }

    private void BuildCollections()
    {
        var names = _games.Select(g => g.Collection).Where(c => c.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(c => c).ToList();
        if (!names.Contains(_collection, StringComparer.CurrentCultureIgnoreCase)) _collection = "";
        CollectionBar.Children.Clear();
        // Görünüm düğmesi, koleksiyon düğmeleri yokken kutunun tam ortasında kalsın.
        CollectionBar.Margin = names.Count == 0 ? new Thickness(0) : new Thickness(0, 0, 6, 0);
        if (names.Count == 0) return;
        foreach (var name in names.Prepend(""))
        {
            var pill = new RadioButton { Style = (Style)FindResource("PillText"), GroupName = "coll",
                Content = name.Length == 0 ? L.I["All"] : name, IsChecked = name.Equals(_collection, StringComparison.CurrentCultureIgnoreCase) };
            pill.Checked += (_, _) => { _collection = name; _view.Refresh(); };
            CollectionBar.Children.Add(pill);
        }
    }

    private void Sort(string property, ListSortDirection direction)
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(property, direction));
    }

    // Başarım listesinin sırası: Varsayılan, Nadirlik ya da Son açılan.
    private void SetAchSort(string tag)
    {
        _achSort = tag;
        if (AchSortButton.ContextMenu is ContextMenu menu)
            foreach (var item in menu.Items.OfType<MenuItem>()) item.IsChecked = (item.Tag as string) == tag;
    }

    private void AchSortItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        SetAchSort(item.Tag as string ?? "Default");
        if (Selected is Game g) Render(g);
    }

    // "Sırala" menüsünden seçilen ölçüt uygulanır; seçili satırda nokta görünür.
    private void SortItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        if (SortButton.ContextMenu is ContextMenu menu)
            foreach (var other in menu.Items.OfType<MenuItem>()) other.IsChecked = other == item;
        _sortTag = item.Tag as string ?? "Name";
        switch (_sortTag)
        {
            case "Progress": Sort(nameof(Game.Percent), ListSortDirection.Descending); break;
            case "Time": Sort(nameof(Game.Seconds), ListSortDirection.Descending); break;
            case "Recent": Sort(nameof(Game.SortPlayed), ListSortDirection.Descending); break;
            // Yüklü: yalnız exe dosyası bulunan oyunlar listelenir, ad sırasıyla.
            case "Installed": Sort(nameof(Game.Name), ListSortDirection.Ascending); break;
            default: Sort(nameof(Game.Name), ListSortDirection.Ascending); break;
        }
        _view.Refresh();
    }

    private static bool Installed(Game g) => g.ExePath.Length > 0 && File.Exists(g.ExePath);

    private async Task UpdateProgress(Game g)
    {
        try
        {
            var lang = Settings.Current.AchLang;
            var schema = await Task.Run(() => AchievementService.GetAsync(g, lang, Settings.Current.ApiKey));
            var list = await Task.Run(() => Tracker.Merge(schema, g));
            var total = schema.Count > 0 ? list.Count : 0;
            var unlocked = list.Count(a => a.Unlocked);
            _ = IconCache.LocalizeAsync(schema); // simgeler arka planda önbelleğe alınır
            if (g.Total == total && g.Unlocked == unlocked) return; // değişen yoksa arayüze dokunulmaz
            g.Total = total;
            g.Unlocked = unlocked;
        }
        catch (Exception e) { Log.Error($"İlerleme güncellenemedi: {g.Name}", e); return; } // ağ hatasında son bilinen değerler kalır
        UpdateDashboard();
    }

    private async Task UpdateAllProgress(Action<int, int, string>? progress = null, Func<bool>? stop = null)
    {
        var list = _games.ToList();
        for (var i = 0; i < list.Count && stop?.Invoke() != true; i++)
        {
            await UpdateProgress(list[i]);
            progress?.Invoke(i + 1, list.Count, list[i].Name);
        }
    }

    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(Library), new PropertyMetadata(160.0));
    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    public static readonly DependencyProperty CardHeightProperty = DependencyProperty.Register(nameof(CardHeight), typeof(double), typeof(Library), new PropertyMetadata(230.0));
    public double CardHeight { get => (double)GetValue(CardHeightProperty); set => SetValue(CardHeightProperty, value); }
    public static readonly DependencyProperty WideWidthProperty = DependencyProperty.Register(nameof(WideWidth), typeof(double), typeof(Library), new PropertyMetadata(320.0));
    public double WideWidth { get => (double)GetValue(WideWidthProperty); set => SetValue(WideWidthProperty, value); }
    public static readonly DependencyProperty WideHeightProperty = DependencyProperty.Register(nameof(WideHeight), typeof(double), typeof(Library), new PropertyMetadata(150.0));
    public double WideHeight { get => (double)GetValue(WideHeightProperty); set => SetValue(WideHeightProperty, value); }

    // Kart boyutu: küçük, normal, büyük. Yatay kapak 460x215 oranındadır.
    // Kartlar satırı tamamen doldurur; pencere genişlerse (tam ekran) sütunlar genişliğe eşit dağılır, sağda boşluk kalmaz.
    public void ApplyCardSize()
    {
        var i = Math.Clamp(Settings.Current.CardSize, 0, 2);
        // Tercih edilen dikey kapak genişliği: küçük, normal, büyük.
        var preferred = new[] { 130.0, 160.0, 200.0 }[i];
        CardWidth = FitCardWidth(preferred);
        // Dikey kapak kutusu Steam kapaklarıyla aynı orandadır (2:3); görsel kenarlara tam oturur.
        CardHeight = Math.Round(CardWidth * 1.5);
        // Yatay kapak iki kat geniştir; kendi sütun düzeniyle o da satırı doldurur.
        WideWidth = FitCardWidth(preferred * 2);
        WideHeight = Math.Round(WideWidth * 215 / 460);
    }

    // Liste genişliğine göre kart genişliği: satıra sığan sütun sayısı bulunur, genişlik eşit bölünür.
    private double FitCardWidth(double preferred)
    {
        // Liste içi boşluk: WrapPanel kenarları (12) ve kaydırma çubuğu payı (10).
        var available = List.ActualWidth - 22;
        if (available <= 0) return preferred;
        // Her kartın payı: Tile stili dış boşluğu (8 + 8) ve çerçeve kalınlığı (1.5 + 1.5).
        var unit = preferred + 19;
        var cols = Math.Max(1, (int)Math.Floor(available / unit));
        // Kalan boşluk sütunlara eşit dağılır; kart tercih edilen boyuttan biraz büyük olabilir.
        return Math.Max(Math.Floor(available / cols) - 19, 96);
    }

    private DataTemplate? _tallTemplate, _wideTemplate;
    private const string TallIcon = "M5,2 H10 V11 H5 Z M14,2 H19 V11 H14 Z M5,13 H10 V22 H5 Z M14,13 H19 V22 H14 Z";
    private const string WideIcon = "M2,4 H11 V10 H2 Z M13,4 H22 V10 H13 Z M2,14 H11 V20 H2 Z M13,14 H22 V20 H13 Z";

    // Kapak görünümü: dikey (Steam kapağı) ya da yatay (geniş görsel).
    private void ApplyCardView()
    {
        ResetTilt();
        var wide = Settings.Current.CardView == 1;
        List.ItemTemplate = wide ? _wideTemplate : _tallTemplate;
        ViewIcon.Data = Geometry.Parse(wide ? TallIcon : WideIcon);
        UpdateViewHint();
    }

    private void UpdateViewHint() => ViewButton.ToolTip = L.I[Settings.Current.CardView == 1 ? "ViewTall" : "ViewWide"];

    private long _lastWheel;

    // Pencere başka DPI'lı ekrana geçince kapak önbelleği yeni ölçekte oluşur, bulanık kalmaz.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateTileCache(newDpi.DpiScaleX);
    }

    private static void UpdateTileCache(double scale) =>
        System.Windows.Application.Current.Resources["TileCache"] =
            new BitmapCache(scale) { EnableClearType = true, SnapsToDevicePixels = true };

    public Library()
    {
        InitializeComponent();
        SmoothScroll.Attach(List, 0.75d);
        SmoothScroll.AttachFixed(AchList, 2 * 76); // tık başına 2 satır (satır + boşluk = 76)
        SmoothScroll.Attach(Gallery);
        ApplyCardSize();
        // Pencere yeniden boyutlanınca kart sayısı satırda korunacak şekilde genişlik yeniden hesaplanır.
        List.SizeChanged += (_, _) => ApplyCardSize();
        // Eski sürümde dış dosyadan seçilen kapaklar veri klasörüne kopyalanır.
        var migrated = false;
        foreach (var g in _games)
        {
            if (g.CustomCover.Length > 0 && File.Exists(g.CustomCover) && !LocalAssets.IsLocal(g.CustomCover))
            { g.CustomCover = LocalAssets.Cover(g.CustomCover); migrated = true; }
            if (g.CustomBanner.Length > 0 && File.Exists(g.CustomBanner) && !LocalAssets.IsLocal(g.CustomBanner))
            { g.CustomBanner = LocalAssets.Cover(g.CustomBanner); migrated = true; }
        }
        if (migrated) GameStore.Save(_games);
        _tallTemplate = List.ItemTemplate;
        _wideTemplate = (DataTemplate)FindResource("WideCard");
        ApplyCardView();
        ViewButton.Click += (_, _) =>
        {
            Settings.Current.CardView = Settings.Current.CardView == 1 ? 0 : 1;
            Settings.Current.Save();
            ApplyCardView();
        };
        _view = CollectionViewSource.GetDefaultView(_games);
        _view.Filter = o => (Game)o is Game g && Dashboard.Matches(g, Search.Text, _collection)
            && (_sortTag != "Installed" || Installed(g));
        List.ItemsSource = _view;
        foreach (var g in _games) Watch(g);
        Sort(nameof(Game.Name), ListSortDirection.Ascending);
        SortButton.Click += (_, _) =>
        {
            if (SortButton.ContextMenu is not ContextMenu menu) return;
            menu.PlacementTarget = SortButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        BuildCollections();
        UpdateDashboard();
        L.I.PropertyChanged += (_, _) =>
        {
            BuildCollections();
            foreach (var game in _games) game.RefreshPlayed();
            UpdateDashboard();
            UpdateViewHint();
            // Açık oyun sayfası ve panel yazıları da yeni dile geçer.
            if (Selected is Game g) { Render(g); UpdateHeader(); }
            _overlay?.RefreshTexts();
        };
        _tracker = new Tracker(_games);
        // Arka plan işleri pencere çizildikten sonra başlar; eksik ad/görsel varsa ilerleme penceresi açılır.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (HasPendingSetup())
            {
                _ = ResumeSetupWithProgressAsync();
            }
            else
            {
                _ = UpdateAllProgress();
                if (Settings.Current.Folders.Any(Directory.Exists)) ScanWatched(true);
                _ = MatchExes();
            }
        }));
        _watcher = new GameWatcher(_games);
        _watcher.Changed += _tracker.Restart;
        _watcher.Changed += UpdateDashboard;
        _watcher.Changed += () => PadStateChanged?.Invoke();
        // Oyun başlama ve süre bildirimi (Ayarlar > Bildirimler).
        _watcher.Started += g =>
        {
            if (Settings.Current.PlayNotify)
            {
                var scale = new[] { 0.85, 1.0, 1.25 }[Math.Clamp(Settings.Current.ToastScale, 0, 2)];
                PlaytimeWindow.Show(g, g.Name, L.I["NowPlaying"], scale, Settings.Current.ToastSeconds * 1000);
            }
        };
        _watcher.Stopped += (g, seconds) =>
        {
            if (Settings.Current.PlayNotify && seconds >= 60)
            {
                var scale = new[] { 0.85, 1.0, 1.25 }[Math.Clamp(Settings.Current.ToastScale, 0, 2)];
                PlaytimeWindow.Show(g, g.Name, string.Format(L.I["YouPlayed"], seconds / 60), scale, Settings.Current.ToastSeconds * 1000);
            }
        };
        PlayButton.Click += (_, _) => Play();
        FindExeButton.Click += (_, _) => FindExe();
        SetupAchievementMenu();
        _tracker.Unlocked += async (g, ids) =>
        {
            _ = UpdateProgress(g);
            if (_overlay?.IsVisible == true) _ = _overlay.Refresh(g);
            if (Selected == g) Render(g);
            // Yeni bulunan oyunda ad henüz AppID ise kısa süre beklenir.
            if (g.Name == g.AppId) await Task.WhenAny(FillName(g), Task.Delay(1500));
            var shown = new List<Achievement>();
            foreach (var id in ids.Take(4))
            {
                shown.Add(await Find(g, id));
            }
            // Nadirliğe göre ses seç (Trophy Mode ayarına göre eşikler).
            // En nadir başarımın sesi çalar; oran bilinmiyorsa altın.
            if (shown.Count > 0)
            {
                var rarity = SteamToastView.RarityOf(shown.Min(x => x.Percent));
                Toast.PlaySound(rarity);
                foreach (var a in shown)
                {
                    Toast.Show(a, g.Name, null, () => OpenFromToast(g, a.Id));
                }
            }
            _ = PlatinumCheck(g);
        };
        // Kayıt dosyasında false yapılan başarım kilitlenir; bildirim çıkmaz, liste güncellenir.
        _tracker.Locked += (g, ids) =>
        {
            _ = UpdateProgress(g);
            if (_overlay?.IsVisible == true) _ = _overlay.Refresh(g);
            if (Selected == g) Render(g);
        };
        _tracker.Discovered += async id =>
        {
            if (Settings.Current.Ignored.Contains(id)) return;
            var game = new Game { AppId = id, Name = id };
            Insert(game);
            _tracker.AddNew(game);
            await FillName(game);
            await MatchExe(game);
            _ = UpdateProgress(game);
        };
        _tracker.Progressed += async (g, id, value, max) =>
        {
            if (!Settings.Current.ProgressNotify || g.MuteProgress) return;
            var a = await Find(g, id);
            Toast.PlaySound(progress: true);
            Toast.Show(a, $"{g.Name} · {value:0}/{max:0}", value * 100 / max, () => OpenFromToast(g, id), value, max, $"{g.Name}|{id}");
        };
        // Pencere öne gelince kayıtlar yeniden okunur; işleyici bir kez bağlanır.
        var activationHooked = false;
        Loaded += (_, _) =>
        {
            if (activationHooked || Window.GetWindow(this) is not Window window) return;
            activationHooked = true;
            window.Activated += (_, _) => _tracker.Restart();
        };

        SaveButton.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog();
            if (Selected is Game g && dialog.ShowDialog() == true) g.SavePath = dialog.FolderName;
        };
        Search.TextChanged += (_, _) => _view.Refresh();
        // Süzme sırasında seçim düşse de açık oyun sayfası kapanmaz.
        List.SelectionChanged += async (_, _) => { if (List.SelectedItem is Game g && g != _selected) await Select(g); };
        // Kapakların üzerinde gezilince arka plan o oyunun büyük görselini gösterir; kart hafifçe eğilir.
        Loaded += (_, _) => UpdateTileCache(VisualTreeHelper.GetDpi(this).DpiScaleX);
        // Kapaklar arka planda çözülür; kaydırırken yeni kart oluşurken disk beklenmez.
        Loaded += (_, _) => _ = CardImageConverter.PreloadLocalAsync(_games.Select(g => (string?)g.Cover), 450, 675);
        // Geri dönüştürülen kart eğik kalmasın.
        List.PreviewMouseWheel += (_, _) => { _lastWheel = Environment.TickCount64; ResetTilt(); };
        List.MouseMove += (_, e) =>
        {
            // Kaydırırken altından geçen her kartta eğilme ve arka plan geçişi başlatma: takılmanın kaynağı.
            if (Environment.TickCount64 - _lastWheel < 300) { ResetTilt(); return; }
            var source = e.OriginalSource as DependencyObject;
            ShowHero(GameAt(source));
            TiltCard(source);
        };
        List.MouseLeave += (_, _) => { ShowHero(null); ResetTilt(); };
        BackButton.Click += async (_, _) => await Select(null);
        EmptyScan.Click += (_, _) => ScanAll();
        EditButton.Click += (_, _) => Editor.Visibility = Editor.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.Click += async (_, _) =>
        {
            if (Selected is not Game g) return;
            try
            {
                if (uint.TryParse(g.AppId, out var id) && Directory.Exists(CacheTools.Dir))
                    foreach (var file in Directory.EnumerateFiles(CacheTools.Dir, $"{id}_*.json")) File.Delete(file);
            }
            // Silinemeyen önbellek dosyası (kilit, izin) yenilemeyi engellemez.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Önbellek temizlenemedi", e); }
            IconCache.RetryFailed();
            _metaTried.Clear();
            await Load(g);
            await UpdateProgress(g);
        };
        foreach (var filter in new[] { FAll, FOpen, FLocked })
            filter.Checked += (_, _) => { if (Selected is Game g) Render(g); };
        AchSortButton.Click += (_, _) =>
        {
            if (AchSortButton.ContextMenu is not ContextMenu menu) return;
            menu.PlacementTarget = AchSortButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        AchSearch.TextChanged += (_, _) => { if (Selected is Game g) Render(g); };
        CoverButton.Click += (_, _) => { if (Selected is Game g) PickCover(g); };
        RemoveButton.Click += (_, _) => { if (Selected is Game g) RemoveGame(g); };
        SetupGameMenu();
    }

    public void Cleanup()
    {
        _watcher.Dispose(); // oynama süresi burada eklenir
        GameStore.Save(_games); // sırada bekleyen kayıt kaybolmaz
    }

    // Oyun görselinde sağ tık: Oynat, Düzenle, Görseller, Sil.
    private void SetupGameMenu()
    {
        Game? target = null;
        var menu = new ContextMenu { Style = (Style)FindResource("CardMenu") };
        var play = new MenuItem { Foreground = new SolidColorBrush(Color.FromRgb(0x07, 0xCC, 0x00)) };
        var edit = new MenuItem();
        var images = new MenuItem();
        var delete = new MenuItem { Tag = "Last", Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7B, 0x72)) };
        menu.Items.Add(play); menu.Items.Add(edit); menu.Items.Add(images); menu.Items.Add(delete);
        foreach (var item in new[] { play, edit, images, delete }) item.Style = (Style)FindResource("CardItem");

        void Prepare(Game? g, ContextMenuEventArgs e)
        {
            target = g;
            if (g == null) { e.Handled = true; return; }
            play.Header = L.I["Play"];
            play.Visibility = g.ExePath.Length > 0 && File.Exists(g.ExePath) ? Visibility.Visible : Visibility.Collapsed;
            edit.Header = L.I["MenuEdit"];
            images.Header = L.I["MenuImages"];
            delete.Header = L.I["MenuDelete"];
        }

        List.ContextMenu = menu;
        List.ContextMenuOpening += (_, e) => Prepare(GameAt(e.OriginalSource as DependencyObject), e);
        // Sağ tık kartı seçip oyun sayfasını açmasın.
        List.PreviewMouseRightButtonDown += (_, e) => { if (GameAt(e.OriginalSource as DependencyObject) != null) e.Handled = true; };
        // Oyun sayfasındaki büyük görselde de aynı menü.
        BannerImage.ContextMenu = menu;
        BannerImage.ContextMenuOpening += (_, e) => Prepare(Selected, e);

        play.Click += (_, _) => { if (target is Game g) Play(g); };
        edit.Click += async (_, _) =>
        {
            if (target is not Game g) return;
            var load = g == Selected ? Task.CompletedTask : Select(g);
            Editor.Visibility = Visibility.Visible;
            await load;
        };
        images.Click += (_, _) => { if (target is Game g) PickCover(g); };
        delete.Click += (_, _) => { if (target is Game g) RemoveGame(g); };
    }

    private void RemoveGame(Game g)
    {
        _games.Remove(g);
        Manual.Remove(g);
        History.Remove(g);
        if (Selected == g) _ = Select(null);
        // Kaldırılan oyun taramada geri gelmesin.
        if (Scanner.Key(g).Length > 0) { Settings.Current.Ignored.Add(Scanner.Key(g)); Settings.Current.Save(); }
        GameStore.Save(_games);
        _tracker.Restart();
        BuildCollections();
        UpdateDashboard();
    }

    private Game? _heroGame;

    // Arka plan görseli: üzerine gelinen oyunun büyük görseli koyu zemine doğru solar.
    private void ShowHero(Game? g)
    {
        if (g == _heroGame) return;
        _heroGame = g;
        if (g is not null)
        {
            try { var uri = g.HeroImage; HeroBrush.ImageSource = uri is null ? null : new BitmapImage(new Uri(uri, UriKind.Absolute)); }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException or NotSupportedException or FormatException) { HeroBrush.ImageSource = null; }
        }
        HeroBack.BeginAnimation(OpacityProperty, new DoubleAnimation(g is null ? 0 : 1, TimeSpan.FromMilliseconds(g is null ? 180 : 220)));
    }

    private static ListBoxItem? ItemAt(DependencyObject? d)
    {
        // Metin gibi görsel olmayan öğelerde VisualTreeHelper hata verir.
        while (d is not null and not ListBoxItem)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private static Game? GameAt(DependencyObject? d) => ItemAt(d)?.DataContext as Game;

    // Fareyle üzerinde gezilen kartı hafifçe büyütür, eğer; yumuşak bir ışık yansıması ve gölge ekler.
    private ListBoxItem? _tiltItem;
    private ScaleTransform? _tiltScale;
    private SkewTransform? _tiltSkew;
    private TranslateTransform? _tiltShift;
    private DropShadowEffect? _tiltShadow;
    private Border? _tiltGlare;
    private RadialGradientBrush? _tiltGlareBrush;

    private static DoubleAnimation Ease(double to, double ms) =>
        new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };

    private static FrameworkElement? FindTag(DependencyObject parent, string tag)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement fe && Equals(fe.Tag, tag)) return fe;
            if (FindTag(child, tag) is FrameworkElement found) return found;
        }
        return null;
    }

    private void TiltCard(DependencyObject? source)
    {
        var item = ItemAt(source);
        if (item == null || !ReferenceEquals(item, _tiltItem))
        {
            ResetTilt();
            if (item == null) return;
            _tiltItem = item;
            _tiltScale = new ScaleTransform(1, 1);
            _tiltSkew = new SkewTransform(0, 0);
            _tiltShift = new TranslateTransform(0, 0);
            var group = new TransformGroup();
            group.Children.Add(_tiltScale);
            group.Children.Add(_tiltSkew);
            group.Children.Add(_tiltShift);
            item.RenderTransformOrigin = new Point(0.5, 0.5);
            item.RenderTransform = group;
            _tiltShadow = new DropShadowEffect
            {
                BlurRadius = 14, ShadowDepth = 3, Direction = 270, Color = Colors.Black, Opacity = 0
            };
            _tiltShadow.BeginAnimation(DropShadowEffect.OpacityProperty, Ease(0.28, 160));
            item.Effect = _tiltShadow;
            _tiltGlare = FindTag(item, "Glare") as Border;
            if (_tiltGlare != null)
            {
                // Fare konumunu izleyen yumuşak, düşük yoğunluklu ışık lekesi.
                _tiltGlareBrush = new RadialGradientBrush
                {
                    RadiusX = 0.8, RadiusY = 0.8, Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(0x2E, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(0x12, 255, 255, 255), 0.45),
                        new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 1)
                    }
                };
                _tiltGlare.Background = _tiltGlareBrush;
                _tiltGlare.BeginAnimation(UIElement.OpacityProperty, Ease(0.7, 200));
            }
        }
        if (_tiltScale == null || _tiltSkew == null || _tiltShift == null) return;
        var p = Mouse.GetPosition(item);
        var nx = item.ActualWidth > 0 ? Math.Clamp(p.X / item.ActualWidth * 2 - 1, -1, 1) : 0;
        var ny = item.ActualHeight > 0 ? Math.Clamp(p.Y / item.ActualHeight * 2 - 1, -1, 1) : 0;
        // Referans uygulamadaki gibi yumuşak: en çok 1,2° eğilme, %2 büyüme ve 2 px kalkma.
        _tiltScale.ScaleX = _tiltScale.ScaleY = 1.02;
        _tiltSkew.AngleX = ny * 1.2;
        _tiltSkew.AngleY = -nx * 1.2;
        _tiltShift.X = nx * 1.5;
        _tiltShift.Y = -2;
        if (_tiltGlareBrush != null && _tiltGlare != null && _tiltGlare.ActualWidth > 0 && _tiltGlare.ActualHeight > 0)
        {
            // Işık, kapağın içinde farenin olduğu yeri yumuşakça aydınlatır.
            var center = new Point((nx + 1) / 2, (ny + 1) / 2);
            _tiltGlareBrush.Center = center;
            _tiltGlareBrush.GradientOrigin = center;
        }
    }

    // Karttan ayrılınca yumuşakça eski hâline döner.
    private void ResetTilt()
    {
        if (_tiltItem is not ListBoxItem item) return;
        var group = item.RenderTransform;
        var scale = _tiltScale;
        var skew = _tiltSkew;
        var shift = _tiltShift;
        var shadow = _tiltShadow;
        var glare = _tiltGlare;
        _tiltItem = null;
        _tiltScale = null;
        _tiltSkew = null;
        _tiltShift = null;
        _tiltShadow = null;
        _tiltGlare = null;
        _tiltGlareBrush = null;
        if (glare != null) glare.BeginAnimation(UIElement.OpacityProperty, Ease(0, 200));
        if (scale == null || skew == null || shift == null || shadow == null) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(1, 200));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(1, 200));
        skew.BeginAnimation(SkewTransform.AngleXProperty, Ease(0, 200));
        skew.BeginAnimation(SkewTransform.AngleYProperty, Ease(0, 200));
        shift.BeginAnimation(TranslateTransform.XProperty, Ease(0, 200));
        var back = Ease(0, 200);
        back.Completed += (_, _) =>
        {
            // Bu arada kart yeniden seçildiyse yeni dönüşüme dokunma.
            if (ReferenceEquals(item.RenderTransform, group))
            {
                item.RenderTransform = Transform.Identity;
                item.Effect = null;
            }
        };
        shift.BeginAnimation(TranslateTransform.YProperty, back);
        var fade = Ease(0, 200);
        fade.Completed += (_, _) => { if (ReferenceEquals(item.Effect, shadow)) item.Effect = null; };
        shadow.BeginAnimation(DropShadowEffect.OpacityProperty, fade);
    }

    private void Watch(Game g) => g.PropertyChanged += (sender, e) =>
    {
        QueueSave();
        if (e.PropertyName is nameof(Game.AppId) or nameof(Game.SavePath)) { _tracker?.Restart(); _ = UpdateProgress((Game)sender!); }
        if (e.PropertyName is nameof(Game.Name) or nameof(Game.AppId)) _ = MatchExe((Game)sender!);
        if (e.PropertyName == nameof(Game.AppId) && Selected == sender) _ = Load((Game)sender!);
        if (e.PropertyName == nameof(Game.ExePath) && _sortTag == "Installed") RefreshViewIfChanged();
        if (e.PropertyName == nameof(Game.AppId)) _ = ResolveArt((Game)sender!);
        if (e.PropertyName is nameof(Game.Unlocked) or nameof(Game.Total) or nameof(Game.Seconds)) UpdateHeader();
        if (e.PropertyName == nameof(Game.Collection)) { BuildCollections(); _view.Refresh(); }
    };

    private void Add()
    {
        var dialog = new OpenFileDialog { Filter = "EXE|*.exe" };
        if (WithMainBlurred(() => dialog.ShowDialog()) != true) return;
        var exe = dialog.FileName;
        Search.Clear();
        var game = _games.FirstOrDefault(g => g.ExePath.Equals(exe, StringComparison.OrdinalIgnoreCase));
        var appId = game is null ? Game.FindAppId(exe) : "";
        // Kayıtlardan exe'siz eklenmiş aynı oyun varsa ikinci kart açılmaz, exe ona bağlanır.
        if (game is null && appId.Length > 0 && _games.FirstOrDefault(g => g.AppId == appId && !Installed(g)) is Game known)
        {
            game = known;
            game.ExePath = exe;
            _tracker.Restart();
        }
        if (game is null)
        {
            game = new Game { ExePath = exe, Name = Path.GetFileNameWithoutExtension(exe), AppId = appId };
            Watch(game);
            _games.Add(game);
            _ = ResolveArt(game);
            GameStore.Save(_games);
            _tracker.Restart();
            _ = UpdateProgress(game);
            UpdateDashboard();
        }
        if (Settings.Current.Ignored.Remove(Scanner.Key(game))) Settings.Current.Save();
        _ = Select(game);
        if (game.AppId.Length == 0) _ = FindId(game);
    }

    private void Insert(Game game)
    {
        Watch(game);
        _games.Add(game);
        GameStore.Save(_games);
        UpdateDashboard();
        _ = ResolveArt(game);
    }

    private static async Task FindId(Game g)
    {
        if (await Scanner.SearchAsync(g.Name) is string id && g.AppId.Length == 0) g.AppId = id;
    }

    private static async Task FillName(Game g)
    {
        if (await Scanner.NameAsync(g.AppId) is string name) g.Name = name;
    }

    // Adı henüz alınamamış oyun: listede AppID görünür.
    private static bool Unnamed(Game g) => g.AppId.Length > 0 && (g.Name.Length == 0 || g.Name == g.AppId);

    // Açılışta: yarıda kesilen taramadan AppID ile kalan oyunlar adlandırılır.
    // Görsel araması ada göre de yapıldığı için adlardan sonra başlar.
    private bool HasPendingSetup()
    {
        static bool Remote(string u) => u.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        return _games.Any(g => Unnamed(g)
            || ((g.CoverUrl.Length == 0 || g.BannerUrl.Length == 0 || g.HeroUrl.Length == 0
                || Remote(g.CoverUrl) || Remote(g.BannerUrl) || Remote(g.HeroUrl))
                && !(g.ArtTried is DateTime tried && DateTime.UtcNow - tried < TimeSpan.FromDays(1))));
    }

    private async Task ResumeSetupWithProgressAsync()
    {
        if (_scanning) return;
        _scanning = true;
        ScanStateChanged?.Invoke(true);
        ScanProgressWindow? window = null;
        var owner = Window.GetWindow(this);
        // Tepside (--tray) başlarken pencere hiç gösterilmemiştir: ilerleme penceresi açılmadan sessizce çalışılır.
        if (owner is { IsVisible: true })
        {
            window = new ScanProgressWindow { Owner = owner };
            window.Report(0, L.I["Scanning"]);
            if (owner.Content is UIElement content)
                content.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 10, KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            owner.IsEnabled = false;
            window.Show();
        }
        void Report(double percent, string? detail = null) => window?.Report(percent, detail);
        bool Stopped() => window?.IsCancelled == true;
        try
        {
            var named = _games.Where(Unnamed).ToList();
            for (var i = 0; i < named.Count && !Stopped(); i++)
            {
                await FillName(named[i]);
                if (!Unnamed(named[i])) named[i].ArtTried = null;
                Report(20.0 * (i + 1) / Math.Max(1, named.Count), named[i].Name);
            }
            if (named.Count > 0) RefreshViewIfChanged();
            Report(20);
            if (!Stopped()) await MatchExes((done, total, name) => Report(20 + 15.0 * done / Math.Max(1, total), name), Stopped);
            Report(35);
            if (!Stopped()) await UpdateAllProgress((done, total, name) => Report(35 + 40.0 * done / Math.Max(1, total), name), Stopped);
            if (!Stopped())
            {
                Report(75);
                await ResolveArtsAsync((done, total, name) => Report(75 + 24.0 * done / Math.Max(1, total), name), Stopped, startup: true);
            }
            GameStore.Save(_games);
            if (Stopped()) Log.Info("Açılış yapılandırması iptal edildi");
            else Report(100);
        }
        catch (Exception e) { Log.Error("Açılış yapılandırması başarısız", e); }
        finally
        {
            window?.Finish();
            if (window != null && owner != null)
            {
                if (owner.Content is UIElement content2) content2.Effect = null;
                owner.IsEnabled = true;
            }
            _scanning = false;
            ScanStateChanged?.Invoke(false);
        }
    }

    // Exe yolu boş ya da geçersiz olan oyunun exe'sini izlenen klasörlerde bulur.
    private async Task MatchExe(Game g, FolderIndex? index = null)
    {
        if (g.ExePath.Length > 0 && File.Exists(g.ExePath)) return;
        if (g.Name.Length == 0) return;
        var lookup = g.Name == g.AppId ? "" : g.Name; // ad henüz bilinmiyorsa AppID ile aranır
        if (lookup.Length == 0 && !uint.TryParse(g.AppId, out _)) return;
        var exe = await Task.Run(() => Scanner.FindExeFor(lookup, g.AppId, index));
        if (exe == null) return;
        g.ExePath = exe;
        _tracker?.Restart();
        GameStore.Save(_games);
        Log.Info($"Exe bulundu: {g.Name} = {exe}");
    }

    private async Task MatchExes(Action<int, int, string>? progress = null, Func<bool>? stop = null)
    {
        var list = _games.ToList();
        var index = new FolderIndex(); // klasörler bu turda bir kez gezilir
        for (var i = 0; i < list.Count && stop?.Invoke() != true; i++)
        {
            await MatchExe(list[i], index);
            progress?.Invoke(i + 1, list.Count, list[i].Name);
        }
    }

    // Ayarlardaki düğmeler ve boş ekranın düğmesi taramayı buradan başlatır.
    public void ScanAll() => Import(() => Scanner.FromSaves().Concat(Scanner.FromWatched()).ToList(), true);

    public void ScanFolder()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() != true) return;
        // Seçilen klasör izlenen klasörlere eklenir; sonraki taramalarda exe ve oyun bulunur.
        if (!Settings.Current.Folders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            Settings.Current.Folders.Add(dialog.FolderName);
            Settings.Current.Save();
        }
        Import(() => Scanner.FromFolder(dialog.FolderName));
    }

    public void AddGame() => Add();

    private bool _scanning;

    // Tarama arka planda çalışır, arayüz donmaz. progress: işlemler bitene kadar ilerleme penceresi açılır.
    private async void Import(Func<List<Game>> scan, bool progress = false, bool quick = false)
    {
        if (_scanning) return;
        _scanning = true;
        ScanStateChanged?.Invoke(true);
        if (!quick) Status.Text = L.I["Scanning"]; // açılış taraması sessizdir
        ScanProgressWindow? window = null;
        var owner = Window.GetWindow(this);
        if (progress)
        {
            window = new ScanProgressWindow { Owner = owner };
            window.Report(0, L.I["Scanning"]);
            // Arka plan bulanıklaştırılır; işlem bitene kadar fare ve klavye arka planda etkisiz kalır.
            if (owner?.Content is UIElement content)
                content.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 10, KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            if (owner != null) owner.IsEnabled = false;
            window.Show();
        }
        void Report(double percent, string? detail = null) => window?.Report(percent, detail);
        bool Stopped() => window?.IsCancelled == true;
        try
        {
            Report(3);
            var added = new List<Game>();
            var changed = false;
            foreach (var found in await Task.Run(scan))
            {
                if (Settings.Current.Ignored.Contains(Scanner.Key(found))) continue;
                var same = _games.FirstOrDefault(g => Scanner.Key(g) == Scanner.Key(found));
                if (same == null) { Insert(found); added.Add(found); }
                else if (same.ExePath.Length == 0 && found.ExePath.Length > 0) { same.ExePath = found.ExePath; changed = true; }
            }
            // Açılışta yeni bir şey bulunmadıysa kayıtlar ve liste baştan kurulmaz.
            if (!quick || changed || added.Count > 0)
            {
                _tracker.Restart();
                BuildCollections();
            }
            if (!quick || added.Count > 0) Status.Text = $"{added.Count} {L.I["Added"]}";
            Report(12);
            // Elle başlatılan taramada önceki taramadan adsız kalan oyunlar da tamamlanır.
            var named = added.Where(g => g.AppId.Length > 0)
                .Concat(quick ? Enumerable.Empty<Game>() : _games.Where(Unnamed)).Distinct().ToList();
            for (var i = 0; i < named.Count && !Stopped(); i++)
            {
                await FillName(named[i]);
                Report(12 + 18.0 * (i + 1) / Math.Max(1, named.Count), named[i].Name);
            }
            RefreshViewIfChanged();
            Report(30);
            if (quick)
            {
                // Açılış taraması: yalnız yeni eklenen oyunlar için exe ve görsel aranır.
                // Tüm oyunların ilerlemesi ve görselleri açılışta zaten bir kez taranıyor.
                var index = new FolderIndex();
                foreach (var g in added) await MatchExe(g, index);
                foreach (var g in added)
                    try { await LoadMeta(g); } catch (Exception e) { Log.Error($"Görsel arama: {g.Name}", e); }
            }
            else
            {
                if (!Stopped()) await MatchExes((done, total, name) => Report(30 + 10.0 * done / Math.Max(1, total), name), Stopped);
                Report(40);
                if (!Stopped()) await UpdateAllProgress((done, total, name) => Report(40 + 48.0 * done / Math.Max(1, total), name), Stopped);
                if (!Stopped())
                {
                    Report(88);
                    // Yeni ya da görseli eksik oyunların kapak ve arka plan görselleri de burada indirilir.
                    await ResolveArtsAsync((done, total, name) => Report(88 + 11.0 * done / Math.Max(1, total), name), Stopped);
                }
            }
            // İptal edilse de o ana kadar bulunan oyunlar ve ilerlemeler kaydedilir.
            GameStore.Save(_games);
            if (Stopped()) Log.Info("Tarama iptal edildi");
            else Report(100);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Tarama başarısız", e); ThemedDialog.Show(e.Message); }
        finally
        {
            window?.Finish();
            // Arka plan eski haline döner; fare ve klavye yeniden çalışır.
            if (window != null && owner != null)
            {
                if (owner.Content is UIElement content) content.Effect = null;
                owner.IsEnabled = true;
            }
            _scanning = false;
            ScanStateChanged?.Invoke(false);
        }
    }

    // Liste alınamazsa bildirim yine de kimlikle gösterilir.
    private static async Task<Achievement> Find(Game g, string id)
    {
        try
        {
            var lang = Settings.Current.AchLang;
            var request = Task.Run(() => AchievementService.GetOneAsync(g, lang, Settings.Current.ApiKey, id));
            // Ağ yavaşsa bildirim bekletilmez, kimlikle gösterilir.
            if (await Task.WhenAny(request, Task.Delay(4000)) == request && await request is Achievement found) return found;
        }
        catch (Exception e) { Log.Error($"Bildirim başarımı bulunamadı: {id}", e); }
        return new Achievement { Id = id, Name = id };
    }

    // Exe'si kayıtlı ve dosyası var olan oyunlar (tray menüsü için).
    public IEnumerable<Game> PlayableGames() =>
        _games.Where(g => g.ExePath.Length > 0 && File.Exists(g.ExePath)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);

    public bool PlayGame(Game g)
    {
        if (g.ExePath.Length == 0 || !File.Exists(g.ExePath)) { ThemedDialog.Show(L.I["PlayMissing"]); return false; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(g.ExePath)
                { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(g.ExePath) ?? "", Arguments = g.LaunchArgs });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Error($"Oyun başlatılamadı: {g.Name}", e);
            ThemedDialog.Show(L.I["PlayError"]);
            return false;
        }
    }

    private void Play()
    {
        if (Selected is Game g) Play(g);
    }

    private void Play(Game g)
    {
        // Oyun başlamadıysa pencere tepsiye gizlenmez.
        if (!PlayGame(g)) return;
        if (Settings.Current.MinimizeOnPlay && Window.GetWindow(this) is Window window) window.Hide();
    }

    private void FindExe()
    {
        if (Selected is not Game g) return;
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() != true) return;
        var exe = Scanner.LargestExe(dialog.FolderName);
        if (exe == null) { ThemedDialog.Show(L.I["FindExeFail"]); return; }
        g.ExePath = exe;
        GameStore.Save(_games);
        _tracker.Restart();
        ThemedDialog.Show($"{L.I["ExeFound"]}\n{exe}");
    }

    private readonly SemaphoreSlim _metaGate = new(1, 1);

    // Ağdan getirilen meta ve görsel bilgisi; oyun nesnesine arayüz iş parçacığında uygulanır.
    private sealed record ArtData(GameMeta? Meta, string ArtId, string Cover, string Banner, string Hero,
        string LocalCover, string LocalBanner, string LocalHero);

    // Kartlarda görseli olmayan ya da görseli henüz indirilmemiş oyunlar için görsel arar.
    // Açılışta ve "Oyunları bul" sonrasında çağrılır; oyuna tıklamayı beklemez.
    // Ağ işi 4 oyunluk gruplarla paralel yürür; tek yavaş oyun bütün aramayı tıkamaz.
    // startup: görseli yakın zamanda bulunamayan oyun her açılışta yeniden aranmaz (günde bir).
    // "Oyunları bul" ile başlatılan taramada hepsi yeniden denenir.
    private async Task ResolveArtsAsync(Action<int, int, string>? progress = null, Func<bool>? stop = null, bool startup = false)
    {
        static bool Remote(string u) => u.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var list = _games.ToList().Where(g => (g.CoverUrl.Length == 0 || g.BannerUrl.Length == 0 || g.HeroUrl.Length == 0
            || Remote(g.CoverUrl) || Remote(g.BannerUrl) || Remote(g.HeroUrl))
            && !(startup && g.ArtTried is DateTime tried && DateTime.UtcNow - tried < TimeSpan.FromDays(1))).ToList();
        if (list.Count == 0) return;
        // Ağ işi 4 işçiyle paralel yürür; tek yavaş oyun bütün aramayı tıkamaz. İptalde kısa sürede durur.
        var queue = new Queue<Game>(list);
        var done = 0;
        var workers = Enumerable.Range(0, Math.Min(4, list.Count)).Select(async worker =>
        {
            while (stop?.Invoke() != true)
            {
                Game? g = null;
                lock (queue) { if (queue.Count > 0) g = queue.Dequeue(); }
                if (g == null) return;
                ArtData? data = null;
                try
                {
                    // Bir oyun en fazla 15 saniye sürebilir; takılan oyun atlanır, sonraki taramada yeniden denenir.
                    var work = Task.Run(() => FetchArtAsync(g));
                    var started = DateTime.UtcNow;
                    while (!work.IsCompleted && (DateTime.UtcNow - started).TotalSeconds < 15 && stop?.Invoke() != true)
                        await Task.WhenAny(work, Task.Delay(150));
                    if (work.IsCompletedSuccessfully) data = work.Result;
                    else
                    {
                        _ = work.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        if (!work.IsFaulted && stop?.Invoke() != true) Log.Error($"Görsel arama zaman aşımı: {g.Name}", new TimeoutException());
                    }
                }
                catch (Exception e) { Log.Error($"Görsel arama: {g.Name}", e); }
                var n = Interlocked.Increment(ref done);
                await Dispatcher.InvokeAsync(() =>
                {
                    ApplyArt(g, data);
                    if (stop?.Invoke() != true) g.ArtTried = DateTime.UtcNow;
                    progress?.Invoke(n, list.Count, g.Name);
                });
            }
        }).ToList();
        await Task.WhenAll(workers);
        GameStore.Save(_games);
    }

    private async Task ResolveArt(Game g)
    {
        try { await LoadMeta(g); } catch (Exception e) { Log.Error($"Görsel arama: {g.Name}", e); }
    }

    // Ağ işi: oyun nesnesine dokunmaz, arayüz iş parçacığı dışında da çalışabilir.
    private static async Task<ArtData?> FetchArtAsync(Game g)
    {
        static bool Remote(string u) => u.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var isSteam = uint.TryParse(g.AppId, out var id);
        var needMeta = isSteam && g.ShortDescription.Length == 0;
        // Üç görselden biri bile eksikse tamamlanmaya çalışılır; eksik kalan görsel sonraki taramada yeniden aranır.
        var needArt = g.CoverUrl.Length == 0 || g.BannerUrl.Length == 0 || g.HeroUrl.Length == 0;
        var needLocal = Remote(g.CoverUrl) || Remote(g.BannerUrl) || Remote(g.HeroUrl);
        if (!needMeta && !needArt && !needLocal) return null;
        string locCover = "", locBanner = "", locHero = "";
        if (needLocal && !needArt)
        {
            locCover = await IconCache.LocalAsync(g.CoverUrl);
            locBanner = await IconCache.LocalAsync(g.BannerUrl);
            locHero = await IconCache.LocalAsync(g.HeroUrl);
        }
        var artId = isSteam ? id.ToString() : "";
        if (needArt && artId.Length == 0) artId = await Scanner.StoreAppIdAsync(g.Name);
        var meta = (needMeta || needArt) && artId.Length > 0 ? await Scanner.MetaAsync(artId, Settings.Current.AchLang) : null;
        string art = "", cover = "", banner = "", hero = "";
        if (needArt)
        {
            (art, cover, banner, hero) = await Scanner.ResolveArtAsync(g.Name, artId, Settings.Current.EffectiveSgdbKey,
                meta?.Header ?? "", meta?.Hero ?? "", meta?.Capsule ?? "");
            // Görselleri paralel indir: kartlar diskten hızlı ve güvenilir yüklenir.
            var urls = await Task.WhenAll(
                IconCache.LocalAsync(cover, urgent: true), IconCache.LocalAsync(banner, urgent: true), IconCache.LocalAsync(hero, urgent: true));
            (cover, banner, hero) = (urls[0], urls[1], urls[2]);
        }
        return new ArtData(meta, art, cover, banner, hero, locCover, locBanner, locHero);
    }

    // Ağdan gelen sonucu oyun nesnesine uygular (yalnızca arayüz iş parçacığında çağrılır).
    private void ApplyArt(Game g, ArtData? d)
    {
        if (d == null) return;
        if (d.Meta != null && g.ShortDescription.Length == 0)
        {
            g.ShortDescription = d.Meta.Description; g.Genres = d.Meta.Genres; g.Developer = d.Meta.Developer;
            g.Publisher = d.Meta.Publisher; g.ReleaseDate = d.Meta.ReleaseDate; g.Website = d.Meta.Website;
            g.Screenshots = d.Meta.Screenshots.ToList();
        }
        if (d.ArtId.Length > 0) g.ArtId = d.ArtId;
        if (d.Cover.Length > 0) g.CoverUrl = d.Cover;
        if (d.Banner.Length > 0) g.BannerUrl = d.Banner;
        if (d.Hero.Length > 0) g.HeroUrl = d.Hero;
        if (d.LocalCover.Length > 0) g.CoverUrl = d.LocalCover;
        if (d.LocalBanner.Length > 0) g.BannerUrl = d.LocalBanner;
        if (d.LocalHero.Length > 0) g.HeroUrl = d.LocalHero;
        // Eksik kalan geniş görsel ve kahraman görseli kapağın kopyasıyla doldurulur; kart boş görünmez.
        if (g.BannerUrl.Length == 0 && g.CoverUrl.Length > 0) g.BannerUrl = g.CoverUrl;
        if (g.HeroUrl.Length == 0 && g.BannerUrl.Length > 0) g.HeroUrl = g.BannerUrl;
        if (d.Cover.Length > 0 || d.Banner.Length > 0 || d.Hero.Length > 0)
            Log.Info($"Görsel: {g.Name} kapak={g.CoverUrl} başlık={g.BannerUrl}");
        if (Selected == g) ShowMeta(g);
    }

    // Tek oyun için meta ve görsel bilgisini getirir, uygular ve kaydeder.
    private async Task LoadMeta(Game g)
    {
        await _metaGate.WaitAsync();
        try
        {
            var data = await Task.Run(() => FetchArtAsync(g));
            if (data == null) return;
            ApplyArt(g, data);
            GameStore.Save(_games);
        }
        finally { _metaGate.Release(); }
    }

    private void ShowMeta(Game g)
    {
        var parts = new[] { g.Developer, g.Publisher, g.Genres, g.ReleaseDate }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        Meta.Text = string.Join("   ·   ", parts);
        Meta.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        About.Text = g.ShortDescription;
        About.Visibility = g.ShortDescription.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Gallery.ItemsSource = g.Screenshots;
        Gallery.Visibility = g.Screenshots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Galeri resmine tıklayınca tam boy görüntüsü tarayıcıda açılır.
    private void GalleryClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string url } || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Error("Galeri resmi açılamadı", ex); }
    }

    // Trophy Mode: tüm başarımlar açılınca Platinum bildirimi.
    private async Task PlatinumCheck(Game g)
    {
        if (!Settings.Current.TrophyMode) return;
        try
        {
            var lang = Settings.Current.AchLang;
            var schema = await Task.Run(() => AchievementService.GetAsync(g, lang, Settings.Current.ApiKey));
            // Liste alınamadıysa yalnız açılanlar bilinir; bu "hepsi açıldı" demek değildir.
            if (schema.Count == 0) return;
            var list = Tracker.Merge(schema, g);
            if (list.Any(a => !a.Unlocked)) return;
            await Task.Delay(800);
            Toast.PlaySound();
            Toast.Show(new Achievement { Id = "", Name = g.Name, Description = L.I["PlatinumText"], Icon = g.Cover }, L.I["PlatinumHeader"]);
        }
        catch (Exception e) { Log.Error($"Platinum bildirimi: {g.Name}", e); }
    }

    // Başarım listesinde sağ tık: manuel aç, kilitle ya da işareti sil.
    private void SetupAchievementMenu()
    {
        // Oyun görselindeki sağ tık menüsüyle aynı görünüm.
        var menu = new ContextMenu { Style = (Style)FindResource("CardMenu") };
        var mark = new MenuItem();
        var lockItem = new MenuItem();
        var clear = new MenuItem { Tag = "Last" };
        menu.Items.Add(mark); menu.Items.Add(lockItem); menu.Items.Add(clear);
        foreach (var item in new[] { mark, lockItem, clear }) item.Style = (Style)FindResource("CardItem");
        AchList.ContextMenu = menu;
        AchList.ContextMenuOpening += (_, e) =>
        {
            _contextAchievement = (ItemsControl.ContainerFromElement(AchList, e.OriginalSource as DependencyObject) as ListBoxItem)?.DataContext as Achievement;
            if (_contextAchievement == null || Selected == null) { e.Handled = true; return; }
            mark.Header = L.I["MarkUnlocked"];
            lockItem.Header = L.I["MarkLocked"];
            clear.Header = L.I["MarkClear"];
            mark.Visibility = _contextAchievement.Unlocked ? Visibility.Collapsed : Visibility.Visible;
            lockItem.Visibility = _contextAchievement.Unlocked ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = Manual.For(Selected).ContainsKey(_contextAchievement.Id) ? Visibility.Visible : Visibility.Collapsed;
            // En alttaki görünen seçeneğin altında ayraç çizilmez.
            mark.Tag = lockItem.Tag = clear.Visibility == Visibility.Visible ? null : "Last";
        };
        mark.Click += (_, _) => SetManual(true);
        lockItem.Click += (_, _) => SetManual(false);
        clear.Click += (_, _) => ClearManual();
    }

    private void SetManual(bool unlocked)
    {
        if (Selected is not Game g || _contextAchievement is not Achievement a || a.Id.Length == 0) return;
        Manual.Set(g, a.Id, unlocked);
        if (!unlocked) _tracker.Forget(g, a.Id);
        _tracker.Silence(g);
        Render(g);
        _ = UpdateProgress(g);
    }

    private void ClearManual()
    {
        if (Selected is not Game g || _contextAchievement is not Achievement a) return;
        Manual.Clear(g, a.Id);
        _tracker.Silence(g); // işareti silmek "yeni açıldı" bildirimi üretmez
        _tracker.Check(g);
        Render(g);
        _ = UpdateProgress(g);
    }

    // Bir pencere/dialog açıkken ana pencere bulanıklaşır ve etkisiz kalır; kapanınca eski haline döner.
    private T? WithMainBlurred<T>(Func<T> show)
    {
        var owner = Window.GetWindow(this);
        if (owner == null) return show();
        if (owner.Content is UIElement content)
            content.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 10, KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        owner.IsEnabled = false;
        try { return show(); }
        finally
        {
            if (owner.Content is UIElement c) c.Effect = null;
            owner.IsEnabled = true;
        }
    }

    // "Kapak seç": kaynak seçilen pencerede görsel seçilir; seçilen görsel kapak olur.
    private void PickCover(Game g)
    {
        var picker = new CoverPicker(g) { Owner = Window.GetWindow(this) };
        if (WithMainBlurred(() => picker.ShowDialog()) == true && picker.Chosen.Length > 0)
        {
            // Dikey ve yatay kapak ayrı saklanır; seçilen tür değişir.
            if (picker.Target == "Banner") g.CustomBanner = picker.Chosen;
            else g.CustomCover = picker.Chosen;
            GameStore.Save(_games);
        }
    }
}
