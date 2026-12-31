using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Checkpoint;

public sealed class L : INotifyPropertyChanged
{
    public static L I { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly Dictionary<string, (string Tr, string En)> Texts = new()
    {
        ["Settings"] = ("Ayarlar", "Settings"),
        ["Language"] = ("Dil", "Language"),
        ["FromSystem"] = ("Sistem", "System"),
        ["WinStyle"] = ("Görünüm stili", "Window style"),
        ["WinStyleD"] = ("Windows 10 keskin, Windows 11 yumuşak köşeli.", "Windows 10 has sharp corners, Windows 11 rounded."),
        ["DataDir"] = ("Veri klasörü", "Data folder"),
        ["Achievements"] = ("Başarımlar", "Achievements"),
        ["Loading"] = ("Yükleniyor…", "Loading…"),
        ["NoAch"] = ("Başarım bulunamadı. AppID'yi ve Ayarlar'daki Steam API anahtarını kontrol edin.", "No achievements found. Check the AppID and the Steam API key in Settings."),
        ["FetchError"] = ("Başarımlar alınamadı", "Could not fetch achievements"),
        ["SaveDir"] = ("Kayıt klasörü", "Save folder"),
        ["SoundFile"] = ("WAV seç", "Choose WAV"),
        ["CustomFile"] = ("Özel dosya", "Custom file"),
        ["Seconds"] = ("{0} sn", "{0} s"),
        ["Test"] = ("Test bildirimi", "Test notification"),
        ["Exit"] = ("Çıkış", "Exit"),
        ["AutoStart"] = ("Windows ile başlat", "Start with Windows"),
        ["KeyError"] = ("Bu kısayol başka bir programda kullanılıyor.", "This hotkey is used by another program."),
        ["Night"] = ("Gece", "Night"),
        ["Navy"] = ("Lacivert", "Navy"),
        ["Backup"] = ("Yedekle", "Back up"),
        ["Restore"] = ("Yedekten Yükle", "Restore"),
        ["Done"] = ("Yedek hazır.", "Backup created."),
        ["Restored"] = ("Yedek yüklendi. Program kapanacak, yeniden açın.", "Backup restored. The app will close; open it again."),
        ["ScanFolder"] = ("Klasör tara", "Scan folder"),
        ["Added"] = ("oyun eklendi", "games added"),
        ["All"] = ("Tümü", "All"),
        ["Collection"] = ("Koleksiyon adı", "Collection name"),
        ["StatGames"] = ("Oyunlar", "Games"),
        ["StatPerfect"] = ("Mükemmel oyunlar", "Perfect games"),
        ["StatAvg"] = ("Ortalama tamamlama", "Average completion"),
        ["ProgressNotify"] = ("İlerleme bildirimi", "Progress notifications"),
        ["PlayNotify"] = ("Oyun başlama ve süre bildirimi", "Game start and playtime notifications"),
        ["NowPlaying"] = ("Şimdi oynanıyor", "Now playing"),
        ["YouPlayed"] = ("{0} dakika oynadın", "You played {0} minutes"),
        ["Done1"] = ("Açıldı", "Unlocked"),
        ["Locked"] = ("Kilitli", "Locked"),
        ["Unlocked"] = ("Açılan", "Unlocked"),
        ["ByRarity"] = ("Nadirlik", "Rarity"),
        ["ByDate"] = ("Son açılan", "Recent"),
        ["Default"] = ("Varsayılan", "Default"),
        ["Playtime"] = ("Oynama süresi", "Playtime"),
        ["HourShort"] = ("sa", "h"),
        ["MinuteShort"] = ("dk", "min"),
        ["LastPlayed"] = ("Son oynanma", "Last played"),
        ["Edit"] = ("Yapılandırma", "Configure"),
        ["Refresh"] = ("Yenile", "Refresh"),
        ["GameName"] = ("Oyun adı", "Game name"),
        ["Scanning"] = ("Oyunlar aranıyor…", "Scanning…"),
        ["BuildingConfigs"] = ("Yapılandırmalar oluşturuluyor…", "Building configs…"),
        ["CancelScan"] = ("İptal", "Cancel"),
        ["Cancelling"] = ("İptal ediliyor…", "Cancelling…"),
        ["Search"] = ("Ara", "Search"),
        ["Cover"] = ("Kapak seç", "Choose cover"),
        ["CoverPickerD"] = ("Önce dikey ya da yatay kapağı seç, sonra kaynağı seçip bir görsele tıkla; kapak hemen değişir.", "First pick vertical or wide cover, then pick a source and click an image; the cover changes right away."),
        ["CoverType"] = ("Kapak türü", "Cover type"),
        ["TallCover"] = ("Dikey kapak", "Vertical cover"),
        ["WideCover"] = ("Yatay kapak", "Wide cover"),
        ["LocalFile"] = ("Gözat", "Browse"),
        ["NoImages"] = ("Bu kaynakta görsel bulunamadı.", "No images found in this source."),
        ["ImageCount"] = ("{0} görsel", "{0} images"),
        ["Downloading"] = ("İndiriliyor…", "Downloading…"),
        ["DownloadFail"] = ("Görsel indirilemedi.", "Could not download the image."),
        ["MenuEdit"] = ("Düzenle", "Edit"),
        ["MenuImages"] = ("Görseller", "Images"),
        ["MenuDelete"] = ("Sil", "Delete"),
        ["Remove"] = ("Kaldır", "Remove"),
        ["Library"] = ("Oyunlar", "Games"),
        ["LibraryD"] = ("Oyunları bul, klasör tara ya da exe seçerek oyun ekle.", "Find games, scan a folder or add a game by choosing its exe."),
        ["Sort"] = ("Sırala", "Sort"),
        ["ViewWide"] = ("Yatay kapaklar", "Wide covers"),
        ["ViewTall"] = ("Dikey kapaklar", "Tall covers"),
        ["Scan"] = ("Oyunları bul", "Find games"),
        ["Add"] = ("Oyun ekle", "Add game"),
        ["Empty"] = ("Henüz oyun yok", "No games yet"),
        ["EmptyHint"] = ("Aşağıdaki düğmeye basın; bilgisayarınızdaki emülatör kayıt klasörleri taranır. Bulunmayan oyunu \"Oyun ekle\" ile exe dosyasını seçerek ekleyebilirsiniz.", "Press the button to scan the emulator save folders on this PC. Add anything missing with \"Add game\"."),
        ["ByName"] = ("Ada göre", "By name"),
        ["ByProgress"] = ("İlerlemeye göre", "By progress"),
        ["BackGames"] = ("←  Oyunlar", "←  Games"),
        ["General"] = ("Genel", "General"),
        ["Notifications"] = ("Bildirimler", "Notifications"),
        ["Look"] = ("Görünüm", "Appearance"),
        ["LanguageD"] = ("Arayüz ve başarım dili.", "Language of the app and achievements."),
        ["ToTray"] = ("Arka planda çalış", "Run in background"),
        ["ToTrayD"] = ("Pencereyi kapatınca saat yanında çalışmaya devam eder, başarımlar kaçmaz.", "Keeps tracking from the tray after closing the window."),
        ["AutoStartD"] = ("Bilgisayar açılınca Checkpoint da başlar.", "Starts with your PC."),
        ["HotKey"] = ("Oyun içi arayüz kısayolu", "In-game overlay shortcut"),
        ["HotKeyD"] = ("Oyundayken başarım listesini açar.", "Opens the achievement list while playing."),
        ["Controller"] = ("Kontrolcü desteği", "Controller support"),
        ["ControllerD"] = ("Programı ve arayüzü oyun koluyla kullanın.", "Use the app and overlay with a gamepad."),
        ["PadCombo"] = ("Kontrolcü arayüz tuşu", "Controller overlay combo"),
        ["PadComboD"] = ("Bu tuşlar arayüzü açıp kapatır.", "These buttons toggle the overlay."),
        ["Corner"] = ("Bildirim konumu", "Position"),
        ["CornerD"] = ("Bildirimin ekranda çıkacağı köşe.", "Screen corner for notifications."),
        ["TopCenter"] = ("Üst orta", "Top center"),
        ["BottomCenter"] = ("Alt orta", "Bottom center"),
        ["TopLeft"] = ("Sol üst", "Top left"),
        ["TopRight"] = ("Sağ üst", "Top right"),
        ["BottomLeft"] = ("Sol alt", "Bottom left"),
        ["BottomRight"] = ("Sağ alt", "Bottom right"),
        ["Size"] = ("Boyut", "Size"),
        ["SizeD"] = ("Bildirimin büyüklüğü.", "Notification size."),
        ["Small"] = ("Küçük", "Small"),
        ["Medium"] = ("Orta", "Medium"),
        ["Large"] = ("Büyük", "Large"),
        ["Duration"] = ("Süre", "Duration"),
        ["DurationD"] = ("Ekranda kalma süresi (3–7 saniye).", "How long it stays (3–7 seconds)."),
        ["GLang"] = ("Dil", "Language"),
        ["GApp"] = ("Uygulama davranışı", "App behavior"),
        ["GGames"] = ("Oyun ekleme ve tarama", "Adding and scanning games"),
        ["GInput"] = ("Kısayol ve kontrolcü", "Shortcut and controller"),
        ["GSound"] = ("Ses", "Sound"),
        ["GNotify"] = ("Bildirimler", "Notifications"),
        ["GToast"] = ("Bildirim görünümü", "Notification appearance"),
        ["GTest"] = ("Deneme", "Preview"),
        ["GTheme"] = ("Tema ve pencere", "Theme and window"),
        ["GOverlay"] = ("Oyun içi arayüz", "In-game overlay"),
        ["GBackup"] = ("Yedekleme ve veriler", "Backup and data"),
        ["GKeys"] = ("API anahtarları", "API keys"),
        ["GCare"] = ("Bakım", "Maintenance"),
        ["SoundOn"] = ("Ses", "Sound"),
        ["ProgressSound"] = ("İlerleme bildirimi sesi", "Progress notification sound"),
        ["ProgressSoundD"] = ("Kapatınca ilerleme bildirimi sessiz gelir.", "When off, progress notifications are silent."),
        ["SoundOnD"] = ("Başarım açılınca ses çalar; kendi WAV dosyanızı seçebilirsiniz.", "Plays on unlock; you can pick a WAV."),
        ["ProgressNotifyD"] = ("Sayaçlı başarımlar ilerledikçe haber verir (ör. 4/10).", "Notifies counter progress."),
        ["PlayNotifyD"] = ("Oyun açılıp kapandığında bilgi verir.", "Tells you when a game starts and stops."),
        ["TestD"] = ("Ayarlarınızla örnek bir bildirim gösterir.", "Shows a sample notification."),
        ["Theme"] = ("Arka plan", "Background"),
        ["ThemeD"] = ("Koyu tema tonu.", "Dark theme tone."),
        ["Accent"] = ("Vurgu rengi", "Accent color"),
        ["AccentD"] = ("Düğme ve ilerleme çubuklarının rengi.", "Color of buttons and bars."),
        ["SteamKey"] = ("Steam API anahtarı", "Steam API key"),
        ["SteamKeyD"] = ("Gerekli değildir, boş bırakabilirsiniz.", "Optional, can stay empty."),
        ["BackupD"] = ("Ayarlar, oyun listesi, başarım geçmişi, özel kapak ve sesler, kayıtlar tek dosyada.", "Settings, games, achievement history, custom covers and sounds, saves in one file."),
        ["AutoBackup"] = ("Otomatik yedek", "Automatic backup"),
        ["AutoBackupD"] = ("Açıkken seçilen klasöre belirli aralıkla aynı adlı ZIP yedeği yazar; her seferinde üzerine yazar.", "When on, writes a ZIP backup with the same name to the chosen folder at an interval and overwrites it each time."),
        ["AutoBackupFolder"] = ("Klasör seç", "Choose folder"),
        ["AutoFolderNone"] = ("Henüz klasör seçilmedi.", "No folder chosen yet."),
        ["AutoLast"] = ("Son yedek: {0}", "Last backup: {0}"),
        ["AutoNever"] = ("Henüz yedek alınmadı.", "No backup yet."),
        ["AutoHours"] = ("{0} saat", "{0} h"),
        ["AutoDays"] = ("{0} gün", "{0} days"),
        ["DataDirD"] = ("Programın bilgileri sakladığı yer.", "Where the app stores data."),
        ["BackupCat"] = ("Diğer", "Other"),
        ["SaveFolders"] = ("Klasörler", "Folders"),
        ["SaveFoldersD"] = ("Kayıt dosyalarının arandığı klasörler. Zili kapatınca o klasör sessize alınır; yeni klasör ekleyebilirsin.", "Folders where save files are searched. Turn the bell off to mute a folder; you can add new folders."),
        ["Missing"] = ("(Eksik)", "(Missing)"),
        ["MuteSave"] = ("Sessize al", "Mute"),
        ["UnmuteSave"] = ("Sesi aç", "Unmute"),
        ["Log"] = ("Günlük", "Log"),
        ["LogD"] = ("Hatalar ve olaylar bu klasördeki dosyaya yazılır.", "Errors and events are written to a file in this folder."),
        ["LogOpen"] = ("Günlüğü aç", "Open log"),
        ["Volume"] = ("Ses seviyesi", "Sound volume"),
        ["VolumeD"] = ("Başarım sesinin yüksekliği (yüzde 0–100).", "Loudness of the unlock sound (0–100%)."),
        ["ClickOpen"] = ("Tıklayınca başarıma git", "Open achievement on click"),
        ["ClickOpenD"] = ("Bildirime tıklayınca Checkpoint açılır ve o başarım gösterilir.", "Clicking a notification opens Checkpoint at that achievement."),
        ["WinNotify"] = ("Windows bildirimi kullan", "Use Windows notifications"),
        ["WinNotifyD"] = ("Bildirimler Checkpoint penceresi yerine Windows bildirim alanında görünür.", "Show notifications in the Windows notification area instead of a Checkpoint window."),
        ["MuteProgress"] = ("İlerleme bildirimlerini kapat", "Mute progress notifications"),
        ["OverlayPos"] = ("Arayüz konumu", "Overlay position"),
        ["OverlayPosD"] = ("Arayüzün ekranda açılacağı köşe.", "Screen corner where the overlay opens."),
        ["Opacity"] = ("Arayüz opaklığı", "Overlay opacity"),
        ["OpacityD"] = ("Arayüzün saydamlığı (yüzde 10–100).", "Transparency of the overlay (10–100%)."),
        ["OverlaySize"] = ("Arayüz boyutu", "Overlay size"),
        ["OverlaySizeD"] = ("Arayüzün genişliği ve yazı boyutu.", "Width and text size of the overlay."),
        ["OverlayHint"] = ("↑↓ gez · Enter detay · Ctrl+Shift+I tıklama modu · Esc kapat", "↑↓ browse · Enter details · Ctrl+Shift+I click mode · Esc close"),
        ["Play"] = ("Oynat", "Play"),
        ["PlayMissing"] = ("Oyunun exe yolu yok. Düzenle > Exe bul ile seçin.", "No game exe is set. Use Edit > Find exe to choose one."),
        ["PlayError"] = ("Oyun başlatılamadı.", "Could not start the game."),
        ["FindExe"] = ("Exe bul", "Find exe"),
        ["FindExeFail"] = ("Klasörde uygun exe bulunamadı.", "No suitable exe was found in the folder."),
        ["ExeFound"] = ("Oyun exe'si ayarlandı.", "Game exe is set."),
        ["RecentUnlocks"] = ("Son açılanlar", "Recent unlocks"),
        ["MarkUnlocked"] = ("Manuel aç", "Mark as unlocked"),
        ["MarkLocked"] = ("Kilidi kaldır", "Mark as locked"),
        ["MarkClear"] = ("Manuel işareti sil", "Clear manual mark"),
        ["Cut"] = ("Kes", "Cut"),
        ["Copy"] = ("Kopyala", "Copy"),
        ["Paste"] = ("Yapıştır", "Paste"),
        ["Folders"] = ("İzlenen klasörler", "Watched folders"),
        ["FolderAdd"] = ("Klasör ekle", "Add folder"),
        ["FolderClear"] = ("Temizle", "Clear"),
        ["FolderNone"] = ("Henüz klasör eklenmedi.", "No folders added yet."),
        ["Cache"] = ("Önbellek", "Cache"),
        ["CacheD"] = ("Başarım listeleri, ikonlar ve çevrimiçi durumlar burada tutulur.", "Achievement lists, icons and online states are kept here."),
        ["CacheClear"] = ("Önbelleği temizle", "Clear cache"),
        ["CacheSize"] = ("{0} dosya · {1:0.0} MB", "{0} files · {1:0.0} MB"),
        ["CacheConfirm"] = ("Önbellek silinsin mi? Başarım listeleri ve ikonlar yeniden indirilir.", "Clear the cache? Achievement lists and icons will be downloaded again."),
        ["UiScale"] = ("Arayüz ölçeği", "Interface scale"),
        ["UiScaleD"] = ("Pencere, yazılar ve oyun içi arayüzün büyüklüğü.", "Size of the window, text and overlay."),
        ["AchLang"] = ("Başarım dili", "Achievement language"),
        ["AchLangD"] = ("Başarım adları ve açıklamaları bu dilde çekilir.", "Achievement names and descriptions are fetched in this language."),
        ["Auto"] = ("Otomatik", "Automatic"),
        ["ShowHidden"] = ("Gizli başarımların açıklaması", "Hidden achievement descriptions"),
        ["ShowHiddenD"] = ("Gizli başarımların açıklamasını göster.", "Show descriptions of hidden achievements."),
        ["LaunchArgs"] = ("Başlatma argümanları", "Launch arguments"),
        ["MinOnPlay"] = ("Oynat'ta tepsiye küçült", "Minimize to tray on Play"),
        ["MinOnPlayD"] = ("Oyun başlatılınca Checkpoint sistem tepsisine gizlenir.", "Checkpoint hides to the tray after the game starts."),
        ["PreviewName"] = ("Örnek Başarım", "Sample achievement"),
        ["PreviewDesc"] = ("Bu bir önizlemedir. Konum, stil, boyut, süre ve ses ayarların kullanılır.", "This is a preview. Your position, style, size, duration and sound settings are used."),
        ["PreviewHeader"] = ("Checkpoint · önizleme", "Checkpoint · preview"),
        ["PreviewProgress"] = ("İlerleme önizlemesi · 3/10", "Progress preview · 3/10"),
        ["CardSize"] = ("Kart boyutu", "Card size"),
        ["CardSizeD"] = ("Kütüphanedeki oyun kartlarının büyüklüğü.", "Size of game cards in the library."),
        ["ByRecent"] = ("Son oynanan", "Recently played"),
        ["ByInstalled"] = ("Yüklü", "Installed"),
        ["TrophyMode"] = ("Trophy Mode", "Trophy Mode"),
        ["TrophyModeD"] = ("Nadirliğe göre Altın/Gümüş/Bronz rengi; tüm başarımlar açılınca Platinum bildirimi.", "Gold/Silver/Bronze colors by rarity; a Platinum notification when all achievements are unlocked."),
        ["ToastPreset"] = ("Bildirim stili", "Notification style"),
        ["ToastPresetD"] = ("Nadirlik rengi kartta çerçeve olarak ya da başlığın yanında kupa olarak gösterilir.", "Rarity color is shown as a card frame or as a trophy next to the title."),
        ["ShowPercent"] = ("Yüzdeyi göster", "Show percentage"),
        ["ShowPercentD"] = ("Bildirimin sağ altında başarımın nadirlik yüzdesi yazar.", "Shows the achievement's rarity percentage at the bottom right of the notification."),
        ["PresetStroke"] = ("Renk çerçevesi", "Colored frame"),
        ["PresetTrophy"] = ("Kupa simgesi", "Trophy icon"),
        ["PlatinumHeader"] = ("Platinum", "Platinum"),
        ["PlatinumText"] = ("Tüm başarımlar açıldı!", "All achievements unlocked!"),
        ["OverlayScreen"] = ("Arayüz ekranı", "Overlay screen"),
        ["OverlayScreenD"] = ("Arayüzün açılacağı monitör.", "Monitor where the overlay opens."),
        ["SgdbKey"] = ("SteamGridDB API anahtarı (isteğe bağlı)", "SteamGridDB API key (optional)"),
        ["SgdbKeyD"] = ("Boşsa görseller Steam ve GOG'dan alınır. Anahtar girersen eksik görseller SteamGridDB'den de indirilir; anahtarı steamgriddb.com profil ayarlarından ücretsiz alabilirsin.", "If empty, images come from Steam and GOG. With a key, missing images also come from SteamGridDB; get a free key in steamgriddb.com profile settings."),
        ["TestProgress"] = ("İlerleme", "Progress"),
        ["TierGold"] = ("Altın", "Gold"),
        ["TierSilver"] = ("Gümüş", "Silver"),
        ["TierBronze"] = ("Bronz", "Bronze"),
        ["ClickOverlay"] = ("Tıklayınca arayüzü aç", "Open overlay on click"),
        ["ClickOverlayD"] = ("Bildirime tıklayınca ana pencere yerine oyun içi arayüz açılır ve başarım seçilir.", "Clicking a notification opens the in-game overlay at that achievement instead of the main window."),
        ["OverlaySort"] = ("Başarım sıralaması", "Achievement order"),
        ["OverlaySortD"] = ("Açılan başarımlar üstte, seçilen sırayla listelenir.", "Unlocked achievements come first, in the chosen order."),
        ["SortNewest"] = ("En son açılan", "Newest first"),
        ["SortOldest"] = ("İlk açılan", "Oldest first"),
        ["SortRarest"] = ("En nadir", "Rarest first"),
        ["SortName"] = ("Ada göre", "By name"),
        ["OverlayView"] = ("Arayüz görünümü", "Overlay view"),
        ["OverlayViewD"] = ("Arayüzde gösterilecek bilgi.", "Information shown in the overlay."),
        ["ViewFull"] = ("Tam", "Full"),
        ["ViewCompact"] = ("Sade", "Compact"),
        ["ViewUnlocked"] = ("Açılanlar", "Unlocked"),
        ["AccentGold"] = ("Altın", "Gold"),
        ["AccentGreen"] = ("Yeşil", "Green"),
        ["AccentBlue"] = ("Mavi", "Blue"),
        ["AccentRed"] = ("Kırmızı", "Red"),
    };

    private string _lang = "tr";
    public string Lang
    {
        get => _lang;
        set { _lang = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]")); }
    }

    public string this[string key] => _lang == "en" ? Texts[key].En : Texts[key].Tr;
}

public sealed class Settings
{
    // Boşsa Windows'un görüntüleme dili kullanılır.
    public string UiLanguage { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Language => UiLanguage.Length > 0 ? UiLanguage
        : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
    // 0: Windows vurgu rengi, 1-4: elle seçilen renk.
    public int AccentMode { get; set; }
    // 0: Windows sürümüne göre, 1: Windows 10 (keskin), 2: Windows 11 (yumuşak).
    public int WindowStyleMode { get; set; }

    // Kurulu sürüm AppData'ya, portable sürüm exe'nin yanına yazar.
    // Eski ad (Kupa) klasörü varsa veriler yeni klasöre taşınır.
    public static string Dir { get; } = InitDir();

    private static string InitDir()
    {
        bool installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
        string root = installed
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : AppContext.BaseDirectory;
        string old = Path.Combine(root, installed ? "Kupa" : "KupaData");
        string dir = Path.Combine(root, installed ? "Checkpoint" : "CheckpointData");
        if (!Directory.Exists(dir) && Directory.Exists(old))
        {
            try { Directory.Move(old, dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return dir;
    }

    public static Settings Current { get; } = Load();
    public int ToastCorner { get; set; } = 5;
    public bool Sound { get; set; } = true;
    public string SoundFile { get; set; } = "";
    public int SoundPack { get; set; }
    public bool CloseToTray { get; set; } = true;
    public int HotKey { get; set; }
    // Eski sürümlerde sıra Ctrl+Shift+K, Ctrl+Shift+O, F8 idi; başa Shift+Tab eklenince kayıtlı seçim kaymasın.
    public int HotKeyVersion { get; set; }
    public int Theme { get; set; }
    public static bool Frozen { get; set; }
    public HashSet<string> Ignored { get; set; } = new();
    public int ToastScale { get; set; } = 1;
    // Ana pencerenin son kapatıldığındaki boyutu; 0 ise varsayılan boyut kullanılır.
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public int ToastDuration { get; set; } = 5;
    // Eski ayarlarda bu alan 0/1/2 (3/5/8 sn) idi; yeni değer 3–7 saniyedir.
    [System.Text.Json.Serialization.JsonIgnore]
    public int ToastSeconds => ToastDuration is >= 3 and <= 7 ? ToastDuration
        : ToastDuration switch { 0 => 3, 1 => 5, 2 => 7, _ => 5 };
    public bool ProgressNotify { get; set; } = true;
    public bool ProgressSound { get; set; } = true;
    public bool PlayNotify { get; set; } = true;
    public bool Controller { get; set; } = true;
    public int PadCombo { get; set; }
    public string ApiKey { get; set; } = "";
    public int SoundVolume { get; set; } = 100;
    public bool AutoBackup { get; set; }
    public string AutoBackupFolder { get; set; } = "";
    public int AutoBackupHours { get; set; } = 24;
    public DateTime? AutoBackupLast { get; set; }
    public bool ToastClick { get; set; } = true;
    public bool ToastNative { get; set; }
    public int OverlayCorner { get; set; } = 1;
    public int OverlayOpacity { get; set; } = 100;
    public int OverlayScale { get; set; } = 1;
    public List<string> Folders { get; set; } = new() { @"C:\Oyunlar", @"D:\Oyunlar" };
    // Sessize alınan (izlenmeyen) kayıt klasörleri ve kullanıcının eklediği kayıt klasörleri.
    public List<string> MutedSaves { get; set; } = new();
    public List<string> ExtraSaves { get; set; } = new();
    public int UiScale { get; set; } = 1;
    public string AchievementLang { get; set; } = "turkish";
    public bool ShowHidden { get; set; } = true;
    public bool MinimizeOnPlay { get; set; } = true;
    public int CardSize { get; set; } = 1;
    public int CardView { get; set; }
    public bool TrophyMode { get; set; } = true;
    // 0: nadirlik rengi çerçevede, 1: çerçevesiz, başlığın yanında kupa.
    public int ToastPreset { get; set; }
    public bool ShowPercent { get; set; } = true;
    public int OverlayMonitor { get; set; }
    public int OverlayWidth { get; set; }
    public int OverlayHeight { get; set; }
    public int OverlayLeft { get; set; } = int.MinValue;
    public int OverlayTop { get; set; } = int.MinValue;
    public bool ClickOverlay { get; set; }
    public int OverlayView { get; set; }
    public int OverlaySort { get; set; } // 0: en son açılan üstte
    public const string DefaultSgdbKey = "9133585b44405f9c3359640b528d4b08";
    public string SgdbKey { get; set; } = DefaultSgdbKey;
    // Kullanıcı kendi anahtarını girmediyse uygulamayla gelen anahtar kullanılır.
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveSgdbKey => SgdbKey.Trim().Length > 0 ? SgdbKey.Trim() : DefaultSgdbKey;

    // Boşsa arayüz dili kullanılır; değer Steam dil adıdır (turkish, english, german...).
    public string AchLang => AchievementLang.Length > 0 ? AchievementLang : (Language == "tr" ? "turkish" : "english");

    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static bool FirstRun => !File.Exists(FilePath);

    public static Settings Load()
    {
        if (!File.Exists(FilePath)) return new() { HotKeyVersion = 1 };
        var text = AtomicFile.ReadJsonText(FilePath, "Ayarlar okunamadı");
        if (text == null) return new() { HotKeyVersion = 1 };
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(text) ?? new() { HotKeyVersion = 1 };
            // Elle düzenlenmiş dosyadaki boş alanlar açılışı bozmasın.
            s.UiLanguage ??= "";
            s.SoundFile ??= "";
            s.ApiKey ??= "";
            s.AchievementLang ??= "";
            s.SgdbKey ??= "";
            s.AutoBackupFolder ??= "";
            s.Ignored ??= new();
            s.Folders ??= new();
            s.MutedSaves ??= new();
            s.ExtraSaves ??= new();
            s.AutoBackupHours = Math.Clamp(s.AutoBackupHours, 1, 720);
            s.ToastPreset = Math.Clamp(s.ToastPreset, 0, 1);
            // Eski kayıttaki sıra numarasını yeni listeye kaydır (0→1, 1→2, 2→3).
            if (s.HotKeyVersion < 1)
            {
                s.HotKey = Math.Clamp(s.HotKey, 0, 2) + 1;
                s.HotKeyVersion = 1;
            }
            return s;
        }
        catch (JsonException e) { Log.Error("Ayarlar okunamadı", e); return new() { HotKeyVersion = 1 }; }
    }

    public void Save()
    {
        if (Frozen) return;
        try { AtomicFile.Write(FilePath, JsonSerializer.Serialize(this)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Ayarlar yazılamadı", e); }
    }
}

// JSON dosyalarını güvenli yazar: önce geçici dosya, sonra yerine taşıma ve .bak kopyası.
// Bozuk ya da okunamayan dosyada .bak kopyasından okumayı dener.
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir != null) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
        else File.Move(temp, path);
    }

    // İçerik geçerli JSON değilse ya da okunamıyorsa .bak dosyasına bakar.
    public static string? ReadJsonText(string path, string context)
    {
        foreach (var file in new[] { path, path + ".bak" })
        {
            if (!File.Exists(file)) continue;
            try
            {
                var text = File.ReadAllText(file);
                using var _ = JsonDocument.Parse(text);
                // Bozuk asıl dosyanın yerine yedeği geri koy; sonraki kayıt iyi yedeği bozmasın.
                if (file != path)
                {
                    try { File.Copy(file, path, true); }
                    catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { Log.Error($"Yedek geri yazılamadı: {Path.GetFileName(path)}", e2); }
                }
                return text;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                Log.Error($"{context}: {Path.GetFileName(file)}", e);
            }
        }
        return null;
    }
}
