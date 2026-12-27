using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Checkpoint;

public sealed class Game : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private string _name = "", _appId = "", _customCover = "", _customBanner = "", _savePath = "";

    // Tüm alanlar değişince haber verir: liste, kayıt ve arayüz güncel kalır.
    private string _exePath = "", _launchArgs = "", _eaSet = "", _saveFile = "";
    public string ExePath { get => _exePath; set { if (_exePath == value) return; _exePath = value; Raise(nameof(ExePath)); } }
    public string LaunchArgs { get => _launchArgs; set { if (_launchArgs == value) return; _launchArgs = value; Raise(nameof(LaunchArgs)); } }
    public string EaSet { get => _eaSet; set { if (_eaSet == value) return; _eaSet = value; Raise(nameof(EaSet)); } }
    public string SaveFile { get => _saveFile; set { if (_saveFile == value) return; _saveFile = value; Raise(nameof(SaveFile)); } } // resmi istemci dosyası (spool / gameplay.db)
    private string _shortDescription = "", _genres = "", _developer = "", _publisher = "", _releaseDate = "", _website = "";
    public string ShortDescription { get => _shortDescription; set { if (_shortDescription == value) return; _shortDescription = value; Raise(nameof(ShortDescription)); } }
    public string Genres { get => _genres; set { if (_genres == value) return; _genres = value; Raise(nameof(Genres)); } }
    public string Developer { get => _developer; set { if (_developer == value) return; _developer = value; Raise(nameof(Developer)); } }
    public string Publisher { get => _publisher; set { if (_publisher == value) return; _publisher = value; Raise(nameof(Publisher)); } }
    public string ReleaseDate { get => _releaseDate; set { if (_releaseDate == value) return; _releaseDate = value; Raise(nameof(ReleaseDate)); } }
    public string Website { get => _website; set { if (_website == value) return; _website = value; Raise(nameof(Website)); } }
    private List<string> _screenshots = new();
    public List<string> Screenshots { get => _screenshots; set { if (ReferenceEquals(_screenshots, value)) return; _screenshots = value; Raise(nameof(Screenshots)); } }
    private string _artId = "", _coverUrl = "", _bannerUrl = "", _heroUrl = "";
    // Görseller için kullanılan Steam AppID; asıl AppId boşsa ad aramasıyla bulunur.
    public string ArtId { get => _artId; set { value = (value ?? "").Trim(); if (_artId == value) return; _artId = value; Raise(nameof(ArtId)); Raise(nameof(Cover)); Raise(nameof(Banner)); Raise(nameof(HeroImage)); } }
    public string CoverUrl { get => _coverUrl; set { if (_coverUrl == value) return; _coverUrl = value; Raise(nameof(CoverUrl)); Raise(nameof(Cover)); } }
    public string BannerUrl { get => _bannerUrl; set { if (_bannerUrl == value) return; _bannerUrl = value; Raise(nameof(BannerUrl)); Raise(nameof(Banner)); Raise(nameof(HeroImage)); } }
    public string HeroUrl { get => _heroUrl; set { if (_heroUrl == value) return; _heroUrl = value; Raise(nameof(HeroUrl)); Raise(nameof(HeroImage)); } }
    [JsonIgnore] private string Art => ArtId.Length > 0 ? ArtId : AppId;
    [JsonIgnore] public string? HeroImage => HeroUrl.Length > 0 ? ToUri(HeroUrl) : uint.TryParse(Art, out var id)
        ? SteamArtwork.Candidates(id.ToString(), "library_hero.jpg", BannerUrl).FirstOrDefault() : Banner;
    public string Name { get => _name; set { if (_name == value) return; _name = value; Raise(nameof(Name)); } }
    public string AppId { get => _appId; set { value = (value ?? "").Trim(); if (_appId == value) return; _appId = value; Raise(nameof(AppId)); Raise(nameof(Cover)); Raise(nameof(Banner)); Raise(nameof(HeroImage)); } }
    public string CustomCover { get => _customCover; set { if (_customCover == value) return; _customCover = value; Raise(nameof(CustomCover)); Raise(nameof(Cover)); } }
    public string CustomBanner { get => _customBanner; set { if (_customBanner == value) return; _customBanner = value; Raise(nameof(CustomBanner)); Raise(nameof(Banner)); Raise(nameof(HeroImage)); } }

    public string SavePath { get => _savePath; set { if (_savePath == value) return; _savePath = value; Raise(nameof(SavePath)); } }

    private long _seconds;
    public long Seconds { get => _seconds; set { if (_seconds == value) return; _seconds = value; Raise(nameof(Seconds)); Raise(nameof(Played)); } }
    // Açılışta görseli bulunamayan oyun için son deneme zamanı.
    private DateTime? _artTried;
    public DateTime? ArtTried { get => _artTried; set { if (_artTried == value) return; _artTried = value; Raise(nameof(ArtTried)); } }
    private int _unlocked, _total;
    private string _collection = "";
    public string Collection { get => _collection; set { value = (value ?? "").Trim(); if (_collection == value) return; _collection = value; Raise(nameof(Collection)); } }
    private bool _muteProgress;
    public bool MuteProgress { get => _muteProgress; set { if (_muteProgress == value) return; _muteProgress = value; Raise(nameof(MuteProgress)); } }
    public int Unlocked { get => _unlocked; set { if (_unlocked == value) return; _unlocked = value; RaiseProgress(nameof(Unlocked)); } }
    public int Total { get => _total; set { if (_total == value) return; _total = value; RaiseProgress(nameof(Total)); } }
    [JsonIgnore] public double Percent => Total > 0 ? Unlocked * 100.0 / Total : 0;
    [JsonIgnore] public bool Completed => Total > 0 && Unlocked >= Total;
    [JsonIgnore] public string Progress => Total > 0 ? $"{Unlocked}/{Total}" : "";
    private void RaiseProgress(string name) { Raise(name); Raise(nameof(Percent)); Raise(nameof(Progress)); }

    private DateTime? _lastPlayed;
    public DateTime? LastPlayed { get => _lastPlayed; set { if (_lastPlayed == value) return; _lastPlayed = value; Raise(nameof(LastPlayed)); } }
    [JsonIgnore] public DateTime SortPlayed => LastPlayed ?? DateTime.MinValue;
    [JsonIgnore] public string? Banner => File.Exists(CustomBanner) ? new Uri(CustomBanner, UriKind.Absolute).AbsoluteUri
        : BannerUrl.Length > 0 ? ToUri(BannerUrl)
        : uint.TryParse(Art, out var id) ? SteamArtwork.Candidates(id.ToString(), "header.jpg").FirstOrDefault() : null;

    [JsonIgnore]
    public string Played => Seconds < 60 ? "" : Seconds < 3600 ? $"{Seconds / 60} {L.I["MinuteShort"]}" : $"{Seconds / 3600} {L.I["HourShort"]}";
    public void RefreshPlayed() => Raise(nameof(Played));

    [JsonIgnore] public string? Cover =>
        File.Exists(CustomCover) ? new Uri(CustomCover, UriKind.Absolute).AbsoluteUri
        : CoverUrl.Length > 0 ? ToUri(CoverUrl)
        : uint.TryParse(Art, out var id) ? SteamArtwork.Candidates(id.ToString(), "library_600x900.jpg", BannerUrl).FirstOrDefault()
        : null;

    private static string ToUri(string path) =>
        path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path
        : File.Exists(path) ? new Uri(path, UriKind.Absolute).AbsoluteUri : path;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // Exe'nin yanındaki ya da alt klasöründeki steam_appid.txt dosyasından AppID okur.
    public static string FindAppId(string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
        try
        {
            var file = Directory.EnumerateFiles(dir, "steam_appid.txt", options).FirstOrDefault();
            var text = file is null ? "" : File.ReadLines(file).FirstOrDefault()?.Trim() ?? "";
            return uint.TryParse(text, out _) ? text : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}

public static class GameStore
{
    private static string FilePath => Path.Combine(Settings.Dir, "games.json");

    public static ObservableCollection<Game> Load()
    {
        if (!File.Exists(FilePath) && !File.Exists(FilePath + ".bak")) return new();
        var text = AtomicFile.ReadJsonText(FilePath, "Oyun listesi okunamadı");
        if (text == null) return new();
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new();
            var games = new ObservableCollection<Game>();
            var changed = false;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) { changed = true; continue; }
                // Kaldırılan Epic/Xbox hesap entegrasyonundan kalan kayıtları ve resmi Steam kayıtlarını atla.
                if ((e.TryGetProperty("EpicSandbox", out var es) && es.ValueKind == JsonValueKind.String && (es.GetString() ?? "").Length > 0)
                    || (e.TryGetProperty("XboxTitle", out var xt) && xt.ValueKind == JsonValueKind.String && (xt.GetString() ?? "").Length > 0)) { changed = true; continue; }
                // Tek bozuk kayıt tüm listeyi boşaltmaz; diğer oyunlar korunur.
                try
                {
                    if (e.Deserialize<Game>() is not Game g) { changed = true; continue; }
                    // Elle düzenlenmiş dosyadaki boş alanlar listeyi bozmasın.
                    g.Name ??= ""; g.AppId ??= ""; g.ExePath ??= ""; g.SavePath ??= ""; g.SaveFile ??= "";
                    g.EaSet ??= ""; g.CustomCover ??= ""; g.CustomBanner ??= ""; g.LaunchArgs ??= ""; g.Screenshots ??= new();
                    g.Collection ??= ""; g.ShortDescription ??= ""; g.Genres ??= ""; g.Developer ??= "";
                    g.Publisher ??= ""; g.ReleaseDate ??= ""; g.Website ??= "";
                    g.ArtId ??= ""; g.CoverUrl ??= ""; g.BannerUrl ??= ""; g.HeroUrl ??= "";
                    if (Path.GetFileName(g.SaveFile).StartsWith("UserGameStats_", StringComparison.OrdinalIgnoreCase)) { changed = true; continue; }
                    games.Add(g);
                }
                catch (JsonException ex) { Log.Error("Oyun kaydı okunamadı", ex); changed = true; }
            }
            if (changed) Save(games);
            return games;
        }
        catch (JsonException e) { Log.Error("Oyun listesi okunamadı", e); return new(); }
    }

    public static void Save(IEnumerable<Game> games)
    {
        if (Settings.Frozen) return;
        try { AtomicFile.Write(FilePath, JsonSerializer.Serialize(games)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Oyun listesi yazılamadı", e); }
    }
}
