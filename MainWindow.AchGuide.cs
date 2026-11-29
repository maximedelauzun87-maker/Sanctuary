using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace RAWGame;

public class GuidePage { public string Url { get; set; } = ""; public string Text { get; set; } = ""; }

/// <summary>Astuces pour débloquer un trophée / succès (façon PSNProfiles) : cherche un guide du jeu sur le web (PSNProfiles, Steam, TrueAchievements…), le garde sur ce PC, puis en extrait le passage qui parle du trophée.</summary>
public partial class MainWindow
{
    readonly Dictionary<string, List<GuidePage>> guideMem = new();
    static readonly string[] GuideHosts = { "psthc.fr", "psnprofiles.com", "steamcommunity.com", "trueachievements.com", "truesteamachievements.com", "powerpyx.com", "exophase.com", "gamefaqs.gamespot.com", "ign.com", "fandom.com", "gamerguides.com", "jeuxvideo.com", "gamekult.com" };

    static string GuideHtmlToText(string html)
    {
        html = Regex.Replace(html, @"<(script|style|noscript)[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<(br|/p|/div|/li|/tr|/h\d)[^>]*>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<[^>]+>", " ");
        html = WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"[ \t ]+", " ");
        html = Regex.Replace(html, @"\s*\n\s*", "\n");
        return html.Trim();
    }

    /// <summary>Télécharge une page avec des en-têtes de navigateur (beaucoup de sites refusent les programmes sans).</summary>
    static async Task<string> GuideGetAsync(System.Net.Http.HttpClient http, string url)
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,fr;q=0.8");
        using var r = await http.SendAsync(req);
        if (!r.IsSuccessStatusCode) throw new Exception("HTTP " + (int)r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    /// <summary>Famille de plateforme d'un jeu d'après le texte « Détail » des succès : ps, xbox, steam ou autre.</summary>
    internal static string AchKind(string detail)
    {
        var d = (detail ?? "").ToLowerInvariant();
        if (new[] { "psn", "playstation", "ps3", "ps4", "ps5", "vita", "rpcs3" }.Any(d.Contains)) return "ps";
        if (d.Contains("xbox")) return "xbox";
        if (d.Contains("steam")) return "steam";
        return "";
    }
    /// <summary>Site de guide préféré selon la plateforme : PSTHC (PlayStation), TrueAchievements (Xbox), TrueSteamAchievements (Steam).</summary>
    static string GuidePreferred(string kind) => kind switch { "ps" => "psthc.fr", "steam" => "truesteamachievements.com", _ => "trueachievements.com" };
    static bool GuideFullHost(string url) => url.Contains("psthc.fr") || url.Contains("trueachievements.com") || url.Contains("truesteamachievements.com");

    static bool GuideHostOk(string u)
    {
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return false;
        var h = uri.Host.ToLowerInvariant();
        return GuideHosts.Any(x => h == x || h.EndsWith("." + x));
    }

    static string BingReal(string u)
    {
        var ck = Regex.Match(u ?? "", "[?&]u=a1([^&]+)");
        if (!u.Contains("bing.com/ck/a") || !ck.Success) return u;
        try { var b64 = ck.Groups[1].Value.Replace('-', '+').Replace('_', '/'); b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='); return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64)); } catch { return u; }
    }

    readonly Dictionary<string, string> guideWebText = new();
    class SerpHit { public string u { get; set; } = ""; public string t { get; set; } = ""; public string s { get; set; } = ""; }

    /// <summary>Recherche Bing dans le navigateur intégré (les requêtes directes sont refusées) : titre, adresse et résumé de chaque résultat.</summary>
    async Task<List<SerpHit>> GuideBrowserSearchAsync(string q)
    {
        const string js = "JSON.stringify([...document.querySelectorAll('li.b_algo')].slice(0,10).map(l=>{const a=l.querySelector('h2 a');const p=l.querySelector('p, .b_caption');return {u:a?a.href:'',t:a?a.innerText:'',s:p?p.innerText:l.innerText};}))";
        var raw = await GuideBrowser.GetAsync("https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString(q), js, 25);
        List<SerpHit> hits = null; try { hits = System.Text.Json.JsonSerializer.Deserialize<List<SerpHit>>(raw); } catch { }
        hits ??= new();
        foreach (var h in hits) h.u = BingReal(h.u);
        LogAdd("Guide succès : navigateur intégré, recherche « " + q + " » → " + hits.Count + " résultat(s)");
        return hits;
    }

    /// <summary>Plan B : recherche dans le navigateur intégré. Extraits de résultats qui parlent du trophée, sinon passage d'un guide (psthc…) lu dans le navigateur.</summary>
    async Task<string> GuideBrowserAsync(string game, string title, string desc, string kind = "")
    {
        string Clean(string h) => Regex.Replace(h ?? "", @"\s+", " ").Trim();
        bool Rel(string t) => t.Length >= 50 && t.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0;
        var pages = new List<string>();
        var snippets = new List<string>();
        try          // 1) le guide PSTHC du jeu, lu en entier (c'est ce que tu veux en priorité)
        {
            var pref = GuidePreferred(kind);
            foreach (var h in await GuideBrowserSearchAsync("site:" + pref + " " + game + (pref == "psthc.fr" ? " trophées guide" : " achievements")))
                if (GuideHostOk(h.u) && h.u.Contains(pref) && !pages.Contains(h.u)) pages.Add(h.u);
            foreach (var u in pages.Take(2))
            {
                string t;
                lock (guideWebText) guideWebText.TryGetValue(u, out t);
                if (t == null) { t = await GuideBrowser.GetAsync(u, "document.body ? document.body.innerText : ''", 25); if (t.Length > 500) lock (guideWebText) guideWebText[u] = t; }
                if (t.Length < 500 || !GuideMentions(t, game)) { LogAdd("Guide succès : page " + pref + " ignorée (" + u + ", " + t.Length + " car.)"); continue; }
                var r0 = GuideSnippet(new GuidePage { Url = u, Text = t.Length > 400000 ? t.Substring(0, 400000) : t }, title, desc);
                if (r0 != null) return r0;
                LogAdd("Guide succès : « " + title + " » introuvable dans " + u);
            }
        }
        catch (Exception ex) { LogAdd("Guide succès : PSTHC : " + ex.Message); }
        foreach (var q in new[] { "site:psthc.fr " + game + " " + title, game + " " + title + " trophée guide", game + " " + title + " achievement how to unlock" })
        {
            List<SerpHit> hits;
            try { hits = await GuideBrowserSearchAsync(q); } catch (Exception ex) { LogAdd("Guide succès : navigateur intégré : " + ex.Message); continue; }
            foreach (var h in hits)
            {
                var s = Clean(h.s);
                if (Rel(s) || (Rel(Clean(h.t)) && s.Length > 60)) { var line = s.Length > 380 ? s.Substring(0, 380) + "…" : s; string host = "web"; try { host = new Uri(h.u).Host.Replace("www.", ""); } catch { } line += " (" + host + ")"; if (!snippets.Contains(line)) snippets.Add(line); }
                if (GuideHostOk(h.u) && !pages.Contains(h.u)) pages.Add(h.u);
            }
            if (snippets.Count >= 2) break;
        }
        if (snippets.Count > 0) return string.Join("\n• ", snippets.Take(2).Prepend("")).TrimStart('\n', ' ') + "\n— source : recherche web";
        foreach (var u in pages.OrderBy(x => x.Contains("psthc.fr") ? 0 : 1).Take(3))
        {
            try
            {
                var t = await GuideBrowser.GetAsync(u, "document.body ? document.body.innerText : ''", 25);
                if (t.Length < 500 || !GuideMentions(t, game)) { LogAdd("Guide succès : page ignorée (" + u + ", " + t.Length + " car.)"); continue; }
                var r = GuideSnippet(new GuidePage { Url = u, Text = t.Length > 400000 ? t.Substring(0, 400000) : t }, title, desc);
                if (r != null) return r;
            }
            catch (Exception ex) { LogAdd("Guide succès : lecture dans le navigateur impossible (" + u + ") : " + ex.Message); }
        }
        return null;
    }

    async Task<List<string>> GuideSearchAsync(System.Net.Http.HttpClient http, string q)
    {
        var res = new List<string>();
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(q));
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        using var r = await http.SendAsync(req);
        var html = await r.Content.ReadAsStringAsync();
        foreach (Match m in Regex.Matches(html, "uddg=([^\"&]+)"))
        {
            var u = Uri.UnescapeDataString(m.Groups[1].Value);
            if (GuideHostOk(u) && !res.Contains(u)) res.Add(u);
        }
        if (res.Count == 0)          // DuckDuckGo n'a rien donné (ou bloque) : on essaie Bing
        {
            try
            {
                using var req2 = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString(q));
                req2.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                using var r2 = await http.SendAsync(req2);
                var h2 = await r2.Content.ReadAsStringAsync();
                foreach (Match m in Regex.Matches(h2, "<a[^>]+href=\"(https?://[^\"]+)\""))
                {
                    var u = WebUtility.HtmlDecode(m.Groups[1].Value);
                    var ck = Regex.Match(u, "[?&]u=a1([^&]+)");          // lien de redirection Bing : l'adresse réelle est en base64
                    if (u.Contains("bing.com/ck/a") && ck.Success)
                    {
                        try { var b64 = ck.Groups[1].Value.Replace('-', '+').Replace('_', '/'); b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='); u = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64)); } catch { continue; }
                    }
                    if (GuideHostOk(u) && !res.Contains(u)) res.Add(u);
                }
            }
            catch { }
        }
        return res;
    }

    async Task<List<GuidePage>> GuidePagesAsync(string game)
    {
        var key = Regex.Replace(NormName(game) ?? "", @"[^a-z0-9]+", "");
        if (key.Length == 0) return new List<GuidePage>();
        lock (guideMem) if (guideMem.TryGetValue(key, out var mem)) return mem;
        var dir = Path.Combine(Paths.Data, "guides"); var file = Path.Combine(dir, key + ".json");
        try { var d = Json.Read<List<GuidePage>>(file)?.Where(p0 => GuideMentions(p0.Text, game)).ToList(); if (d != null && d.Count > 0) { lock (guideMem) guideMem[key] = d; return d; } } catch { }
        var pages = new List<GuidePage>();
        using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(20);
        var urls = new List<string>();
        foreach (var q in new[] { "site:psthc.fr " + game + " trophées guide", game + " guide trophées psthc", game + " trophy guide psnprofiles", game + " achievement guide steam" })
        {
            try { foreach (var u in await GuideSearchAsync(http, q)) if (!urls.Contains(u)) urls.Add(u); } catch { }
        }
        LogAdd("Guide succès : " + urls.Count + " page(s) trouvée(s) pour « " + game + " »");
        foreach (var u in urls.OrderBy(x => x.Contains("psthc.fr") ? 0 : 1).Take(5))          // PSTHC (guides en français) d'abord
        {
            try
            {
                var t = GuideHtmlToText(await GuideGetAsync(http, u));
                if (t.Length > 500 && GuideMentions(t, game)) pages.Add(new GuidePage { Url = u, Text = t.Length > 400000 ? t.Substring(0, 400000) : t });
                else LogAdd("Guide succès : page écartée (ne parle pas du jeu ou trop courte) : " + u);
            }
            catch (Exception ex) { LogAdd("Guide succès : lecture impossible de " + u + " : " + ex.Message); }
        }
        if (pages.Count > 0) { try { Directory.CreateDirectory(dir); Json.Write(file, pages); } catch { } lock (guideMem) guideMem[key] = pages; }
        return pages;
    }

    static bool GuideMentions(string text, string game)
    {
        if (text.IndexOf(game, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        var ng = NormName(game); if (string.IsNullOrEmpty(ng)) return false;
        return NormName(text.Length > 30000 ? text.Substring(0, 30000) : text).Contains(ng);
    }

    /// <summary>Passage d'une page qui parle du trophée (texte juste après son nom), ou null.</summary>
    static string GuideSnippet(GuidePage p, string title, string desc)
    {
        var r1 = GuideSnippetOf(p, title, desc, title);
        if (r1 != null) return r1;
        // les guides sont souvent en anglais et ton jeu en français : on cherche aussi par le début de la description
        if (!string.IsNullOrWhiteSpace(desc) && desc.Trim().Length >= 25) return GuideSnippetOf(p, title, desc, desc.Trim().Substring(0, Math.Min(60, desc.Trim().Length)));
        return null;
    }

    static string GuideSnippetOf(GuidePage p, string title, string desc, string needle)
    {
        int from = 0;
        while (from < p.Text.Length)
        {
            int i = p.Text.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase);
            if (i < 0) break;
            from = i + needle.Length;
            var snip = p.Text.Substring(from, Math.Min(900, p.Text.Length - from)).Trim(' ', '\n', '-', ':', '–');
            if (!string.IsNullOrWhiteSpace(desc) && snip.StartsWith(desc, StringComparison.OrdinalIgnoreCase)) snip = snip.Substring(desc.Length).Trim(' ', '\n', '-', ':', '–');
            int cut = snip.IndexOf("\n\n"); if (cut > 150) snip = snip.Substring(0, cut);
            if (snip.Length > 700) snip = snip.Substring(0, 700) + "…";
            if (GuideFullHost(p.Url))          // PSTHC / TrueAchievements : l'astuce en entier (jusqu'au trophée suivant)
            {
                var rest = p.Text.Substring(from, Math.Min(5000, p.Text.Length - from));
                var sb = new System.Text.StringBuilder(); int n = 0;
                foreach (var raw in rest.Split('\n'))
                {
                    var ln = raw.Trim(' ', '\t', '-', ':', '–'); if (ln.Length == 0) continue;
                    if (!string.IsNullOrWhiteSpace(desc) && n == 0 && desc.Trim().StartsWith(ln, StringComparison.OrdinalIgnoreCase)) continue;
                    bool looksTitle = ln.Length < 50 && !ln.EndsWith(".") && !ln.EndsWith("!") && !ln.EndsWith("?") && !ln.EndsWith(")");
                    if (n >= 2 && looksTitle && sb.Length > 120) break;
                    sb.Append(ln).Append('\n'); n++;
                    if (sb.Length > 2500) break;
                }
                var full = sb.ToString().Trim();
                if (full.Length >= 80) { string fh; try { fh = new Uri(p.Url).Host.Replace("www.", ""); } catch { fh = "guide"; } return full + "\n— source : " + fh; }
                continue;
            }
            if (snip.Length < 80) continue;
            string host; try { host = new Uri(p.Url).Host.Replace("www.", ""); } catch { host = p.Url; }
            return snip.Replace("\n", " ") + "\n— source : " + host;
        }
        return null;
    }

    static string GuideTrophyFile => Path.Combine(Paths.Data, "guides", "_trophees.json");
    Dictionary<string, string> guideTrophy;

    /// <summary>Passage du guide qui parle de ce trophée : d'abord dans les guides du jeu, sinon recherche ciblée sur ce trophée. null si rien de pertinent.</summary>
    internal async Task<string> AchGuideAsync(string game, string title, string desc, string kind = "")
    {
        var r = await AchGuideRawAsync(game, title, desc, kind);
        return string.IsNullOrWhiteSpace(r) ? r : await GuideToFrenchAsync(r);
    }

    static bool GuideLooksEnglish(string t)
    {
        var w = Regex.Matches(t.ToLowerInvariant(), @"[a-zàâçéèêëîïôûùüÿ']+").Select(m => m.Value).ToList();
        if (w.Count < 12) return false;
        var en = new HashSet<string> { "the", "and", "you", "to", "of", "is", "in", "that", "for", "with", "this", "are", "will", "your", "can", "have", "when", "from", "be", "it" };
        var fr = new HashSet<string> { "le", "la", "les", "des", "et", "vous", "de", "un", "une", "est", "pour", "dans", "que", "qui", "du", "au", "avec", "sur", "pas", "il" };
        return w.Count(x => en.Contains(x)) > w.Count(x => fr.Contains(x)) + 2;
    }

    /// <summary>Les guides sont souvent en anglais : l'astuce est traduite en français (service de traduction en ligne). En cas d'échec, le texte d'origine est gardé.</summary>
    async Task<string> GuideToFrenchAsync(string text)
    {
        try
        {
            int cut = text.LastIndexOf("\n— source");
            string body = cut > 0 ? text.Substring(0, cut) : text, tail = cut > 0 ? text.Substring(cut) : "";
            if (!GuideLooksEnglish(body)) return text;
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(15);
            var sb = new System.Text.StringBuilder();
            foreach (var chunk in GuideChunks(body, 1200))
            {
                using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=fr&dt=t")
                { Content = new System.Net.Http.FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", chunk) }) };
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                using var r = await http.SendAsync(req);
                if (!r.IsSuccessStatusCode) { LogAdd("Guide succès : traduction impossible (HTTP " + (int)r.StatusCode + ")"); return text; }
                using var doc = System.Text.Json.JsonDocument.Parse(await r.Content.ReadAsStringAsync());
                foreach (var seg in doc.RootElement[0].EnumerateArray()) if (seg.ValueKind == System.Text.Json.JsonValueKind.Array && seg[0].ValueKind == System.Text.Json.JsonValueKind.String) sb.Append(seg[0].GetString());
                sb.Append('\n');
            }
            var fr = sb.ToString().Trim();
            return fr.Length < 20 ? text : fr + tail + " · traduit en français";
        }
        catch (Exception ex) { LogAdd("Guide succès : traduction impossible : " + ex.Message); return text; }
    }

    static IEnumerable<string> GuideChunks(string t, int max)
    {
        var cur = new System.Text.StringBuilder();
        foreach (var line in t.Split('\n'))
        {
            if (cur.Length + line.Length + 1 > max && cur.Length > 0) { yield return cur.ToString(); cur.Clear(); }
            cur.Append(line).Append('\n');
        }
        if (cur.Length > 0) yield return cur.ToString();
    }

    async Task<string> AchGuideRawAsync(string game, string title, string desc, string kind)
    {
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(title)) return null;
        guideTrophy ??= Json.Read<Dictionary<string, string>>(GuideTrophyFile) ?? new Dictionary<string, string>();
        var tkey = NormName(game) + "|" + NormName(title);
        if (guideTrophy.TryGetValue(tkey, out var cached) && !string.IsNullOrEmpty(cached)) return cached;
        try { var rp = await GuideBrowserAsync(game, title, desc, kind); if (rp != null) { SaveTrophyGuide(tkey, rp); return rp; } }
        catch (Exception ex) { LogAdd("Guide succès : navigateur intégré : " + ex.Message); }
        foreach (var p in await GuidePagesAsync(game))
        {
            var r = GuideSnippet(p, title, desc);
            if (r != null) { SaveTrophyGuide(tkey, r); return r; }
        }
        // recherche ciblée : « jeu + trophée + comment l'obtenir », ne garde que les pages qui parlent du jeu ET du trophée
        try
        {
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(20);
            var urls = new List<string>();
            foreach (var q in new[] { "site:psthc.fr " + game + " " + title, "\"" + game + "\" \"" + title + "\" trophy achievement guide how to unlock", game + " " + title + " achievement" })
            { try { foreach (var u in await GuideSearchAsync(http, q)) if (!urls.Contains(u)) urls.Add(u); } catch { } if (urls.Count >= 4) break; }
            foreach (var u in urls.Take(4))
            {
                try
                {
                    var t = GuideHtmlToText(await GuideGetAsync(http, u));
                    if (t.Length < 500 || !GuideMentions(t, game)) continue;
                    var r = GuideSnippet(new GuidePage { Url = u, Text = t.Length > 400000 ? t.Substring(0, 400000) : t }, title, desc);
                    if (r != null) { SaveTrophyGuide(tkey, r); return r; }
                }
                catch { }
            }
        }
        catch { }
        // dernier recours : les extraits que le moteur de recherche affiche déjà (marche même si les sites de guides refusent le téléchargement)
        try
        {
            using var http2 = EmuHttp(); http2.Timeout = TimeSpan.FromSeconds(15);
            foreach (var q in new[] { game + " " + title + " trophée comment débloquer", game + " " + title + " trophy achievement how to unlock" })
            {
                var sn = await GuideSerpSnippetsAsync(http2, q, game, title);
                if (sn != null) { SaveTrophyGuide(tkey, sn); return sn; }
            }
        }
        catch (Exception ex) { LogAdd("Guide succès : extraits de recherche : " + ex.Message); }
        LogAdd("Guide succès : rien trouvé pour « " + title + " » (" + game + ")");
        return null;
    }

    /// <summary>Extraits (titres + résumés) des résultats de recherche qui parlent du trophée.</summary>
    async Task<string> GuideSerpSnippetsAsync(System.Net.Http.HttpClient http, string q, string game, string title)
    {
        var found = new List<string>();
        string Clean(string h) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(h ?? "", "<[^>]+>", " ")), @"\s+", " ").Trim();
        bool Rel(string t) => t.Length >= 60 && (t.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0 || GuideMentions(t, game) && t.IndexOf("troph", StringComparison.OrdinalIgnoreCase) >= 0 || GuideMentions(t, game) && t.IndexOf("achiev", StringComparison.OrdinalIgnoreCase) >= 0 || GuideMentions(t, game) && t.IndexOf("succès", StringComparison.OrdinalIgnoreCase) >= 0);
        foreach (var url in new[] { "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(q), "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString(q) })
        {
            try
            {
                using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                using var r = await http.SendAsync(req);
                var html = await r.Content.ReadAsStringAsync();
                var rx = url.Contains("duckduckgo") ? new Regex("class=\"result__snippet\"[^>]*>([\\s\\S]*?)</a>", RegexOptions.IgnoreCase) : new Regex("<p[^>]*class=\"b_lineclamp[^\"]*\"[^>]*>([\\s\\S]*?)</p>", RegexOptions.IgnoreCase);
                foreach (Match m in rx.Matches(html))
                {
                    var t = Clean(m.Groups[1].Value);
                    if (Rel(t) && !found.Contains(t)) found.Add(t.Length > 380 ? t.Substring(0, 380) + "…" : t);
                    if (found.Count >= 2) break;
                }
                LogAdd("Guide succès : recherche « " + q + " » → " + found.Count + " extrait(s) (" + (url.Contains("duckduckgo") ? "DuckDuckGo" : "Bing") + ", HTTP " + (int)r.StatusCode + ")");
            }
            catch (Exception ex) { LogAdd("Guide succès : recherche impossible (" + (url.Contains("duckduckgo") ? "DuckDuckGo" : "Bing") + ") : " + ex.Message); }
            if (found.Count > 0) break;
        }
        return found.Count == 0 ? null : string.Join("\n• ", found.Prepend("")).TrimStart('\n', ' ') + "\n— source : recherche web";
    }

    void SaveTrophyGuide(string key, string text) { try { guideTrophy[key] = text; Json.Write(GuideTrophyFile, guideTrophy); } catch { } }
}
