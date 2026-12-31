using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>API IsThereAnyDeal (clé gratuite) : identifiant d'un jeu et meilleures offres en euros. Les appels sont espacés et relancés après un « 429 trop de requêtes ».</summary>
static class ItadClient
{
    const string Base = "https://api.isthereanydeal.com";
    static readonly HttpClient http = Make();
    static readonly SemaphoreSlim gate = new(1, 1);
    static DateTime last = DateTime.MinValue;

    static HttpClient Make() { var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) }; c.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0"); return c; }

    static async Task<string> SendAsync(Func<Task<HttpResponseMessage>> send)
    {
        int[] waits = { 3, 8, 20 };
        for (int attempt = 0; ; attempt++)
        {
            await gate.WaitAsync();
            try
            {
                var gap = TimeSpan.FromMilliseconds(500) - (DateTime.Now - last);
                if (gap > TimeSpan.Zero) await Task.Delay(gap);
                using var resp = await send();
                last = DateTime.Now;
                if ((int)resp.StatusCode != 429 || attempt >= waits.Length) { resp.EnsureSuccessStatusCode(); return await resp.Content.ReadAsStringAsync(); }
            }
            finally { gate.Release(); }
            await Task.Delay(TimeSpan.FromSeconds(waits[attempt]));
        }
    }

    /// <summary>Identifiant IsThereAnyDeal du jeu (par numéro Steam si connu, sinon par titre), gardé en cache dans la config.</summary>
    public static async Task<string> IdAsync(Config cfg, Game g)
    {
        cfg.ItadIds ??= new();
        var k = g.Id.ToString();
        if (cfg.ItadIds.TryGetValue(k, out var known) && !string.IsNullOrEmpty(known)) return known;
        var key = Uri.EscapeDataString(cfg.ItadKey);
        string id = null;
        if (g.SteamApp > 0) id = Parse(await SendAsync(() => http.GetAsync($"{Base}/games/lookup/v1?key={key}&appid={g.SteamApp}")));
        id ??= Parse(await SendAsync(() => http.GetAsync($"{Base}/games/lookup/v1?key={key}&title={Uri.EscapeDataString(g.Name)}")));
        if (id != null) { cfg.ItadIds[k] = id; try { cfg.Save(); } catch { } }
        return id;
        static string Parse(string txt) { var js = JsonNode.Parse(txt); return js?["found"]?.GetValue<bool>() == true ? js["game"]?["id"]?.ToString() : null; }
    }

    /// <summary>Entrée de prix du jeu : « historyLow » (plus bas jamais vu) et « deals » (offres par boutique).</summary>
    public static async Task<JsonNode> PricesAsync(Config cfg, string itadId)
    {
        var url = $"{Base}/games/prices/v3?key={Uri.EscapeDataString(cfg.ItadKey)}&country=FR&deals=true";
        var body = new JsonArray((JsonNode)JsonValue.Create(itadId)).ToJsonString();
        var txt = await SendAsync(() => http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json")));
        return (JsonNode.Parse(txt) as JsonArray)?.FirstOrDefault();
    }

    /// <summary>Prix de plusieurs jeux en un seul appel (entrées avec leur « id », « historyLow » et « deals »), en euros (pays FR).</summary>
    public static async Task<List<JsonNode>> PricesManyAsync(Config cfg, IEnumerable<string> ids)
    {
        var url = $"{Base}/games/prices/v3?key={Uri.EscapeDataString(cfg.ItadKey)}&country=FR&deals=true";
        var arr = new JsonArray(); foreach (var i in ids) arr.Add((JsonNode)JsonValue.Create(i));
        var body = arr.ToJsonString();
        var txt = await SendAsync(() => http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json")));
        return (JsonNode.Parse(txt) as JsonArray)?.Where(x => x != null).ToList() ?? new List<JsonNode>();
    }

    public static string Money(double amount, string cur) => amount <= 0 ? "Gratuit" : amount.ToString("0.00") + (string.IsNullOrEmpty(cur) || cur == "EUR" ? " €" : " " + cur);
}
