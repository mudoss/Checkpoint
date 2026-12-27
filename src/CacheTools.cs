using System.IO;

namespace Checkpoint;

// Önbellek boyutu ve temizliği: başarım listeleri, ikonlar ve çevrimiçi durumlar.
public static class CacheTools
{
    public static string Dir => Path.Combine(Settings.Dir, "cache");

    public static (int Files, long Bytes) Size()
    {
        try
        {
            if (!Directory.Exists(Dir)) return (0, 0);
            var files = new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).ToList();
            return (files.Count, files.Sum(f => f.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (0, 0); }
    }

    public static void Clear()
    {
        try
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Önbellek temizlenemedi", e); }
    }
}
