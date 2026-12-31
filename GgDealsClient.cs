using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>API officielle GG.deals (clé gratuite) : meilleur prix en boutique officielle et en boutique de clés, prix les plus bas jamais vus, en euros (région FR). Limite : 100 jeux par minute.</summary>
static class GgDealsClient
{
    public record Entry(double? Retail, double? Keyshops, double? HistRetail, double? HistKeyshops, string Currency, string Url);

    static readonly HttpClient http = Make();
    static HttpClient Make() { var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) }; c.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0"); return c; }

    static double? D(JsonNode n) => n != null && double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    public static async Task<Dictionary<int, Entry>> PricesAsync(string key, IEnumerable<int> steamAppIds)
    {
        var res = new Dictionary<int, Entry>();
        var ids = steamAppIds.Where(x => x > 0).Distinct().ToList();
        for (int i = 0; i < ids.Count; i += 100)
        {
            var chunk = string.Join(",", ids.Skip(i).Take(100));
            using var r = await http.GetAsync($"https://api.gg.deals/v1/prices/by-steam-app-id/?ids={chunk}&key={Uri.EscapeDataString(key.Trim())}&region=fr");
            if ((int)r.StatusCode == 429) throw new Exception("limite de requêtes atteinte");
            if (!r.IsSuccessStatusCode) throw new Exception("HTTP " + (int)r.StatusCode + ((int)r.StatusCode is 401 or 403 ? " (vérifie ta clé)" : ""));
            var data = JsonNode.Parse(await r.Content.ReadAsStringAsync())?["data"] as JsonObject;
            if (data == null) continue;
            foreach (var kv in data)
            {
                if (!int.TryParse(kv.Key, out var id) || kv.Value is not JsonObject o) continue;
                var p = o["prices"];
                if (p == null) continue;
                res[id] = new Entry(D(p["currentRetail"]), D(p["currentKeyshops"]), D(p["historicalRetail"]), D(p["historicalKeyshops"]), p["currency"]?.ToString() ?? "EUR", o["url"]?.ToString() ?? "");
            }
            if (i + 100 < ids.Count) await Task.Delay(1000);
        }
        return res;
    }

    public static string Money(double v, string cur) => v.ToString("0.00", CultureInfo.GetCultureInfo("fr-FR")) + (string.IsNullOrEmpty(cur) || cur == "EUR" ? " €" : " " + cur);
}
