using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>Durées moyennes de HowLongToBeat, utilisées quand IGDB n'en a pas. Le site n'a pas d'API officielle : en cas d'échec on renvoie null et la fiche garde le lien manuel.</summary>
public static class HltbClient
{
    static readonly HttpClient http = Make();
    static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        h.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://howlongtobeat.com/");
        h.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://howlongtobeat.com");
        return h;
    }

    /// <summary>Durée moyenne passée par les joueurs d'après RAWG (nécessite ta clé RAWG), en secondes ; null si inconnue.</summary>
    public static async Task<int?> RawgPlaytimeAsync(string name, string rawgKey)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(rawgKey)) return null;
            var key = MainWindow.NormName(name); if (key.Length < 2) return null;
            var j = JsonNode.Parse(await http.GetStringAsync("https://api.rawg.io/api/games?page_size=10&search_precise=true&key=" + Uri.EscapeDataString(rawgKey.Trim()) + "&search=" + Uri.EscapeDataString(name)));
            var res = j?["results"]?.AsArray(); if (res == null) return null;
            foreach (var d in res)
            {
                if (MainWindow.NormName(d?["name"]?.GetValue<string>() ?? "") != key) continue;
                int h = 0; try { h = d["playtime"]?.GetValue<int>() ?? 0; } catch { }
                if (h > 0) return h * 3600;
            }
            return null;
        }
        catch { return null; }
    }

    /// <summary>Secondes : histoire principale, histoire + extras, 100 %. Null si le jeu n'est pas trouvé.</summary>
    public static async Task<(int Fast, int Normal, int Full)?> LookupAsync(string name)
    {
        try
        {
            var key = MainWindow.NormName(name); if (key.Length < 2) return null;
            string token = null, hpKey = null, hpVal = null;
            try
            {
                var init = JsonNode.Parse(await http.GetStringAsync("https://howlongtobeat.com/api/find/init?t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                token = init?["token"]?.GetValue<string>(); hpKey = init?["hpKey"]?.GetValue<string>(); hpVal = init?["hpVal"]?.GetValue<string>();
            }
            catch { }
            var terms = new JsonArray();
            foreach (var w in name.Split(' ', StringSplitOptions.RemoveEmptyEntries)) terms.Add(w);
            var body = new JsonObject
            {
                ["searchType"] = "games", ["searchTerms"] = terms, ["searchPage"] = 1, ["size"] = 20,
                ["searchOptions"] = new JsonObject
                {
                    ["games"] = new JsonObject { ["userId"] = 0, ["platform"] = "", ["sortCategory"] = "popular", ["rangeCategory"] = "main", ["rangeTime"] = new JsonObject { ["min"] = 0, ["max"] = 0 }, ["gameplay"] = new JsonObject { ["perspective"] = "", ["flow"] = "", ["genre"] = "", ["difficulty"] = "" }, ["rangeYear"] = new JsonObject { ["min"] = "", ["max"] = "" }, ["modifier"] = "" },
                    ["users"] = new JsonObject { ["sortCategory"] = "postcount" }, ["lists"] = new JsonObject { ["sortCategory"] = "follows" }, ["filter"] = "", ["sort"] = 0, ["randomizer"] = 0
                },
                ["useCache"] = true
            };
            if (!string.IsNullOrEmpty(hpKey)) body[hpKey] = hpVal;
            var req = new HttpRequestMessage(HttpMethod.Post, "https://howlongtobeat.com/api/find") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            if (!string.IsNullOrEmpty(token)) { req.Headers.TryAddWithoutValidation("x-auth-token", token); req.Headers.TryAddWithoutValidation("x-hp-key", hpKey ?? ""); req.Headers.TryAddWithoutValidation("x-hp-val", hpVal ?? ""); }
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            var data = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["data"]?.AsArray();
            if (data == null) return null;
            JsonNode best = null;
            foreach (var d in data) if (MainWindow.NormName(d?["game_name"]?.GetValue<string>() ?? "") == key) { best = d; break; }
            if (best == null) return null;          // pas de correspondance exacte : on ne devine pas
            int Sec(string k) { try { return best[k]?.GetValue<int>() ?? 0; } catch { return 0; } }
            int a = Sec("comp_main"), b = Sec("comp_plus"), c = Sec("comp_100");
            return a + b + c > 0 ? (a, b, c) : null;
        }
        catch { return null; }
    }
}
