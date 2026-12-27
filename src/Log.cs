using System.IO;

namespace Checkpoint;

// Hatalar ve önemli olaylar yazı alanına eklenir; günlük 2 MB'ı geçince yenilenir.
public static class Log
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(Settings.Dir, "logs", "checkpoint.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception e) => Write("ERROR", $"{context}: {e.GetType().Name}: {e.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > 2_000_000) file.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
