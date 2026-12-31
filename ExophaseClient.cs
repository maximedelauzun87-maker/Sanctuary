using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>
/// Exophase n'a pas d'API publique : on lit le résumé de la page publique du profil
/// (https://www.exophase.com/user/PSEUDO/) — total et détail par plateforme (Steam, PlayStation, Xbox, Epic, GOG, EA, Ubisoft, Nintendo…).
/// La liste des jeux est chargée en JavaScript par Exophase et n'est pas lue.
/// </summary>
public class ExophaseClient
{
    static readonly HttpClient http = Make();
    readonly Config cfg;
    readonly Action<string> log;

    static HttpClient Make()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        h.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
        return h;
    }

    public ExophaseClient(Config cfg, Action<string> log) { this.cfg = cfg; this.log = log; }

    public bool Configured => !string.IsNullOrWhiteSpace(cfg.ExophaseUser);

    static readonly (string Key, string Label)[] Platforms =
    {
        ("Steam", "Steam"), ("PSN", "PlayStation"), ("Xbox", "Xbox"), ("Nintendo", "Nintendo"), ("Epic", "Epic"),
        ("Ubisoft", "Ubisoft"), ("EA", "EA App"), ("GOG", "GOG"), ("Retro", "RetroAchievements"), ("GPlay", "Google Play"),
    };

    internal string UserName()
    {
        var u = (cfg.ExophaseUser ?? "").Trim().TrimStart('@');
        var m = Regex.Match(u, @"exophase\.com/(?:user|account)/([^/?#]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : u;
    }

    /// <summary>Résumé : total puis détail par plateforme. Lecture directe, puis navigateur intégré si Exophase refuse (403).</summary>
    public async Task<(string Total, List<(string Label, int Count)> Parts)> SummaryAsync()
    {
        var name = UserName();
        var url = $"https://www.exophase.com/user/{Uri.EscapeDataString(name)}/";
        string text = null;
        try
        {
            using var r = await http.GetAsync(url);
            if ((int)r.StatusCode == 404) throw new Exception($"profil « {name} » introuvable sur Exophase");
            if (r.IsSuccessStatusCode)
            {
                var html = await r.Content.ReadAsStringAsync();
                html = Regex.Replace(html, @"<(script|style)\b.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                text = WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]+>", " "));
            }
            else log?.Invoke($"Exophase : HTTP {(int)r.StatusCode} en lecture directe, ouverture du navigateur intégré");
        }
        catch (HttpRequestException ex) { log?.Invoke("Exophase : " + ex.Message); }

        if (text == null || !text.Contains("achievements", StringComparison.OrdinalIgnoreCase))
            text = await await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                () => ExophaseWindow.GetTextAsync(url, System.Windows.Application.Current.MainWindow));

        return Parse(text);
    }

    (string Total, List<(string Label, int Count)> Parts) Parse(string text)
    {
        text = Regex.Replace(text, @"\s+", " ");
        var parts = new List<(string, int)>();
        foreach (var (key, label) in Platforms)
        {
            // « Steam 5,633 » ou « 5,633 Steam » (l'ordre dépend de la page)
            var m = Regex.Match(text, $@"\b{key}\b\s*:?\s*(\d[\d,.]*)", RegexOptions.IgnoreCase);
            var m2 = Regex.Match(text, $@"(?<![\d,.])(\d[\d,.]*)\s*{key}\b", RegexOptions.IgnoreCase);
            // sur la barre du profil, le nombre précède le nom (« 2,215 PSN 2,185 XBOX … ») : on le lit en premier
            string num = m2.Success ? m2.Groups[1].Value : m.Success ? m.Groups[1].Value : null;
            if (num != null && int.TryParse(Regex.Replace(num, @"[^\d]", ""), out var n)) parts.Add((label, n));
        }

        var tm = Regex.Match(text, @"total of\s+([\d,.]+)\s+trophies", RegexOptions.IgnoreCase);
        string total = tm.Success ? tm.Groups[1].Value : null;
        if (parts.Count == 0 && total == null)
        {
            log?.Invoke("Exophase : rien reconnu dans la page. Début du texte : " + (text.Length > 600 ? text.Substring(0, 600) : text));
            throw new Exception("page lue mais aucun total reconnu (profil privé ou page modifiée) — voir le journal");
        }
        total ??= parts.Sum(p => p.Item2).ToString("N0");
        return (total, parts.OrderByDescending(p => p.Item2).ToList());
    }

    /// <summary>Profil Exophase Retro (exophase.com/retro/user/...) : temps de jeu par jeu (titre -> minutes). Lit le texte de la page : titre, console, puis durée « 44h 57m ».</summary>
    public async Task<Dictionary<string, double>> RetroTimesAsync()
    {
        var url = $"https://www.exophase.com/retro/user/{Uri.EscapeDataString(UserName())}/";
        var text = await await System.Windows.Application.Current.Dispatcher.InvokeAsync(
            () => ExophaseWindow.GetRetroTextAsync(url, System.Windows.Application.Current.MainWindow, log));
        var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0).ToList();
        var tm = new Regex(@"(?:^|\s)(?:(\d+)\s?h(?:\s*(\d+)\s?m)?|(\d+)\s?m)$", RegexOptions.IgnoreCase);          // « 44h 57m », « 14h », « 39m » en fin de ligne
        var res = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Count; i++)
        {
            var m = tm.Match(lines[i]);
            if (!m.Success) continue;
            double min = m.Groups[3].Success ? double.Parse(m.Groups[3].Value)
                : double.Parse(m.Groups[1].Value) * 60 + (m.Groups[2].Success ? double.Parse(m.Groups[2].Value) : 0);
            if (min <= 0) continue;
            var before = lines[i].Substring(0, m.Index).Trim();          // texte avant la durée sur la même ligne (console), sinon la console est sur la ligne précédente
            string title;
            if (before.Length > 0) title = lines[i - 1];
            else { if (i < 2 || lines[i - 1].Length > 25) continue; title = lines[i - 2]; }
            if (title.Equals("RA", StringComparison.OrdinalIgnoreCase) && i >= 3) title = lines[i - (before.Length > 0 ? 2 : 3)];
            if (title.Length < 2 || title.Length > 120 || tm.IsMatch(title)) continue;
            if (!res.TryGetValue(title, out var old) || min > old) res[title] = min;
        }
        if (res.Count == 0) log?.Invoke("Exophase Retro : page lue (" + lines.Count + " lignes), aucune durée reconnue. Début : " + string.Join(" | ", lines.Take(70)).Substring(0, Math.Min(1800, string.Join(" | ", lines.Take(70)).Length)));
        log?.Invoke($"Exophase Retro : {res.Count} jeux avec un temps de jeu" + (res.Count > 0 ? " · ex. " + string.Join(", ", res.Take(3).Select(x => $"{x.Key} {x.Value / 60:0.#} h")) : ""));
        return res;
    }

    /// <summary>Liste des jeux du profil (succès obtenus / total), lue depuis l'API interne d'Exophase via le navigateur intégré.</summary>
    public async Task<List<AchGame>> GamesAsync()
    {
        var url = $"https://www.exophase.com/user/{Uri.EscapeDataString(UserName())}/";
        string json = null; Exception lastEx = null;
        for (int attempt = 0; attempt < 2 && json == null; attempt++)          // « Failed to fetch » arrive parfois : on réessaie une fois avant de renoncer (sinon succès, dates et temps restent vides)
        {
            try
            {
                json = await await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                    () => ExophaseWindow.GetGamesJsonAsync(url, System.Windows.Application.Current.MainWindow, log));
            }
            catch (Exception ex0)
            {
                lastEx = ex0; log?.Invoke($"Exophase : lecture des jeux, essai {attempt + 1} sur 2 échoué ({ex0.Message})");
                if (attempt == 0) await Task.Delay(6000);
            }
        }
        if (json == null) throw lastEx ?? new Exception("lecture des jeux impossible");
        var arr = System.Text.Json.Nodes.JsonNode.Parse(json)?["games"] as System.Text.Json.Nodes.JsonArray;
        if (arr == null || arr.Count == 0) throw new Exception("liste de jeux vide");
        log?.Invoke($"Exophase : {arr.Count} jeux reçus. Exemple : " + Cut(arr[0]?.ToJsonString(), 900));

        var list = new List<AchGame>(); var diagSeen = new HashSet<string>();
        foreach (var g in arr)
        {
            if (g is not System.Text.Json.Nodes.JsonObject o) continue;
            var meta = o["meta"] as System.Text.Json.Nodes.JsonObject ?? o;
            string title = Str(meta, "title", "name") ?? Str(o, "title", "name");
            if (string.IsNullOrWhiteSpace(title)) continue;
            int earned = Num(o, "earned_awards", "earned", "achievements_earned", "awards_earned", "trophies_earned");
            int total = Num(meta, "total_awards", "total", "awards", "achievements_total");
            if (total == 0) total = Num(o, "total_awards", "total", "achievements_total");
            var platform = Str(meta, "platform", "platform_name", "service") ?? Str(o, "platform", "platform_name", "service")
                ?? FirstOfArray(meta, "platforms") ?? FirstOfArray(o, "platforms");
            double last = FindLast(o, 0);
            var links = new Dictionary<string, string>();
            CollectLinks(o, "", links, 0);
            double playMin = FindPlayMinutes(o, 0);
            if (title.Contains("grand theft auto vi", StringComparison.OrdinalIgnoreCase) || (diagSeen.Count < 10 && diagSeen.Add(platform ?? "?")))          // diagnostic temporaire : GTA VI et un exemple par plateforme (Sony, Nintendo, Xbox…) : ce qu'Exophase envoie et ce que Sanctuary en retient
                log?.Invoke("Exophase diagnostic [" + (platform ?? "?") + "] « " + title + " » : obtenus " + earned + " / " + total + ", temps " + playMin + " min, dernière partie " + last + ", adresses " + links.Count + ". Fiche : " + Cut(o.ToJsonString(), 1500));
            list.Add(new AchGame
            {
                Source = "exo", Name = title, Icon = Image(meta) ?? Image(o), Earned = earned, Total = total,
                Detail = platform ?? "", Last = last > 1e11 ? last / 1000 : last, Links = links.Count > 0 ? links : null, Minutes = playMin,
            });
        }
        log?.Invoke($"Exophase : {list.Count(x => x.Last > 0)} jeu(x) sur {list.Count} avec une date de dernière partie.");
        if (list.Count == 0) throw new Exception("jeux reçus mais aucun titre reconnu — voir le journal");
        return list;
    }

    /// <summary>Temps de jeu (en minutes) trouvé dans la fiche d'un jeu : champ « playtime / play_time / time_played… » (heures ou secondes détectées par le nom du champ).</summary>
    static double FindPlayMinutes(System.Text.Json.Nodes.JsonNode n, int depth)
    {
        if (depth > 3 || n is not System.Text.Json.Nodes.JsonObject o) return 0;
        foreach (var kv in o)
        {
            var k = kv.Key.ToLowerInvariant();
            if ((k.Contains("playtime") || k.Contains("play_time") || k.Contains("time_played") || k.Contains("timeplayed") || k.Contains("minutes_played") || k.Contains("hours_played")) && !k.Contains("last"))
            {
                var d = IgdbClient.D(kv.Value);
                if (d != null && d.Value > 0) return k.Contains("hour") ? d.Value * 60 : k.Contains("sec") ? d.Value / 60 : d.Value;
            }
        }
        foreach (var kv in o) { var r = FindPlayMinutes(kv.Value, depth + 1); if (r > 0) return r; }
        return 0;
    }

    /// <summary>Toutes les adresses http(s) de la fiche d'un jeu (hors images), avec leur nom de champ.</summary>
    static void CollectLinks(System.Text.Json.Nodes.JsonNode n, string path, Dictionary<string, string> into, int depth)
    {
        if (depth > 3 || n == null) return;
        if (n is System.Text.Json.Nodes.JsonObject o)
        {
            foreach (var kv in o)
            {
                if (kv.Key.Equals("images", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("image", StringComparison.OrdinalIgnoreCase)) continue;
                var p = path.Length == 0 ? kv.Key : path + "." + kv.Key;
                if (kv.Value is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) && s.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    into[p] = s;
                else CollectLinks(kv.Value, p, into, depth + 1);
            }
        }
    }

    /// <summary>Lit la liste des succès d'un jeu (débloqués ou non) : essaie les adresses trouvées dans la fiche du jeu.</summary>
    public async Task<List<AchItem>> AchievementsAsync(AchGame g)
    {
        if (g.Links == null || g.Links.Count == 0)
            throw new Exception("adresses du jeu inconnues : attendez la prochaine actualisation automatique des succès");
        var cands = g.Links.OrderBy(kv => Rank(kv.Key)).Select(kv => kv.Value).Distinct().Take(4).ToList();
        var profile = $"https://www.exophase.com/user/{Uri.EscapeDataString(UserName())}/";
        ExophaseWindow.Silent = true;
        try
        {
            foreach (var url in cands)
            {
                string text;
                try
                {
                    text = await await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                        () => ExophaseWindow.FetchUrlAsync(profile, url, System.Windows.Application.Current.MainWindow, log));
                }
                catch (Exception ex) { log?.Invoke($"Exophase succès {url} : {ex.Message}"); continue; }
                log?.Invoke($"Exophase succès « {g.Name} » {url} → " + Cut(text, 500));
                var items = ParseItems(text);
                if (items.Count > 0) return items;
            }
        }
        finally { ExophaseWindow.Silent = false; }
        throw new Exception("liste des succès illisible (voir le journal : envoyez-moi les lignes « Exophase succès »)");
    }

    static string Slugify(string s)
    {
        var d = (s ?? "").Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var c in d)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join("-", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    static string PlatformSuffix(string detail)
    {
        var d = MainWindow.NormName(detail ?? "");
        if (d.Contains("xboxseries")) return "xbox-series";
        if (d.Contains("xboxone")) return "xbox-one";
        if (d.Contains("xbox360")) return "xbox-360";
        if (d.Contains("xbox")) return "xbox-one";
        if (d.Contains("ps5") || d.Contains("playstation5")) return "ps5";
        if (d.Contains("ps4") || d.Contains("playstation4")) return "ps4";
        if (d.Contains("ps3") || d.Contains("playstation3")) return "ps3";
        if (d.Contains("vita")) return "ps-vita";
        if (d.Contains("steam") || d.Contains("pc") || d.Contains("windows")) return "steam";
        return "";
    }

    /// <summary>Adresses candidates de la page « achievements » du jeu sur Exophase (version française).</summary>
    internal List<string> GamePageUrls(AchGame g)
    {
        var slugs = new List<string>();
        if (g.Links != null)
            foreach (var u in g.Links.Values)
            {
                var m = System.Text.RegularExpressions.Regex.Match(u, @"exophase\.com/game/([^/?#]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success && !slugs.Contains(m.Groups[1].Value)) slugs.Add(m.Groups[1].Value);
            }
        var suf = PlatformSuffix(g.Detail);
        var baseSlug = Slugify(g.Name);
        if (suf != "") slugs.Add(baseSlug + "-" + suf);
        slugs.Add(baseSlug);
        return slugs.Distinct().Select(s => $"https://www.exophase.com/game/{s}/achievements/fr/").ToList();
    }

    /// <summary>Lit la page des succès du jeu sur Exophase (titres et descriptions en français, points, rareté).</summary>
    public async Task<List<AchItem>> GameAchievementsAsync(AchGame g)
    {
        var urls = GamePageUrls(g);
        ExophaseWindow.Silent = true;
        try
        {
            foreach (var url in urls)
            {
                string json;
                try
                {
                    json = await await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                        () => ExophaseWindow.GetAchPageAsync(url, System.Windows.Application.Current.MainWindow, log, 45));
                }
                catch (Exception ex) { log?.Invoke($"Exophase page {url} : {ex.Message}"); continue; }
                var items = ParseGamePage(json);
                log?.Invoke($"Exophase page {url} → {items.Count} succès");
                if (items.Count > 0) return items;
            }
        }
        finally { ExophaseWindow.Silent = false; }
        throw new Exception("page des succès introuvable sur Exophase pour « " + g.Name + " » (" + g.Detail + ")");
    }

    static readonly System.Text.RegularExpressions.Regex RxPct = new(@"(\d+(?:[.,]\d+)?)\s*%");
    static readonly System.Text.RegularExpressions.Regex RxMonthDate = new(@"\b\d{1,2}\s+(janv|févr|fevr|mars|avr|mai|juin|juil|août|aout|sept|oct|nov|déc|dec)[a-zéû\.]*\s+\d{4}|\b(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+\d{1,2},?\s+\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly System.Text.RegularExpressions.Regex RxAgo = new(@"\bil y a\b|\bago\b|\b(hier|yesterday)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly System.Text.RegularExpressions.Regex RxDate = new(@"\b\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}\b|\b\d{4}-\d{2}-\d{2}\b");

    static List<AchItem> ParseGamePage(string json)
    {
        var res = new List<AchItem>();
        if (System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json) is not System.Text.Json.Nodes.JsonArray rows) return res;
        int fr = 0, n = 0;
        foreach (var r in rows)
        {
            var title = (r?["title"]?.ToString() ?? "").Trim();
            if (title.Length == 0) continue;
            var lines = (r["text"]?.ToString() ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var it = new AchItem { Title = title, Icon = r["img"]?.ToString(), Url = r["url"]?.ToString() };
            // état lu dans les classes CSS de la ligne (« earned / unlocked » ou « locked / unearned »)
            var cls = (r["cls"]?.ToString() ?? "").ToLowerInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(cls, @"unearned|not-earned|notearned|locked|unachieved|incomplete")) it.Earned = false;
            else if (System.Text.RegularExpressions.Regex.IsMatch(cls, @"\bearned\b|[\s_-]earned|unlocked|achieved|complete")) it.Earned = true;
            foreach (var l in lines)
            {
                if (l == title) continue;
                if (int.TryParse(l, out var pts)) { it.Points = pts; continue; }
                var m = RxPct.Match(l);
                if (m.Success && l.Length < 30 && !it.Rarity.HasValue)
                { if (double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) it.Rarity = p; continue; }
                // dates écrites avec le nom du mois (« 12 oct. 2026 », « Oct 12, 2026 ») ou « il y a 3 jours / 3 days ago » : succès débloqué
                if (l.Length < 48 && (RxMonthDate.IsMatch(l) || RxAgo.IsMatch(l)))
                {
                    DateTime dt2;
                    var clean = l.Replace("Débloqué le", "").Replace("Unlocked", "").Replace("Earned", "").Replace("à", " ").Replace("@", " ").Trim();
                    if (RxAgo.IsMatch(l)) { it.Earned = true; continue; }
                    if (DateTime.TryParse(clean, new System.Globalization.CultureInfo("fr-FR"), System.Globalization.DateTimeStyles.AssumeLocal, out dt2)
                        || DateTime.TryParse(clean, new System.Globalization.CultureInfo("en-US"), System.Globalization.DateTimeStyles.AssumeLocal, out dt2))
                    { if (dt2.Year >= 2000 && dt2 <= DateTime.Now.AddDays(1)) { it.Earned = true; it.Date = new DateTimeOffset(dt2).ToUnixTimeSeconds(); continue; } }
                }
                var d = RxDate.Match(l);
                if (d.Success && l.Length < 40)
                {
                    if (DateTime.TryParse(l, new System.Globalization.CultureInfo("fr-FR"), System.Globalization.DateTimeStyles.AssumeLocal, out var dt))
                    { if (dt.Year >= 2000 && dt <= DateTime.Now.AddDays(1)) { it.Earned = true; it.Date = new DateTimeOffset(dt).ToUnixTimeSeconds(); } }
                    continue;
                }
                if (it.Desc.Length == 0 && l.Length > 3) it.Desc = l;
            }
            n++;
            var low = " " + (it.Title + " " + it.Desc).ToLowerInvariant() + " ";
            if (low.Any(c => "éèêàçùôî".Contains(c)) || low.Contains(" le ") || low.Contains(" la ") || low.Contains(" les ") || low.Contains(" de ") || low.Contains(" du ")) fr++;
            res.Add(it);
        }
        var lang = n > 0 && fr * 4 >= n ? "fr" : "en";
        foreach (var i in res) i.Lang = lang;
        return res;
    }

    static int Rank(string key)
    {
        var k = key.ToLowerInvariant();
        if (k.Contains("award") || k.Contains("earned")) return 0;
        if (k.Contains("achiev") || k.Contains("trophy")) return 1;
        if (k.Contains("endpoint")) return 2;
        return 3;
    }

    /// <summary>Premier tableau d'objets à titre dans la réponse : un objet par succès.</summary>
    public static List<AchItem> ParseItems(string json)
    {
        var res = new List<AchItem>();
        System.Text.Json.Nodes.JsonNode root;
        try { root = System.Text.Json.Nodes.JsonNode.Parse(json); } catch { return res; }
        var queue = new Queue<System.Text.Json.Nodes.JsonNode>();
        queue.Enqueue(root);
        System.Text.Json.Nodes.JsonArray found = null;
        int guard = 0;
        while (queue.Count > 0 && guard++ < 400 && found == null)
        {
            var n = queue.Dequeue();
            if (n is System.Text.Json.Nodes.JsonArray a)
            {
                if (a.Count > 0 && a[0] is System.Text.Json.Nodes.JsonObject f && (Str(f, "title", "name") != null || f["meta"] is System.Text.Json.Nodes.JsonObject)) { found = a; break; }
                foreach (var x in a) if (x != null) queue.Enqueue(x);
            }
            else if (n is System.Text.Json.Nodes.JsonObject o) foreach (var kv in o) if (kv.Value != null) queue.Enqueue(kv.Value);
        }
        if (found == null) return res;
        foreach (var x in found)
        {
            if (x is not System.Text.Json.Nodes.JsonObject o) continue;
            var meta = o["meta"] as System.Text.Json.Nodes.JsonObject ?? o;
            var title = Str(meta, "title", "name") ?? Str(o, "title", "name");
            if (string.IsNullOrWhiteSpace(title)) continue;
            bool? earned = null;
            double date = 0;
            foreach (var src in new[] { o, meta })
            {
                foreach (var k in new[] { "earned", "unlocked", "is_earned", "achieved", "is_unlocked" })
                    if (src[k] is System.Text.Json.Nodes.JsonValue v)
                    {
                        if (v.TryGetValue<bool>(out var b)) earned = b;
                        else if (IgdbClient.D(v) is double d) earned = d != 0;
                    }
                foreach (var k in new[] { "earned_at", "date_earned", "earned_date", "timestamp", "unlocked_at", "date" })
                    if (src[k] is System.Text.Json.Nodes.JsonValue v && IgdbClient.D(v) is double t && t > 0) { date = t > 1e11 ? t / 1000 : t; earned ??= true; }
            }
            res.Add(new AchItem
            {
                Title = title, Desc = Str(meta, "description", "desc", "text", "summary") ?? Str(o, "description", "desc", "text") ?? "",
                Earned = earned, Icon = Image(meta) ?? Image(o), Date = date,
            });
        }
        return res;
    }

    static string Cut(string s, int n) => s == null ? "" : s.Length > n ? s.Substring(0, n) : s;

    static string Str(System.Text.Json.Nodes.JsonObject o, params string[] keys)
    {
        foreach (var k in keys)
            if (o[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)) return s;
        return null;
    }

    /// <summary>Date de dernière partie d'un jeu (secondes Unix) : cherche un champ « lastplayed / last_played… » (nombre en secondes ou en millisecondes, ou date écrite), même dans un sous-objet.</summary>
    static double FindLast(System.Text.Json.Nodes.JsonNode n, int depth)
    {
        if (depth > 3 || n is not System.Text.Json.Nodes.JsonObject o) return 0;
        double best = 0;
        foreach (var kv in o)
        {
            var k = kv.Key.ToLowerInvariant().Replace("_", "");
            if (k.Contains("lastplayed") || k == "lastplay" || k.Contains("lastplaytime"))
            {
                double v = 0;
                var d = IgdbClient.D(kv.Value);
                if (d != null) v = d.Value;
                else if (kv.Value is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var str) && !string.IsNullOrWhiteSpace(str))
                {
                    if (double.TryParse(str, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dn)) v = dn;
                    else if (DateTimeOffset.TryParse(str, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)) v = dt.ToUnixTimeSeconds();
                }
                if (v > 1e11) v /= 1000;
                if (v > best) best = v;
            }
            else if (kv.Value is System.Text.Json.Nodes.JsonObject) { var r = FindLast(kv.Value, depth + 1); if (r > best) best = r; }
        }
        return best;
    }

    static int Num(System.Text.Json.Nodes.JsonObject o, params string[] keys)
    {
        foreach (var k in keys)
        {
            var d = IgdbClient.D(o[k]);
            if (d != null) return (int)d.Value;
        }
        return 0;
    }

    static string FirstOfArray(System.Text.Json.Nodes.JsonObject o, string key) =>
        o[key] is System.Text.Json.Nodes.JsonArray a && a.Count > 0
            ? (a[0] is System.Text.Json.Nodes.JsonObject po ? Str(po, "name", "title", "slug") : IgdbClient.S(a[0])) : null;

    /// <summary>Première adresse d'image trouvée dans « images » (ou à défaut un champ image/icon).</summary>
    static string Image(System.Text.Json.Nodes.JsonObject o)
    {
        if (o["images"] is System.Text.Json.Nodes.JsonObject im)
            foreach (var kv in im)
            {
                var s = IgdbClient.S(kv.Value);
                if (s != null && s.StartsWith("http")) return s;
            }
        return Str(o, "image", "icon", "cover", "img");
    }

    public async Task<string> TestAsync()
    {
        if (!Configured) return "Saisissez votre pseudo Exophase.";
        try
        {
            var (total, parts) = await SummaryAsync();
            return $"✔ Profil lu : {total} trophées/succès — " + string.Join(", ", parts.Select(p => $"{p.Label} {p.Count:N0}"));
        }
        catch (Exception ex) { return "✖ " + ex.Message; }
    }
}
