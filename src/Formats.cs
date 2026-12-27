using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Checkpoint;

public static class Formats
{
    public static uint Crc32(string text)
    {
        var crc = uint.MaxValue;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    // SmartSteamEmu stats.bin: int32 adet, ardından 24 baytlık kayıtlar (0: ad CRC32, 20: açıldı mı).
    public static IEnumerable<string> StatsBin(byte[] data)
    {
        if (data.Length < 4 || data.Length - 4 != (long)BinaryPrimitives.ReadInt32LittleEndian(data) * 24) yield break;
        for (var i = 4; i < data.Length; i += 24)
            if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i + 20)) == 1)
                yield return "crc:" + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)).ToString("x8");
    }

    // Tenoke user_stats.ini: [ACHIEVEMENTS] altında "AD" = {unlocked = true, time = 1}
    public static IEnumerable<string> Tenoke(string text)
    {
        var inside = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inside = line.Equals("[ACHIEVEMENTS]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inside) continue;
            var m = Regex.Match(line, @"^""([^""]+)""\s*=\s*\{(.*)\}$");
            if (m.Success && Regex.IsMatch(m.Groups[2].Value, @"\bunlocked\s*=\s*(true|1|yes)\b", RegexOptions.IgnoreCase))
                yield return m.Groups[1].Value;
        }
    }

    // RUNE Uplay achievements.cfg: "achievements" { "AD" { "earned" "1" } }
    public static IEnumerable<string> UplayCfg(string text)
    {
        var path = new Stack<string>();
        string? key = null;
        foreach (Match m in Regex.Matches(text, @"//[^\n]*|""((?:\\.|[^""\\])*)""|[{}]"))
        {
            if (m.Value.StartsWith("//")) continue;
            if (m.Value == "{") { path.Push(key ?? ""); key = null; }
            else if (m.Value == "}") { path.TryPop(out _); key = null; }
            else if (key == null) key = m.Groups[1].Value;
            else
            {
                if (path.Count == 2 && path.Last() == "achievements" && key == "earned"
                    && m.Groups[1].Value.ToLowerInvariant() is "1" or "true" or "yes") yield return path.Peek();
                key = null;
            }
        }
    }

    // Tenoke ilerlemesi: "AD" = {unlocked = false, progress = 4, max = 10}
    public static IEnumerable<(string Id, double Value, double Max)> TenokeProgress(string text)
    {
        var inside = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inside = line.Equals("[ACHIEVEMENTS]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inside) continue;
            var m = Regex.Match(line, @"^""([^""]+)""\s*=\s*\{(.*)\}$");
            if (!m.Success) continue;
            var body = m.Groups[2].Value;
            if (Regex.IsMatch(body, @"\bunlocked\s*=\s*(true|1|yes)\b", RegexOptions.IgnoreCase)) continue;
            var value = Field(body, "progress") ?? Field(body, "current");
            var max = Field(body, "max") ?? Field(body, "max_progress") ?? Field(body, "total");
            if (value is double v && max is double x && x > 0) yield return (m.Groups[1].Value, v, x);
        }
    }

    private static double? Field(string body, string name)
    {
        var m = Regex.Match(body, $@"\b{name}\s*=\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);
        return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    // Online-Fix Stats.ini: "AD" = 4/10 ya da "AD" = 4 (metin sayı ya da n/m olabilir).
    public static IEnumerable<(string Id, double Value, double Max)> StatsIni(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('[') || line.StartsWith(';') || line.StartsWith('#')) continue;
            var m = Regex.Match(line, @"^""?([^""=\s]+)""?\s*=\s*""?([^""\r\n]+)""?$");
            if (!m.Success) continue;
            var parts = m.Groups[2].Value.Trim().Split('/');
            if (parts.Length != 2) continue;
            if (double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var max) && max > 0)
                yield return (m.Groups[1].Value, value, max);
        }
    }
}
