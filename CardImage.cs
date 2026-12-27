using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Checkpoint;

// Kart görselleri kart boyutunda çözülür ve bellekte tutulur:
// liste yeniden kurulsa da kapak diskten yeniden okunmaz, titremez.
public sealed class CardImageConverter : IValueConverter
{
    private static readonly Dictionary<string, BitmapSource> Cache = new();

    // parameter: "genişlik,yükseklik" (kartın piksel kutusu)
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string text || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        try
        {
            // İnternetteki görsel WPF tarafından arka planda indirilir.
            if (!uri.IsFile) return new BitmapImage(uri);
            var path = uri.LocalPath;
            if (!File.Exists(path)) return null;
            var key = $"{path}|{parameter}|{File.GetLastWriteTimeUtc(path).Ticks}";
            if (Cache.TryGetValue(key, out var hit)) return hit;
            var box = ((string)parameter!).Split(',');
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            // Yalnız büyük görseller küçültülür; küçük görsel büyütülmez.
            var scale = Math.Max(double.Parse(box[0], CultureInfo.InvariantCulture) / head.PixelWidth,
                double.Parse(box[1], CultureInfo.InvariantCulture) / head.PixelHeight);
            var width = scale < 1 ? (int)Math.Ceiling(head.PixelWidth * scale) : 0;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            return Cache[key] = image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or InvalidOperationException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            Log.Error($"Kapak okunamadı: {Path.GetFileName(text)}", e);
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
