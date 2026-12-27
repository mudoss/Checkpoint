namespace Checkpoint;

public static class Dashboard
{
    public static bool Matches(Game g, string search, string collection) =>
        (g.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))
        && (collection.Length == 0 || g.Collection.Equals(collection, StringComparison.CurrentCultureIgnoreCase));

    public static (int Games, int Percent, int Completed) Summary(IReadOnlyCollection<Game> games)
    {
        // Listesi bilinmeyen oyunlar yüzdeye katılmaz.
        var known = games.Where(g => g.Total > 0).ToList();
        int unlocked = known.Sum(g => g.Unlocked), total = known.Sum(g => g.Total);
        return (games.Count, total == 0 ? 0 : unlocked * 100 / total, games.Count(g => g.Completed));
    }
}
