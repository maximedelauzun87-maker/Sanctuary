using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>
/// Traduction des descriptions en français. DeepL si une clé est fournie (officiel), sinon Google Traduction
/// (point d'accès public non officiel, sans clé). Chaque traduction est mise en cache sur le disque.
/// </summary>
public class Translator
{
    readonly IgdbClient igdb;
    readonly Config cfg;
    readonly Action<string> log;
    readonly string file = System.IO.Path.Combine(Paths.Data, "traductions.json");
    readonly Dictionary<string, string> cache;
    readonly object gate = new();
    static readonly SemaphoreSlim netGate = new(1, 1); static long lastNet;

    public Translator(IgdbClient igdb, Config cfg, Action<string> log)
    {
        this.igdb = igdb; this.cfg = cfg; this.log = log;
        cache = Json.Read<Dictionary<string, string>>(file) ?? new Dictionary<string, string>();
    }

    /// <summary>IGDB ajoute souvent une version espagnole après l'anglais : on la retire avant de traduire.</summary>
    public static string CleanSource(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Trim();
        var m = Regex.Match(text, @"\n\s*Espa[ñn]ol\s*\n");
        if (m.Success && m.Index > 100) text = text.Substring(0, m.Index).Trim();
        return text;
    }

    public string Cached(int id)
    {
        lock (gate) return cache.TryGetValue(id.ToString(), out var t) ? t : null;
    }

    public async Task<string> TranslateAsync(int id, string text, CancellationToken ct)
    {
        var hit = Cached(id);
        if (hit != null) return hit;
        text = CleanSource(text);
        if (string.IsNullOrWhiteSpace(text)) return text;

        var chunks = Split(text, 1500);
        List<string> parts = null;
        if (!string.IsNullOrWhiteSpace(cfg.DeeplKey))
        {
            try { parts = await DeeplAsync(chunks, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { log($"DeepL : {ex.Message} (repli sur Google Traduction)"); }
        }
        if (parts == null)
        {
            await netGate.WaitAsync(ct);          // une seule requête Google à la fois, espacées : sinon HTTP 429 (trop de requêtes) et les succès restent en anglais
            try
            {
                for (int essai = 0; ; essai++)
                {
                    var since = Environment.TickCount64 - lastNet; if (since < 350) await Task.Delay((int)(350 - since), ct);
                    try { parts = await GoogleAsync(chunks, ct); lastNet = Environment.TickCount64; break; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception exG) when (exG.Message.Contains("429") && essai < 3) { lastNet = Environment.TickCount64; await Task.Delay(2500 * (essai + 1), ct); }          // limite atteinte : pause puis nouvel essai
                }
            }
            finally { netGate.Release(); }
        }

        var fr = string.Join("\n", parts);
        lock (gate)
        {
            cache[id.ToString()] = fr;
            try { Json.Write(file, cache); } catch (Exception ex) { log($"Cache de traduction : {ex.Message}"); }
        }
        return fr;
    }

    static List<string> Split(string text, int max)
    {
        var chunks = new List<string>();
        var sb = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            var pieces = line.Length <= max ? new List<string> { line } : SplitLong(line, max);
            foreach (var p in pieces)
            {
                if (sb.Length > 0 && sb.Length + p.Length + 1 > max) { chunks.Add(sb.ToString()); sb.Clear(); }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(p);
            }
        }
        if (sb.Length > 0) chunks.Add(sb.ToString());
        return chunks;
    }

    static List<string> SplitLong(string line, int max)
    {
        var res = new List<string>();
        var cur = new StringBuilder();
        foreach (var s in Regex.Split(line, @"(?<=[\.\!\?])\s+"))
        {
            if (cur.Length > 0 && cur.Length + s.Length + 1 > max) { res.Add(cur.ToString()); cur.Clear(); }
            if (cur.Length > 0) cur.Append(' ');
            cur.Append(s);
        }
        if (cur.Length > 0) res.Add(cur.ToString());
        return res;
    }

    async Task<List<string>> GoogleAsync(List<string> chunks, CancellationToken ct)
    {
        var res = new List<string>();
        foreach (var c in chunks)
        {
            ct.ThrowIfCancellationRequested();
            using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", c) });
            using var r = await igdb.Http.PostAsync(
                "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=fr&dt=t", content, ct);
            if (!r.IsSuccessStatusCode) throw new Exception($"service de traduction : HTTP {(int)r.StatusCode}");
            var d = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
            var sb = new StringBuilder();
            foreach (var seg in d?[0] as JsonArray ?? new JsonArray())
                sb.Append(IgdbClient.S(seg?[0]));
            res.Add(sb.ToString());
        }
        return res;
    }

    async Task<List<string>> DeeplAsync(List<string> chunks, CancellationToken ct)
    {
        var key = cfg.DeeplKey.Trim();
        var host = key.EndsWith(":fx") ? "https://api-free.deepl.com" : "https://api.deepl.com";
        var form = new List<KeyValuePair<string, string>> { new("target_lang", "FR") };
        foreach (var c in chunks) form.Add(new("text", c));
        using var req = new HttpRequestMessage(HttpMethod.Post, host + "/v2/translate")
        {
            Content = new FormUrlEncodedContent(form),
        };
        req.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + key);
        using var r = await igdb.Http.SendAsync(req, ct);
        var body = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new Exception($"HTTP {(int)r.StatusCode} (clé invalide ou quota dépassé ?)");
        var arr = JsonNode.Parse(body)?["translations"] as JsonArray;
        if (arr == null || arr.Count != chunks.Count) throw new Exception("réponse inattendue");
        return arr.Select(x => IgdbClient.S(x?["text"]) ?? "").ToList();
    }
}
