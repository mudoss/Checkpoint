using System;
using System.Net.Http;
using System.Text.Json;

namespace Checkpoint;

// Steam'in eski CDN dosyaları için yedek adresler. Yeni hash'li görseller gerçek API URL'sinden alınır.
internal static class SteamArtwork
{
    // Steam'in bildirdiği gerçek görsel adresleri (hash klasörlü yeni yapı dahil). Boş alan = Steam'de yok.
    public sealed record Assets(string Name, string Cover, string Cover2x, string Header, string Capsule, string Hero, string Hero2x);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<Assets?> AssetsAsync(string appId)
    {
        if (!uint.TryParse(appId, out var id) || id == 0) return null;
        try
        {
            var query = JsonSerializer.Serialize(new
            {
                ids = new[] { new { appid = id } },
                context = new { language = "english", country_code = "US" },
                data_request = new { include_assets = true }
            });
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query)));
            if (!doc.RootElement.TryGetProperty("response", out var response)
                || !response.TryGetProperty("store_items", out var items) || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0) return null;
            var item = items[0];
            if (!item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object) return null;

            static string Text(JsonElement e, string key) =>
                e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var format = Text(assets, "asset_url_format");
            if (!format.Contains("${FILENAME}")) return null;
            string Url(string key) => Text(assets, key) is { Length: > 0 } file
                ? "https://shared.akamai.steamstatic.com/store_item_assets/" + format.Replace("${FILENAME}", file) : "";

            return new Assets(Text(item, "name"), Url("library_capsule"), Url("library_capsule_2x"), Url("header"),
                Url("main_capsule"), Url("library_hero"), Url("library_hero_2x"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            Log.Error($"Steam görsel listesi alınamadı: {appId}", e);
            return null;
        }
    }

    public static IReadOnlyList<string> Candidates(string appId, string fileName, string? referenceUrl = null)
    {
        // Steam'in yeni store_item_assets yapısında her dosyanın kendi hash klasörü var.
        // Header görselinin hash'ini library/hero dosyalarına uygulamak yanlış URL üretir.
        // API'den gelen gerçek görsel URL'leri doğrudan kullanılmalı; burada yalnızca eski CDN yolları kalır.
        var roots = new[]
        {
            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/",
            $"https://cdn.akamai.steamstatic.com/steam/apps/{appId}/",
            $"https://shared.fastly.steamstatic.com/steam/apps/{appId}/",
            $"https://steamcdn-a.akamaihd.net/steam/apps/{appId}/"
        };
        return roots.Select(root => root + fileName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
