using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace RAWGame;

/// <summary>Nombre de joueurs connectés en ce moment sur Steam (API publique de Steam, sans clé) : comme sur la page Steam du jeu.</summary>
public static class SteamPlayers
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    static readonly ConcurrentDictionary<int, (DateTime At, int? N)> Cache = new();

    public static async Task<int?> NowAsync(int appId)
    {
        if (appId <= 0) return null;
        if (Cache.TryGetValue(appId, out var c) && (DateTime.UtcNow - c.At).TotalSeconds < 45) return c.N;
        int? n = null;
        try
        {
            var txt = await Http.GetStringAsync("https://api.steampowered.com/ISteamUserStats/GetNumberOfCurrentPlayers/v1/?appid=" + appId);
            using var doc = JsonDocument.Parse(txt);
            var r = doc.RootElement.GetProperty("response");
            if (r.TryGetProperty("result", out var res) && res.GetInt32() == 1 && r.TryGetProperty("player_count", out var pc)) n = pc.GetInt32();
        }
        catch { }
        Cache[appId] = (DateTime.UtcNow, n);
        return n;
    }

    public static string Format(int n) => n.ToString("N0", new System.Globalization.CultureInfo("fr-FR"));
}
