using System.IO;

namespace Checkpoint;

// Ek emülatör kaynakları: Nemirtingas GOG/Epic, UniverseLAN, RUNE Ubisoft.
public static class Emulators
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Docs => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static List<Game> Find()
    {
        var games = new List<Game>();
        foreach (var root in Tracker.EmulatorRoots.Where(r => !Tracker.IsMuted(r) && Directory.Exists(r)))
        {
            var gog = Path.GetFileName(root).Contains("Galaxy", StringComparison.OrdinalIgnoreCase);
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var id = Path.GetFileName(dir);
                    if (!Directory.EnumerateFiles(dir, "achievements.*", SearchOption.AllDirectories).Any()) continue;
                    games.Add(new Game { SavePath = dir, Name = (gog ? "GOG " : "Epic ") + id });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // UniverseLAN: %LOCALAPPDATA%\UniverseLAN\<ProductID>\UniverseLANData\Achievements.ini
        var uni = Path.Combine(Local, "UniverseLAN");
        if (Directory.Exists(uni))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(uni))
                {
                    if (!File.Exists(Path.Combine(dir, "UniverseLANData", "Achievements.ini"))) continue;
                    games.Add(new Game { SavePath = dir, Name = "GOG " + Path.GetFileName(dir) });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // RUNE Ubisoft: Documents\RUNE\Ubisoft Connect\achievements\<UserID>\<AppID>\achievements.cfg
        var rune = Path.Combine(Docs, "RUNE", "Ubisoft Connect", "achievements");
        if (!Directory.Exists(rune)) rune = Path.Combine(Docs, "RUNE", "Ubisoft Connect");
        if (Directory.Exists(rune))
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var cfg in Directory.EnumerateFiles(rune, "achievements.cfg", options))
                {
                    var dir = Path.GetDirectoryName(cfg)!;
                    games.Add(new Game { SavePath = dir, Name = "Uplay " + Path.GetFileName(dir) });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return games;
    }
}
