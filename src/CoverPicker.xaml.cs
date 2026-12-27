using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Checkpoint;

// "Kapak seç" penceresi: dikey ya da yatay kapak türü ve kaynak seçilir, görselden biri kapak olur.
public partial class CoverPicker : Window
{
    private readonly Game _game;
    private readonly Dictionary<string, List<CoverSources.Art>> _cache = new();
    private string _source = "All";
    private string _target = "Cover";
    private int _gen;
    private bool _downloading;

    public string Chosen { get; private set; } = "";
    // "Cover": dikey kapak, "Banner": yatay kapak.
    public string Target => _target;

    public CoverPicker(Game game)
    {
        InitializeComponent();
        _game = game;
        // Açılışta o anki kart görünümüne göre tür seçilir.
        _target = Settings.Current.CardView == 1 ? "Banner" : "Cover";
        if (_target == "Banner") TargetWide.IsChecked = true; else TargetTall.IsChecked = true;
        FileButton.Click += (_, _) => PickFile();
        Loaded += (_, _) => _ = LoadAsync("All");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Source_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton { Tag: string source }) return;
        await LoadAsync(source);
    }

    // Tür değişince görseller yeniden istenmez; aynı listeden uygun yönlüler süzülür.
    private void Target_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton { Tag: string target }) return;
        _target = target;
        if (_cache.TryGetValue(_source, out var cached)) Show(cached, ++_gen);
        else _ = LoadAsync(_source);
    }

    // Seçilen kaynağın görsellerini arka planda getirir; eski istek geri dönerse atlanır.
    private async Task LoadAsync(string source)
    {
        _source = source;
        var gen = ++_gen;
        ImageList.Children.Clear();
        if (_cache.TryGetValue(source, out var cached))
        {
            Show(cached, gen);
            return;
        }
        Status.Text = L.I["Loading"];
        var tasks = new List<Task<List<CoverSources.Art>>>();
        if (source is "All" or "Steam") tasks.Add(CoverSources.SteamAsync(_game));
        if (source is "All" or "SteamGridDB") tasks.Add(CoverSources.SteamGridDbAsync(_game));
        if (source is "All" or "GOG") tasks.Add(CoverSources.GogAsync(_game));
        var arts = new List<CoverSources.Art>();
        try
        {
            foreach (var part in await Task.WhenAll(tasks)) arts.AddRange(part);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Log.Error("Kapak görselleri alınamadı", e); }
        if (gen != _gen) return;
        _cache[source] = arts;
        Show(arts, gen);
    }

    // Yönü bilinen görseller türe göre süzülür; yönü bilinmeyenler iki listede de görünür.
    private static bool Fits(CoverSources.Art art, string target)
    {
        if (art.Width == 0 || art.Height == 0) return true;
        return target == "Banner" ? art.Width >= art.Height : art.Height > art.Width;
    }

    private void Show(List<CoverSources.Art> arts, int gen)
    {
        if (gen != _gen) return;
        ImageList.Children.Clear();
        var list = arts.Where(a => Fits(a, _target)).ToList();
        // Kaynak hedef yönde görsel sunmuyorsa (Steam çoğunlukla yatay görsel verir),
        // tüm mevcut görselleri göster; kullanıcı boş liste yerine uygun olanı seçebilsin.
        if (_source == "Steam" && list.Count == 0 && arts.Count > 0) list = arts;
        foreach (var art in list) ImageList.Children.Add(Tile(art));
        Status.Text = list.Count == 0 ? L.I["NoImages"] : string.Format(L.I["ImageCount"], list.Count);
    }

    private Button Tile(CoverSources.Art art)
    {
        var image = new Image { Width = 158, Height = 214, Stretch = Stretch.Uniform, Source = LoadThumb(art.Thumb) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var button = new Button
        {
            Width = 174,
            Height = 230,
            Padding = new Thickness(8),
            Margin = new Thickness(6),
            Background = Application.Current.TryFindResource("Panel") as Brush ?? Brushes.Transparent,
            ToolTip = L.I["Cover"],
            Content = image,
        };
        button.Click += async (_, _) => await ChooseAsync(art);
        return button;
    }

    // Önizleme dosyası bozuksa görsel yüklenmez, döngü kırılmaz.
    private static ImageSource? LoadThumb(string path)
    {
        try { return new System.Windows.Media.Imaging.BitmapImage(new Uri(path, UriKind.Absolute)); }
        catch (Exception e) when (e is NotSupportedException or UriFormatException or IOException) { return null; }
    }

    // Seçilen görseli indirir, veri klasörüne kopyalar ve pencereyi kapatır.
    private async Task ChooseAsync(CoverSources.Art art)
    {
        if (_downloading) return;
        _downloading = true;
        Status.Text = L.I["Downloading"];
        try
        {
            var bytes = await CoverSources.BytesAsync(art.Url);
            if (bytes == null) { Status.Text = L.I["DownloadFail"]; return; }
            var ext = Uri.TryCreate(art.Url, UriKind.Absolute, out var uri) && Path.GetExtension(uri.AbsolutePath) is { Length: > 1 and < 6 } extName
                ? extName.ToLowerInvariant() : ".jpg";
            var temp = Path.Combine(Path.GetTempPath(), $"checkpoint-cover-{Guid.NewGuid():N}{ext}");
            try
            {
                await File.WriteAllBytesAsync(temp, bytes);
                Chosen = LocalAssets.Cover(temp);
            }
            finally
            {
                if (File.Exists(temp))
                    try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (Chosen.Length == 0) { Status.Text = L.I["DownloadFail"]; return; }
            DialogResult = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Log.Error("Kapak indirilemedi", e);
            Status.Text = L.I["DownloadFail"];
        }
        finally { _downloading = false; }
    }

    private void PickFile()
    {
        var dialog = new OpenFileDialog { Filter = "Image|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        Chosen = LocalAssets.Cover(dialog.FileName);
        DialogResult = true;
    }
}
