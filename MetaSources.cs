using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Métadonnées trouvées sur un site (Steam, Wikipédia).</summary>
public class WebMeta
{
    public string Source { get; set; }
    public string Description { get; set; }
    public string Developer { get; set; }
    public string Publisher { get; set; }
    public string Released { get; set; }
    public string Image { get; set; }
    public bool English { get; set; }            // description en anglais (IGDB) : à traduire
    public bool TriedIgdb { get; set; }          // IGDB déjà interrogé (clé présente) pour ce jeu
    public List<string> Genres { get; set; } = new();
    public List<string> Platforms { get; set; } = new();
}

/// <summary>Un résultat de recherche par nom (façon LaunchBox) : liste à choisir puis fiche complète.</summary>
public class MetaHit
{
    public string Source, Title, Image, Year, PlatformsText;
    public WebMeta Meta;            // déjà complet (IGDB)
    public int SteamApp;            // à compléter via Steam
    public int RawgId;                  // à compléter via RAWG
    public int IgdbGameId;              // à compléter via IGDB
}

/// <summary>Cherche descriptif, développeur, éditeur, genres et date de sortie sur des sites sans clé API : fiche Steam (en français), puis Wikipédia en français.</summary>
public static class MetaSources
{
    static readonly Dictionary<string, WebMeta> cache = new();
    static string CacheFile => System.IO.Path.Combine(Paths.Data, "meta_cache3.json");
    static bool loaded;
    public static string LastIgdbError;

    public static void Forget(string name) { lock (cache) { Load(); cache.Remove(Norm(name)); } }

    static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^a-z0-9]+", "");

    static void Load()
    {
        if (loaded) return; loaded = true;
        try { foreach (var kv in Json.Read<Dictionary<string, WebMeta>>(CacheFile) ?? new()) cache[kv.Key] = kv.Value; } catch { }
    }

    public static async Task<WebMeta> FetchAsync(HttpClient http, Game g, Action<string> log = null, string igdbId = null, string igdbSecret = null)
    {
        var key = Norm(g.Name);
        if (key.Length == 0) return null;
        bool hasIgdb = !string.IsNullOrWhiteSpace(igdbId) && !string.IsNullOrWhiteSpace(igdbSecret);
        lock (cache) { Load(); if (cache.TryGetValue(key, out var c) && (c.TriedIgdb || !hasIgdb)) return c.Source == null ? null : c; }
        WebMeta m = null;
        bool igdbErr = false;
        // 1) IGDB d'abord (clé Twitch gratuite dans Paramètres) : c'est la source de la description
        if (hasIgdb)
        {
            try { m = await IgdbAsync(http, g, igdbId.Trim(), igdbSecret.Trim()); LastIgdbError = null; }
            catch (Exception ex) { igdbErr = true; LastIgdbError = ex.Message; log?.Invoke("IGDB (métadonnées) : " + ex.Message); }
        }
        // 2) Steam puis Wikipédia : seulement pour ce qu'IGDB n'a pas donné
        if (m == null || string.IsNullOrWhiteSpace(m.Description) || string.IsNullOrEmpty(m.Developer) || m.Genres.Count == 0 || string.IsNullOrEmpty(m.Released))
        {
            WebMeta st = null;
            try { st = await SteamAsync(http, g); } catch (Exception ex) { log?.Invoke("Steam (métadonnées) : " + ex.Message); }
            if (st != null)
            {
                if (m == null) m = st;
                else
                {
                    if (string.IsNullOrWhiteSpace(m.Description)) { m.Description = st.Description; m.English = st.English; }
                    if (string.IsNullOrEmpty(m.Developer)) m.Developer = st.Developer;
                    if (string.IsNullOrEmpty(m.Publisher)) m.Publisher = st.Publisher;
                    if (string.IsNullOrEmpty(m.Released)) m.Released = st.Released;
                    if (m.Genres.Count == 0) m.Genres = st.Genres;
                    m.Source += " + Steam";
                }
            }
        }
        if (m == null || string.IsNullOrWhiteSpace(m.Description))
        {
            WebMeta w = null;
            try { w = await WikiAsync(http, g); } catch (Exception ex) { log?.Invoke("Wikipédia : " + ex.Message); }
            if (w != null) { if (m == null) m = w; else { m.Description = w.Description; m.English = false; m.Source = m.Source + " + Wikipédia"; } }
        }
        lock (cache)
        {
            // une erreur IGDB (clé refusée, réseau) n'est pas mémorisée : on réessaiera au prochain lancement
            if (hasIgdb && igdbErr) return m;
            var store = m ?? new WebMeta();
            store.TriedIgdb = hasIgdb;
            cache[key] = store;
            try { Json.Write(CacheFile, cache); } catch { }
        }
        return m;
    }

    /// <summary>Description en français d'un jeu : Steam (en français) puis Wikipédia (fr) ; null si aucun des deux n'en a.</summary>
    public static async Task<string> FrenchDescAsync(HttpClient http, string title, int steamApp = 0)
    {
        try { var st = await SteamAsync(http, new Game { Name = title, SteamApp = steamApp }); if (st != null && !string.IsNullOrWhiteSpace(st.Description)) return st.Description; } catch { }
        try { var w = await WikiAsync(http, new Game { Name = title }); if (w != null && !string.IsNullOrWhiteSpace(w.Description)) return w.Description; } catch { }
        return null;
    }

    static string Strip(string html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        html = Regex.Replace(html, @"<br\s*/?>|</p>|</li>|</h\d>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<[^>]+>", "");
        html = System.Net.WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"[ \t]+", " ");
        html = Regex.Replace(html, @"\n\s*\n+", "\n\n").Trim();
        return html.Length == 0 ? null : html;
    }

    static async Task<string> GetAsync(HttpClient http, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "RAWGame/1.0 (bibliotheque de jeux personnelle)");
        req.Headers.TryAddWithoutValidation("Accept-Language", "fr-FR,fr;q=0.9");
        using var r = await http.SendAsync(req);
        return r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync() : null;
    }

    // ---------------------------------------------------------------- Steam
    static async Task<WebMeta> SteamAsync(HttpClient http, Game g)
    {
        int app = g.SteamApp > 0 ? g.SteamApp : 0;
        var name = Regex.Replace(g.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Replace("™", "").Replace("®", "").Trim();
        if (app == 0)
        {
            var js = await GetAsync(http, "https://store.steampowered.com/api/storesearch/?l=french&cc=fr&term=" + Uri.EscapeDataString(name));
            if (js == null) return null;
            var n = Norm(name);
            var items = (JsonNode.Parse(js)?["items"] as JsonArray)?.Where(x => x != null).ToList() ?? new();
            var hit = items.FirstOrDefault(x => Norm(x["name"]?.ToString()) == n);
            if (hit == null) return null;                    // mieux vaut rien que la fiche d'un autre jeu
            app = hit["id"]?.GetValue<int>() ?? 0;
        }
        if (app == 0) return null;
        var d = await GetAsync(http, $"https://store.steampowered.com/api/appdetails?appids={app}&l=french&cc=fr");
        var data = d == null ? null : JsonNode.Parse(d)?[app.ToString()]?["data"];
        if (data == null) return null;
        var m = new WebMeta { Source = "Steam", Image = data["header_image"]?.ToString() };
        var shortD = Strip(data["short_description"]?.ToString());
        var about = Strip(data["about_the_game"]?.ToString());
        m.Description = about != null && about.Length > (shortD?.Length ?? 0) ? (about.Length > 1400 ? about.Substring(0, 1400).TrimEnd() + "…" : about) : shortD;
        m.Developer = string.Join(", ", (data["developers"] as JsonArray)?.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)) ?? Enumerable.Empty<string>());
        m.Publisher = string.Join(", ", (data["publishers"] as JsonArray)?.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)) ?? Enumerable.Empty<string>());
        m.Released = data["release_date"]?["date"]?.ToString();
        if (data["genres"] is JsonArray ga) foreach (var x in ga) { var s = x?["description"]?.ToString(); if (!string.IsNullOrEmpty(s)) m.Genres.Add(s); }
        return m;
    }

    // ---------------------------------------------------------------- IGDB
    static string igdbToken; static DateTime igdbExpires;

    static async Task<WebMeta> IgdbAsync(HttpClient http, Game g, string id, string secret)
    {
        if (igdbToken == null || DateTime.UtcNow >= igdbExpires)
        {
            using var tr = new HttpRequestMessage(HttpMethod.Post, $"https://id.twitch.tv/oauth2/token?client_id={Uri.EscapeDataString(id)}&client_secret={Uri.EscapeDataString(secret)}&grant_type=client_credentials");
            using var tres = await http.SendAsync(tr);
            if (!tres.IsSuccessStatusCode) throw new Exception("identifiants IGDB refusés");
            var tj = JsonNode.Parse(await tres.Content.ReadAsStringAsync());
            igdbToken = tj?["access_token"]?.ToString();
            igdbExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, (tj?["expires_in"]?.GetValue<int>() ?? 3600) - 120));
        }
        var name = Regex.Replace(g.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Replace("™", "").Replace("®", "").Replace("\"", "").Trim();
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
        {
            Content = new StringContent($"search \"{name}\"; fields name,summary,first_release_date,genres.name,involved_companies.developer,involved_companies.publisher,involved_companies.company.name; limit 10;", System.Text.Encoding.UTF8, "text/plain"),
        };
        req.Headers.TryAddWithoutValidation("Client-ID", id);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + igdbToken);
        using var r = await http.SendAsync(req);
        if (!r.IsSuccessStatusCode) { if ((int)r.StatusCode is 401 or 403) igdbToken = null; return null; }
        var arr = JsonNode.Parse(await r.Content.ReadAsStringAsync()) as JsonArray;
        var n = Norm(name);
        var hit = arr?.FirstOrDefault(x => x != null && Norm(x["name"]?.ToString()) == n);
        if (hit == null) return null;
        var m = new WebMeta { Source = "IGDB", Description = hit["summary"]?.ToString(), English = true };
        if (hit["first_release_date"] != null) m.Released = DateTimeOffset.FromUnixTimeSeconds(hit["first_release_date"].GetValue<long>()).ToString("dd/MM/yyyy");
        if (hit["genres"] is JsonArray ga) foreach (var x in ga) { var s = x?["name"]?.ToString(); if (!string.IsNullOrEmpty(s)) m.Genres.Add(s); }
        var devs = new List<string>(); var pubs = new List<string>();
        if (hit["involved_companies"] is JsonArray ic)
            foreach (var c in ic)
            {
                var cn = c?["company"]?["name"]?.ToString(); if (string.IsNullOrEmpty(cn)) continue;
                if (c["developer"]?.GetValue<bool>() == true) devs.Add(cn);
                if (c["publisher"]?.GetValue<bool>() == true) pubs.Add(cn);
            }
        m.Developer = string.Join(", ", devs); m.Publisher = string.Join(", ", pubs);
        return m;
    }

    // ---------------------------------------------------------------- Wikipédia (fr)
    static async Task<WebMeta> WikiAsync(HttpClient http, Game g)
    {
        var name = Regex.Replace(g.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Replace("™", "").Replace("®", "").Trim();
        var js = await GetAsync(http, "https://fr.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=4&srsearch=" + Uri.EscapeDataString(name + " jeu vidéo"));
        if (js == null) return null;
        var n = Norm(name);
        var hits = (JsonNode.Parse(js)?["query"]?["search"] as JsonArray)?.Where(x => x != null).ToList() ?? new();
        var hit = hits.FirstOrDefault(x => { var t = Norm(Regex.Replace(x["title"]?.ToString() ?? "", @"\s*\(.*?\)", "")); return t == n; });
        if (hit == null) return null;
        var title = hit["title"].ToString();
        var sum = await GetAsync(http, "https://fr.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_')));
        var j = sum == null ? null : JsonNode.Parse(sum);
        var ext = j?["extract"]?.ToString();
        if (string.IsNullOrWhiteSpace(ext)) return null;
        // refuse une page qui ne parle pas d'un jeu
        if (!Regex.IsMatch((j["description"]?.ToString() ?? "") + " " + ext, @"jeu|game|vidéo", RegexOptions.IgnoreCase)) return null;
        return new WebMeta { Source = "Wikipédia", Description = ext.Trim() };
    }

    // ---------------------------------------------------------------- sorties (calendrier, accueil) via IGDB
    static readonly Dictionary<string, string> IgdbPlat = new()
    {
        ["4"] = "6", ["187"] = "167", ["18"] = "48", ["186"] = "169", ["1"] = "49", ["7"] = "130", ["5"] = "14", ["6"] = "3", ["3"] = "39", ["21"] = "34",
        ["16"] = "9", ["14"] = "12", ["10"] = "41", ["11"] = "5", ["8"] = "37",
    };

    internal static async Task<JsonNode> IgdbPostAsync(HttpClient http, string endpoint, string body, string id, string secret)
    {
        await EnsureIgdbTokenAsync(http, id, secret);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/" + endpoint) { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/plain") };
        req.Headers.TryAddWithoutValidation("Client-ID", id);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + igdbToken);
        using var r = await http.SendAsync(req);
        if ((int)r.StatusCode is 401 or 403) { igdbToken = null; throw new Exception("identifiants IGDB refusés"); }
        if (!r.IsSuccessStatusCode) throw new Exception("IGDB HTTP " + (int)r.StatusCode);
        return JsonNode.Parse(await r.Content.ReadAsStringAsync());
    }

    static string IgdbWhere(string from, string to, string rawgPlatform)
    {
        long a = new DateTimeOffset(DateTime.Parse(from, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.Zero).ToUnixTimeSeconds();
        long b = new DateTimeOffset(DateTime.Parse(to, System.Globalization.CultureInfo.InvariantCulture).AddDays(1), TimeSpan.Zero).ToUnixTimeSeconds() - 1;
        var w = $"where first_release_date >= {a} & first_release_date <= {b} & version_parent = null";
        if (!string.IsNullOrEmpty(rawgPlatform) && IgdbPlat.TryGetValue(rawgPlatform, out var ip)) w += $" & platforms = ({ip})";
        return w + ";";
    }

    /// <summary>Jeux sortis ou à sortir entre deux dates (les plus attendus d'abord) ; identifiants locaux (négatifs).</summary>
    public static async Task<List<Game>> ReleasesAsync(HttpClient http, string id, string secret, string from, string to, string rawgPlatform, int limit = 100)
    {
        var res = new List<Game>();
        var js = await IgdbPostAsync(http, "games",
            $"fields id,name,slug,first_release_date,cover.image_id,genres.name,platforms.name,hypes,total_rating; {IgdbWhere(from, to, rawgPlatform)} sort hypes desc; limit {limit};", id.Trim(), secret.Trim());
        if (js is JsonArray arr)
            foreach (var x in arr)
            {
                var name = x?["name"]?.ToString(); if (string.IsNullOrWhiteSpace(name) || x["first_release_date"] == null) continue;
                var g = new Game
                {
                    Id = IgdbClient.IgdbBase + x["id"].GetValue<int>(), Name = name, Slug = x["slug"]?.ToString() ?? "",
                    Released = DateTimeOffset.FromUnixTimeSeconds(x["first_release_date"].GetValue<long>()).UtcDateTime.ToString("yyyy-MM-dd"),
                    Image = x["cover"]?["image_id"] != null ? $"https://images.igdb.com/igdb/image/upload/t_cover_big/{x["cover"]["image_id"]}.jpg" : null,
                    Rating = x["total_rating"] != null ? Math.Round(x["total_rating"].GetValue<double>() / 20, 1) : null,
                };
                if (x["genres"] is JsonArray ga) foreach (var q in ga) { var t = q?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) g.Genres.Add(t); }
                if (x["platforms"] is JsonArray pa) foreach (var q in pa) { var t = q?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) g.Platforms.Add(IgdbClient.PlatName(t)); }
                MetaOverrides.Apply(g);
                if (!res.Any(r => r.Id == g.Id)) res.Add(g);
            }
        return res;
    }

    public static async Task<int> ReleasesCountAsync(HttpClient http, string id, string secret, string from, string to, string rawgPlatform)
    {
        var js = await IgdbPostAsync(http, "games/count", IgdbWhere(from, to, rawgPlatform).TrimEnd(';') + ";", id.Trim(), secret.Trim());
        return js?["count"]?.GetValue<int>() ?? 0;
    }

    // ---------------------------------------------------------------- recherche par nom (façon LaunchBox)
    static async Task EnsureIgdbTokenAsync(HttpClient http, string id, string secret)
    {
        if (igdbToken != null && DateTime.UtcNow < igdbExpires) return;
        using var tr = new HttpRequestMessage(HttpMethod.Post, $"https://id.twitch.tv/oauth2/token?client_id={Uri.EscapeDataString(id)}&client_secret={Uri.EscapeDataString(secret)}&grant_type=client_credentials");
        using var tres = await http.SendAsync(tr);
        if (!tres.IsSuccessStatusCode) throw new Exception("identifiants IGDB refusés");
        var tj = JsonNode.Parse(await tres.Content.ReadAsStringAsync());
        igdbToken = tj?["access_token"]?.ToString();
        igdbExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, (tj?["expires_in"]?.GetValue<int>() ?? 3600) - 120));
    }

    /// <summary>Cherche des jeux par nom (IGDB si clé, sinon/et Steam) : titre, plateformes, année, jaquette.</summary>
    public static async Task<List<MetaHit>> SearchAsync(HttpClient http, string query, string igdbId, string igdbSecret, Action<string> log = null, string site = "all", string rawgKey = "")
    {
        var res = new List<MetaHit>();
        query = (query ?? "").Replace("\"", "").Trim();
        if (query.Length == 0) return res;
        site = (site ?? "all").ToLowerInvariant();
        if (site is "all" or "rawg") await RawgSearchAsync(http, query, rawgKey, res, log);
        if (site is "all" or "igdb" && !string.IsNullOrWhiteSpace(igdbId) && !string.IsNullOrWhiteSpace(igdbSecret))
        {
            try
            {
                await EnsureIgdbTokenAsync(http, igdbId.Trim(), igdbSecret.Trim());
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
                {
                    Content = new StringContent($"search \"{query}\"; fields name,summary,first_release_date,genres.name,platforms.name,cover.image_id,involved_companies.developer,involved_companies.publisher,involved_companies.company.name; limit 15;", System.Text.Encoding.UTF8, "text/plain"),
                };
                req.Headers.TryAddWithoutValidation("Client-ID", igdbId.Trim());
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + igdbToken);
                using var r = await http.SendAsync(req);
                if ((int)r.StatusCode is 401 or 403) igdbToken = null;
                if (r.IsSuccessStatusCode && JsonNode.Parse(await r.Content.ReadAsStringAsync()) is JsonArray arr)
                    foreach (var hit in arr)
                    {
                        if (hit == null) continue;
                        var m = new WebMeta { Source = "IGDB", Description = hit["summary"]?.ToString(), English = true };
                        string year = "";
                        if (hit["first_release_date"] != null)
                        {
                            var d = DateTimeOffset.FromUnixTimeSeconds(hit["first_release_date"].GetValue<long>());
                            m.Released = d.ToString("dd/MM/yyyy"); year = d.Year.ToString();
                        }
                        if (hit["genres"] is JsonArray ga) foreach (var x in ga) { var t = x?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) m.Genres.Add(t); }
                        if (hit["platforms"] is JsonArray pa) foreach (var x in pa) { var t = x?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) m.Platforms.Add(IgdbClient.PlatName(t)); }
                        var devs = new List<string>(); var pubs = new List<string>();
                        if (hit["involved_companies"] is JsonArray ic)
                            foreach (var c in ic)
                            {
                                var cn = c?["company"]?["name"]?.ToString(); if (string.IsNullOrEmpty(cn)) continue;
                                if (c["developer"]?.GetValue<bool>() == true) devs.Add(cn);
                                if (c["publisher"]?.GetValue<bool>() == true) pubs.Add(cn);
                            }
                        m.Developer = string.Join(", ", devs); m.Publisher = string.Join(", ", pubs);
                        var cov = hit["cover"]?["image_id"]?.ToString();
                        m.Image = string.IsNullOrEmpty(cov) ? null : "https://images.igdb.com/igdb/image/upload/t_cover_big/" + cov + ".jpg";
                        res.Add(new MetaHit { Source = "IGDB", Title = hit["name"]?.ToString() ?? "?", Year = year, Image = m.Image, PlatformsText = string.Join(", ", m.Platforms.Take(6)), Meta = m });
                    }
            }
            catch (Exception ex) { log?.Invoke("IGDB (recherche) : " + ex.Message); }
        }
        if (site is "all" or "steam") try
        {
            var js = await GetAsync(http, "https://store.steampowered.com/api/storesearch/?l=french&cc=fr&term=" + Uri.EscapeDataString(query));
            if (js != null && JsonNode.Parse(js)?["items"] is JsonArray items)
                foreach (var it in items.Take(8))
                {
                    if (it == null) continue;
                    int id = it["id"]?.GetValue<int>() ?? 0; if (id == 0) continue;
                    res.Add(new MetaHit { Source = "Steam", Title = it["name"]?.ToString() ?? "?", PlatformsText = "PC (Steam)", SteamApp = id, Image = it["tiny_image"]?.ToString() });
                }
        }
        catch (Exception ex) { log?.Invoke("Steam (recherche) : " + ex.Message); }
        return res;
    }

    /// <summary>Adresse de la fiche d'un jeu (Steam, RAWG, IGDB, ou n'importe quelle page avec titre / description / image) : renvoie le jeu correspondant.</summary>
    public static async Task<List<MetaHit>> FromUrlAsync(HttpClient http, string url, string igdbId, string igdbSecret, string rawgKey, Action<string> log = null)
    {
        var res = new List<MetaHit>();
        url = (url ?? "").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return res;
        var host = u.Host.ToLowerInvariant();
        try
        {
            var st = Regex.Match(u.AbsolutePath, @"/app/(\d+)");
            if (host.Contains("steampowered.com") && st.Success)
            {
                int app = int.Parse(st.Groups[1].Value);
                var m = await SteamAsync(http, new Game { Name = "", SteamApp = app });
                if (m != null) { m.Platforms.Add("PC"); var t = Regex.Match(u.AbsolutePath, @"/app/\d+/([^/]+)"); res.Add(new MetaHit { Source = "Steam", Title = t.Success ? t.Groups[1].Value.Replace('_', ' ') : "Steam " + app, PlatformsText = "PC (Steam)", SteamApp = app, Meta = m }); return res; }
            }
            var rg = Regex.Match(u.AbsolutePath, @"/games/([^/?#]+)");
            if (host.Contains("rawg.io") && rg.Success && !string.IsNullOrWhiteSpace(rawgKey))
            {
                var js = await RawgGetAsync(http, "https://api.rawg.io/api/games/" + Uri.EscapeDataString(rg.Groups[1].Value) + "?key=" + Uri.EscapeDataString(rawgKey.Trim()));
                var n = JsonNode.Parse(js);
                int id = n?["id"]?.GetValue<int>() ?? 0;
                if (id > 0) { res.Add(new MetaHit { Source = "RAWG", Title = n["name"]?.ToString() ?? "?", Year = (n["released"]?.ToString() ?? "").Length >= 4 ? n["released"].ToString().Substring(0, 4) : "", Image = n["background_image"]?.ToString(), RawgId = id }); return res; }
            }
            if (host.Contains("igdb.com") && rg.Success)
            {
                var hits = await SearchAsync(http, rg.Groups[1].Value.Replace('-', ' '), igdbId, igdbSecret, log, "igdb", "");
                if (hits.Count > 0) { res.AddRange(hits.Take(5)); return res; }
            }
            // autre site : titre, description et image de la page (balises Open Graph)
            var html = await GetAsync(http, url);
            if (html != null)
            {
                string Og(string p) { var mm = Regex.Match(html, "<meta[^>]+(?:property|name)=[\"']" + p + "[\"'][^>]*content=[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase); if (!mm.Success) mm = Regex.Match(html, "<meta[^>]+content=[\"']([^\"']*)[\"'][^>]*(?:property|name)=[\"']" + p + "[\"']", RegexOptions.IgnoreCase); return mm.Success ? System.Net.WebUtility.HtmlDecode(mm.Groups[1].Value).Trim() : ""; }
                var title = Og("og:title"); if (title.Length == 0) { var tm = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline); if (tm.Success) title = System.Net.WebUtility.HtmlDecode(tm.Groups[1].Value).Trim(); }
                title = Regex.Replace(title, @"\s*[\-|–—·:]\s*(Steam|GOG\.com|IGDB|RAWG|Epic Games Store|Wikipedia|Wikipédia).*$", "", RegexOptions.IgnoreCase);
                if (title.Length > 0)
                {
                    var wm = new WebMeta { Source = host, Description = Og("og:description"), Image = Og("og:image") };
                    res.Add(new MetaHit { Source = host, Title = title, Image = wm.Image, Meta = wm });
                }
            }
        }
        catch (Exception ex) { log?.Invoke("Adresse de fiche : " + ex.Message); RawgError = host.Contains("rawg") ? ex.Message : RawgError; }
        return res;
    }

    public static string RawgError = "";          // dernière erreur RAWG (affichée dans la fenêtre de recherche)

    static async Task<string> RawgGetAsync(HttpClient http, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Sanctuary/1.0");
        using var r = await http.SendAsync(req);
        var body = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new Exception("RAWG HTTP " + (int)r.StatusCode + (r.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden ? " : clé RAWG refusée, vérifie-la dans Paramètres" : "") + " " + (body.Length > 120 ? body.Substring(0, 120) : body));
        return body;
    }

    static async Task RawgSearchAsync(HttpClient http, string query, string key, List<MetaHit> res, Action<string> log)
    {
        RawgError = "";
        if (string.IsNullOrWhiteSpace(key)) { RawgError = "aucune clé RAWG (Paramètres > Clés et services)"; log?.Invoke("RAWG : " + RawgError); return; }
        try
        {
            var js = await RawgGetAsync(http, "https://api.rawg.io/api/games?key=" + Uri.EscapeDataString(key.Trim()) + "&page_size=10&search=" + Uri.EscapeDataString(query));
            if (js != null && JsonNode.Parse(js)?["results"] is JsonArray arr)
                foreach (var it in arr)
                {
                    int id = it?["id"]?.GetValue<int>() ?? 0; if (id == 0) continue;
                    var plats = new List<string>();
                    if (it["platforms"] is JsonArray pa) foreach (var x in pa) { var t = x?["platform"]?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) plats.Add(t); }
                    var rel = it["released"]?.ToString() ?? "";
                    res.Add(new MetaHit { Source = "RAWG", Title = it["name"]?.ToString() ?? "?", Year = rel.Length >= 4 ? rel.Substring(0, 4) : "", Image = it["background_image"]?.ToString(), PlatformsText = string.Join(", ", plats.Take(6)), RawgId = id });
                }
        }
        catch (Exception ex) { RawgError = ex.Message; log?.Invoke("RAWG (recherche) : " + ex.Message); }
    }

    static async Task<WebMeta> RawgDetailAsync(HttpClient http, MetaHit h, string key)
    {
        var js = await RawgGetAsync(http, "https://api.rawg.io/api/games/" + h.RawgId + "?key=" + Uri.EscapeDataString((key ?? "").Trim()));
        if (js == null) return null;
        var n = JsonNode.Parse(js); if (n == null) return null;
        var m = new WebMeta { Source = "RAWG", Description = n["description_raw"]?.ToString(), English = true, Image = n["background_image"]?.ToString() };
        if (DateTime.TryParse(n["released"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)) m.Released = d.ToString("dd/MM/yyyy");
        if (n["genres"] is JsonArray ga) foreach (var x in ga) { var t = x?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) m.Genres.Add(t); }
        if (n["platforms"] is JsonArray pa) foreach (var x in pa) { var t = x?["platform"]?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) m.Platforms.Add(t); }
        if (n["developers"] is JsonArray da) m.Developer = string.Join(", ", da.Select(x => x?["name"]?.ToString()).Where(t => !string.IsNullOrEmpty(t)));
        if (n["publishers"] is JsonArray pu) m.Publisher = string.Join(", ", pu.Select(x => x?["name"]?.ToString()).Where(t => !string.IsNullOrEmpty(t)));
        return m;
    }

    /// <summary>Complète la fiche d'un résultat choisi (Steam : appdetails en français).</summary>
    public static async Task<WebMeta> ResolveAsync(HttpClient http, MetaHit h, string rawgKey = "")
    {
        if (h.Meta != null) return h.Meta;
        if (h.RawgId > 0) return await RawgDetailAsync(http, h, rawgKey);
        if (h.SteamApp > 0)
        {
            var m = await SteamAsync(http, new Game { Name = h.Title, SteamApp = h.SteamApp });
            if (m != null) { m.Platforms.Add("PC"); }
            return m;
        }
        return null;
    }
}
