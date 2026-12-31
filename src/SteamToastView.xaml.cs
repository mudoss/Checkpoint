using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Checkpoint;

public partial class SteamToastView : System.Windows.Controls.UserControl
{
    private readonly bool _isProgress;
    private readonly double _seconds;
    private readonly double? _current;
    private readonly double? _max;

    private static readonly Dictionary<string, (Color Accent, Color Secondary)> Rarities = new()
    {
        ["bronze"] = (Color.FromRgb(0xCD, 0x7F, 0x32), Color.FromRgb(0xB8, 0x73, 0x33)),
        ["silver"] = (Color.FromRgb(0xC8, 0xD0, 0xDC), Color.FromRgb(0x94, 0xA3, 0xB8)),
        ["gold"] = (Color.FromRgb(0xE5, 0xC1, 0x58), Color.FromRgb(0xD4, 0xAF, 0x37)),
    };

    private const string IconTrophy = "M19 5h-2V3H7v2H5c-1.1 0-2 .9-2 2v1c0 2.55 1.92 4.63 4.39 4.94.63 1.5 1.98 2.63 3.61 2.96V19H7v2h10v-2h-4v-3.1c1.63-.33 2.98-1.46 3.61-2.96C19.08 12.63 21 10.55 21 8V7c0-1.1-.9-2-2-2zM5 8V7h2v3.82C5.84 10.4 5 9.3 5 8zm14 0c0 1.3-.84 2.4-2 2.82V7h2v1z";
    private const string IconProgress = "M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm0 18a8 8 0 1 1 8-8 8 8 0 0 1-8 8zm1-13h-2v6l5.25 3.15.75-1.23-4-2.42z";

    public SteamToastView(Achievement a, double? percent, double scale, double seconds, double? current, double? max)
    {
        InitializeComponent();
        // Windows 11'de yumuşak köşeler: içerik (parıltı, simge paneli, alt çubuk) yuvarlak çerçeveye kırpılır.
        Card.SizeChanged += (_, _) => UpdateRoundClip();
        Loaded += (_, _) => UpdateRoundClip();
        _isProgress = percent.HasValue;
        _seconds = seconds;
        _current = current;
        _max = max;
        CardScale.ScaleX = scale;
        CardScale.ScaleY = scale;

        string rarity = RarityOf(a.Percent);
        var accent = Rarities[rarity].Accent;
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();
        var secondaryBrush = new SolidColorBrush(Rarities[rarity].Secondary);
        secondaryBrush.Freeze();
        // Kartın dış çerçevesi ve sol panel ayırıcısı nadirlik rengini kullanır.
        // Stil 1 (kupa simgesi): nadirlik rengi çerçevede değil, başlığın yanındaki kupada.
        bool cup = Settings.Current.ToastPreset == 1;
        Card.BorderBrush = accentBrush;
        Card.BorderThickness = cup ? new Thickness(0) : new Thickness(2);
        IconPanel.BorderBrush = accentBrush;
        if (cup) IconPanel.BorderThickness = new Thickness(0);
        // Alt ilerleme çubuğu yalnız kupa simgesi stilinde görünür.
        BottomTrack.Visibility = cup ? Visibility.Visible : Visibility.Collapsed;

        TitleText.Text = a.Name;
        IconPath.Data = Geometry.Parse(_isProgress ? IconProgress : IconTrophy);
        IconPath.Fill = accentBrush;
        // Başarımın kendi simgesi varsa onu kullan.
        if (!string.IsNullOrWhiteSpace(a.Icon) && TryLoadIcon(a.Icon, out var bmp))
        {
            IconImageBrush.ImageSource = bmp;
            IconImage.Visibility = Visibility.Visible;
            IconPath.Visibility = Visibility.Collapsed;
        }
        else
        {
            IconImage.Visibility = Visibility.Collapsed;
            IconPath.Visibility = Visibility.Visible;
        }
        IconFrame.BorderBrush = accentBrush;
        if (cup)
        {
            IconFrame.BorderThickness = new Thickness(0);
            IconFrame.Effect = null;
            TitleTrophy.Visibility = Visibility.Visible;
            TitleTrophyPath.Fill = accentBrush;
        }
        else IconFrame.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = accent, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.55 };
        // Ayardan kapatıldıysa ya da oran bilinmiyorsa (oyun/Platinum bildirimi) yüzde gizlenir.
        if (Settings.Current.ShowPercent && a.Percent is double rate)
        {
            PercentText.Text = rate.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "%";
            // Uzun açıklama sağ alttaki yüzdeye binmesin; üst/alt pay eşit olduğu için yazılar ortada kalır.
            ContentStack.Margin = new Thickness(16, 28, 16, 28);
        }
        else PercentText.Visibility = Visibility.Collapsed;

        if (_isProgress)
        {
            // İlerleme bildiriminde yüzde yok: nadirlik yüzdesi gizlenir, sayaç "3 / 10" olarak sağ altta yazar.
            // Yazılar pencerenin ortasına hizalanır; Steam simgesi diğer bildirimler gibi sağ üstte kalır.
            PercentText.Visibility = Visibility.Collapsed;
            SteamBadge.Visibility = Visibility.Visible;
            // İlerleme yazıları ve çubuk, dikey ortadan 9 birim aşağıda durur.
            // Alttaki 6 birim pay, uzun açıklamada yazının kenara yapışmasını önler.
            ContentStack.Margin = new Thickness(16, 24, 16, 6);
            int cur = (int)Math.Round(_current ?? percent!.Value);
            int mx = (int)Math.Round(_max ?? 100);
            if (mx < 1) mx = 1;
            if (cur > mx) cur = mx;
            DescText.Visibility = Visibility.Collapsed;
            ProgressBody.Visibility = Visibility.Visible;
            ProgressDesc.Text = a.DisplayDescription;
            double pct = Math.Max(0, Math.Min(100, percent!.Value));
            ProgressPercent.Text = $"{cur} / {mx}";
            ProgressFill.Background = accentBrush;
            BottomBar.Background = accentBrush;
            Ring1.BorderBrush = accentBrush;
            Ring2.BorderBrush = accentBrush;

            // Çubuk genişliği bilinen çubuğun genişliğine göre hesaplanır; pencere boyutu değişirse de doğru kalır.
            ProgressTrack.SizeChanged += (_, e) =>
            {
                if (e.NewSize.Width > 0) ProgressFill.Width = e.NewSize.Width * pct / 100.0;
            };
            Loaded += (_, _) =>
            {
                double w = ProgressTrack.ActualWidth;
                if (w > 0)
                {
                    // animate fill width 0 -> pct%
                    var anim = new DoubleAnimation(0, w * pct / 100.0, TimeSpan.FromSeconds(0.65)) { BeginTime = TimeSpan.FromSeconds(0.2), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                    ProgressFill.BeginAnimation(WidthProperty, anim);
                }
                StartCommonAnimations();
            };
        }
        else
        {
            SteamBadge.Visibility = Visibility.Visible;
            DescText.Text = a.DisplayDescription;
            DescText.Visibility = string.IsNullOrEmpty(a.DisplayDescription) ? Visibility.Collapsed : Visibility.Visible;
            BottomBar.Background = accentBrush;
            Ring1.BorderBrush = accentBrush;
            Ring2.BorderBrush = accentBrush;
            Loaded += (_, _) => StartCommonAnimations();
        }
    }

    // Windows 11 yumuşak, Windows 10 keskin köşeli bildirim çerçevesi.
    private void UpdateRoundClip()
    {
        var r = Theme.Rounded ? 14 : 0;
        Card.Clip = r > 0 && Card.ActualWidth > 0 && Card.ActualHeight > 0
            ? new RectangleGeometry(new Rect(0, 0, Card.ActualWidth, Card.ActualHeight), r, r)
            : null;
    }

    private static bool TryLoadIcon(string icon, out BitmapImage? bmp)
    {
        bmp = null;
        try
        {
            Uri uri;
            if (icon.StartsWith("pack:", StringComparison.OrdinalIgnoreCase) || icon.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                uri = new Uri(icon, UriKind.Absolute);
            // Platinum bildirimi kapağı "file:///..." adresiyle verir.
            else if (Uri.TryCreate(icon, UriKind.Absolute, out var local) && local.IsFile && File.Exists(local.LocalPath))
                uri = local;
            else
                return false;
            bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            // İnternetten hâlâ inen görsel dondurulamaz; inince kendiliğinden görünür.
            if (bmp.CanFreeze) bmp.Freeze();
            return true;
        }
        catch (Exception e) when (e is IOException or UriFormatException or NotSupportedException or InvalidOperationException or FileFormatException)
        {
            Log.Error("Simge yüklenemedi", e);
            bmp = null;
            return false;
        }
    }

    public static string RarityOf(double? percent)
    {
        if (percent is not double p) return "gold";
        bool trophy = Settings.Current.TrophyMode;
        if (trophy) return p < 25 ? "gold" : p < 50 ? "silver" : "bronze";
        return p < 10 ? "gold" : p < 30 ? "silver" : "bronze";
    }

    private void StartCommonAnimations()
    {
        // Sheen sweep
        var translate = new TranslateTransform(-200, 0);
        var group = new TransformGroup();
        group.Children.Add(new SkewTransform(-18, 0));
        group.Children.Add(translate);
        Sheen.RenderTransform = group;
        var sheenAnim = new DoubleAnimation(-200, 900, TimeSpan.FromSeconds(1.15)) { BeginTime = TimeSpan.FromSeconds(0.18), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        translate.BeginAnimation(TranslateTransform.XProperty, sheenAnim);

        // Steam pulse rings
        AnimateRing(Ring1, 0);
        AnimateRing(Ring2, 1.4);

        // Bottom bar progress over duration
        var barAnim = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(_seconds));
        if (BottomBar.RenderTransform is ScaleTransform st) st.BeginAnimation(ScaleTransform.ScaleXProperty, barAnim);
    }

    private static void AnimateRing(Border ring, double delay)
    {
        var scale = ring.RenderTransform as ScaleTransform;
        if (scale == null) return;
        // Dalgalar 1.9 katına kadar büyür (yaklaşık 48 piksel çap); simge kenardan 16 piksel içeride olduğu için çerçeveye değmez.
        var sx = new DoubleAnimation(1, 1.9, TimeSpan.FromSeconds(2.8)) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var sy = new DoubleAnimation(1, 1.9, TimeSpan.FromSeconds(2.8)) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var op = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(2.8)) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        ring.BeginAnimation(OpacityProperty, op);
    }
}
