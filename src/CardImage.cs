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

    // Başarım ikonlarını liste görünmeden önce arka planda çözer. Böylece
    // VirtualizingStackPanel yeni satır üretirken disk okuma/decode UI thread'ini kilitlemez.
    public static Task PreloadLocalAsync(IEnumerable<string?> sources, int targetWidth, int targetHeight)
    {
        var paths = sources.OfType<string>()
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0) return Task.CompletedTask;

        return Task.Run(() => Parallel.ForEach(paths,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4) },
            source => PreloadOne(source, targetWidth, targetHeight)));
    }

    private static void PreloadOne(string source, int targetWidth, int targetHeight)
    {
        try
        {
            string path;
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
            {
                if (!uri.IsFile) return;
                path = uri.LocalPath;
            }
            else path = source;

            if (!File.Exists(path)) return;
            var parameter = $"{targetWidth},{targetHeight}";
            var key = $"{path}|{parameter}|{File.GetLastWriteTimeUtc(path).Ticks}";
            lock (Cache)
                if (Cache.ContainsKey(key)) return;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var head = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0];
            var scale = Math.Max((double)targetWidth / head.PixelWidth,
                (double)targetHeight / head.PixelHeight);
            var decodeWidth = scale < 1 ? (int)Math.Ceiling(head.PixelWidth * scale) : 0;

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();

            lock (Cache)
                if (!Cache.ContainsKey(key)) Cache[key] = image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or InvalidOperationException or FileFormatException
            or System.Runtime.InteropServices.COMException)
        {
            // Bozuk/erişilemeyen tek bir ikon, kalan ikonların ön yüklemesini durdurmaz.
        }
    }

    // parameter: "genişlik,yükseklik" (kartın piksel kutusu)
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string text || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        try
        {
            var box = ((string)parameter!).Split(',');
            var targetWidth = int.Parse(box[0], CultureInfo.InvariantCulture);
            var targetHeight = int.Parse(box[1], CultureInfo.InvariantCulture);
            // Uzak ikonlar da ekranda gösterilecek boyutta çözümlenir; tam boyutlu
            // görsellerin her kaydırma sırasında GPU'ya taşınması önlenir.
            if (!uri.IsFile)
            {
                var remoteKey = $"{text}|{targetWidth}x{targetHeight}";
                lock (Cache)
                    if (Cache.TryGetValue(remoteKey, out var remoteHit)) return remoteHit;
                var remote = new BitmapImage();
                remote.BeginInit();
                remote.UriSource = uri;
                remote.DecodePixelWidth = targetWidth;
                remote.CacheOption = BitmapCacheOption.OnDemand;
                remote.EndInit();
                lock (Cache) Cache[remoteKey] = remote;
                return remote;
            }
            var path = uri.LocalPath;
            if (!File.Exists(path)) return null;
            var key = $"{path}|{parameter}|{File.GetLastWriteTimeUtc(path).Ticks}";
            lock (Cache)
                if (Cache.TryGetValue(key, out var hit)) return hit;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            // Yalnız büyük görseller küçültülür; küçük görsel büyütülmez.
            var scale = Math.Max((double)targetWidth / head.PixelWidth,
                (double)targetHeight / head.PixelHeight);
            var width = scale < 1 ? (int)Math.Ceiling(head.PixelWidth * scale) : 0;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            lock (Cache) Cache[key] = image;
            return image;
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
