using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IndieGalaLibrary;

public record IndieGalaGame(string Name, string Url);

internal class Settings
{
    public string Url { get; set; } = "";
    public string Cookie { get; set; } = "";
    public bool Remember { get; set; }
    public bool AutoEnabled { get; set; }
    public int AutoMinutes { get; set; } = 60;
    /// <summary>Sélecteur CSS d'une « carte » de jeu, appris par calibrage (vide = détection auto).</summary>
    public string CardSelector { get; set; } = "";
    /// <summary>Vrai quand la lecture HTTP directe a déjà été comparée au navigateur et donne les mêmes jeux.</summary>
    public bool FastOk { get; set; }
    /// <summary>Nombre de jeux du dernier scan réussi (sert à repérer un résultat suspect).</summary>
    public int LastCount { get; set; }
}

/// <summary>Stockage dans %AppData%\IndieGalaLibrary (dossier modifiable).</summary>
internal static class Store
{
    public static string Dir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IndieGalaLibrary");

    static string SettingsPath => Path.Combine(Dir, "settings.json");
    static string KnownPath => Path.Combine(Dir, "known.json");

    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static Settings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void SaveSettings(Settings s)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, Opt), Encoding.UTF8);
        }
        catch { }
    }

    public static Dictionary<string, IndieGalaGame> LoadKnown()
    {
        try
        {
            if (File.Exists(KnownPath))
                return JsonSerializer.Deserialize<Dictionary<string, IndieGalaGame>>(File.ReadAllText(KnownPath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void SaveKnown(Dictionary<string, IndieGalaGame> known)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(KnownPath, JsonSerializer.Serialize(known, Opt), Encoding.UTF8);
        }
        catch { }
    }
}

internal static class LibraryScanner
{
    public static string LastHtml { get; private set; } = "";

    public static string CleanCookie(string raw)
    {
        string c = raw.Replace("\r", "").Replace("\n", "").Trim();
        if (c.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) c = c[7..].Trim();
        return c;
    }

    public static async Task<Dictionary<string, IndieGalaGame>> ScanAsync(
        IEnumerable<string> urls, string cookie, IProgress<string>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr,en;q=0.8");
        if (!http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", CleanCookie(cookie)))
            throw new Exception("Cookie invalide (caractères interdits). Recopie-le depuis le navigateur.");

        var all = new Dictionary<string, IndieGalaGame>();
        foreach (var url in urls)
            await ScanUrl(http, url, all, progress, ct);
        return all;
    }

    static async Task ScanUrl(HttpClient http, string url, Dictionary<string, IndieGalaGame> all,
        IProgress<string>? progress, CancellationToken ct)
    {
        bool paged = url.Contains("{page}");
        int maxPages = paged ? 50 : 1;

        for (int p = 1; p <= maxPages; p++)
        {
            ct.ThrowIfCancellationRequested();
            string target = paged ? url.Replace("{page}", p.ToString()) : url;
            progress?.Report($"Lecture : {target}");

            string html;
            using (var resp = await http.GetAsync(target, ct))
            {
                if (paged && p > 1 && (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone))
                    break;
                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"HTTP {(int)resp.StatusCode} sur {target} (cookie expiré ? mauvaise URL ?)");
                html = await resp.Content.ReadAsStringAsync(ct);
            }
            LastHtml = html;

            string head = html.Length > 3000 ? html[..3000] : html;
            if (head.Contains("login", StringComparison.OrdinalIgnoreCase) &&
                !html.Contains("logout", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Tu sembles déconnecté : le cookie est probablement expiré. Recopie-le.");

            var found = ParseGames(html);
            int before = all.Count;
            foreach (var kv in found) all.TryAdd(kv.Key, kv.Value);
            progress?.Report($"Page {(paged ? p.ToString() : "-")} : {found.Count} jeux ({all.Count - before} nouveaux dans ce scan)");

            if (paged && all.Count == before) break;
        }
    }

    /// <summary>Titres de la bibliothèque (structure exacte de l'onglet Showcase), dans l'ordre de la page, sans filtre.</summary>
    public static List<string> ParseShowcaseTitles(string html)
    {
        var list = new List<string>();
        foreach (Match m in Regex.Matches(html, @"profile-private-page-library-title""[^>]*>\s*([^<]+?)\s*<",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            string name = Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\s+", " ").Trim();
            if (name.Length > 0) list.Add(name);
        }
        return list;
    }

    public static Dictionary<string, IndieGalaGame> ParseGames(string html)
    {
        var res = new Dictionary<string, IndieGalaGame>();
        var noise = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "", "library", "my library", "bundles", "store", "download", "redeem", "steam",
            "key", "show key", "copy", "gift", "details", "more", "home", "login", "logout"
        };
        var opt = RegexOptions.IgnoreCase | RegexOptions.Singleline;

        void Add(string? raw, string? url = null)
        {
            string name = Regex.Replace(
                WebUtility.HtmlDecode(Regex.Replace(raw ?? "", "<[^>]+>", " ")), @"\s+", " ").Trim();
            if (name.Length < 2 || name.Length > 120 || noise.Contains(name)) return;
            string key = name.ToLowerInvariant();
            if (!res.TryGetValue(key, out var g)) res[key] = new IndieGalaGame(name, url ?? "");
            else if (!string.IsNullOrEmpty(url) && string.IsNullOrEmpty(g.Url)) res[key] = g with { Url = url };
        }

        // 0) Structure exacte de la bibliothèque IndieGala (onglet Showcase) : si présente, on ne prend QUE ça.
        var exact = Regex.Matches(html, @"profile-private-page-library-title""[^>]*>\s*([^<]+?)\s*<", opt);
        if (exact.Count > 0)
        {
            foreach (Match m in exact) Add(m.Groups[1].Value);
            return res;
        }

        // 1) attributs data-title / data-name / data-game-name
        foreach (Match m in Regex.Matches(html, @"data-(?:title|name|game-name)\s*=\s*""([^""]+)""", opt))
            Add(m.Groups[1].Value);

        // 2) images de couverture avec alt
        foreach (Match m in Regex.Matches(html, @"<img\b([^>]*)>", opt))
        {
            string attrs = m.Groups[1].Value;
            var alt = Regex.Match(attrs, @"alt\s*=\s*""([^""]+)""", opt);
            var cls = Regex.Match(attrs, @"class\s*=\s*""([^""]*)""", opt);
            if (alt.Success && cls.Success && Regex.IsMatch(cls.Groups[1].Value, "cover|game|library", opt))
                Add(alt.Groups[1].Value);
        }

        // 3) éléments dont la classe ressemble à un titre
        foreach (Match m in Regex.Matches(html,
            @"<(\w+)\b[^>]*class\s*=\s*""[^""]*(?:library-title|game-title|product-title|item-title|\btitle\b)[^""]*""[^>]*>(.*?)</\1>", opt))
            Add(m.Groups[2].Value);

        // 3b) éléments dont la classe contient « name » ou un attribut title sur un lien/image de jeu
        foreach (Match m in Regex.Matches(html,
            @"<(\w+)\b[^>]*class\s*=\s*""[^""]*(?:[-_]name\b|\bname[-_]|\bname\b)[^""]*""[^>]*>(.*?)</\1>", opt))
            Add(m.Groups[2].Value);
        foreach (Match m in Regex.Matches(html,
            @"<(?:a|img)\b[^>]*\btitle\s*=\s*""([^""]{2,100})""[^>]*>", opt))
            Add(m.Groups[1].Value);

        // 4) liens vers des pages de jeux
        foreach (Match m in Regex.Matches(html, @"<a\b[^>]*href\s*=\s*""([^""]*)""[^>]*>(.*?)</a>", opt))
        {
            string href = m.Groups[1].Value;
            if (href.Contains("/store/game/") || href.Contains("/store_game/") ||
                href.Contains("/library/") || href.Contains("store.steampowered.com/app/"))
                Add(m.Groups[2].Value, href);
        }
        return res;
    }
}

/// <summary>
/// Scan ultra-rapide sans navigateur : les pages de la bibliothèque sont lues en HTTP, 12 à la fois,
/// avec le cookie de la dernière connexion. Renvoie null si quelque chose cloche (session expirée,
/// erreur réseau, résultat bien plus petit qu'au dernier scan) : l'appelant utilise alors le navigateur.
/// </summary>
internal static class FastScanner
{
    static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        var c = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr,en;q=0.8");
        return c;
    }

    static async Task<List<string>?> FetchTitles(string cookie, int page, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.indiegala.com/library/showcase/{page}");
        req.Headers.TryAddWithoutValidation("Cookie", cookie);
        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.OK)
            return LibraryScanner.ParseShowcaseTitles(await resp.Content.ReadAsStringAsync(ct));
        int code = (int)resp.StatusCode;
        if (code is >= 300 and < 400 or 404 or 410) return new List<string>();   // redirection / page inexistante = fin
        return null;                                                              // autre erreur
    }

    public static async Task<Dictionary<string, IndieGalaGame>?> ScanAsync(
        string cookie, int expectedCount, IProgress<string>? progress, CancellationToken ct)
    {
        var games = new Dictionary<string, IndieGalaGame>();
        const int batch = 12;
        for (int start = 1; start <= 200; start += batch)
        {
            progress?.Report($"Lecture rapide : pages {start} à {Math.Min(start + batch - 1, 200)}… ({games.Count} jeux)");
            var tasks = Enumerable.Range(start, Math.Min(batch, 201 - start))
                .Select(async pg => (Page: pg, Titles: await FetchTitles(cookie, pg, ct))).ToList();
            var results = await Task.WhenAll(tasks);

            bool stop = false;
            foreach (var r in results.OrderBy(x => x.Page))
            {
                if (r.Titles == null) return null;
                if (r.Page == 1 && r.Titles.Count == 0) return null;   // session expirée ou page inattendue
                int fresh = 0;
                foreach (var name in r.Titles)
                {
                    if (name.Length < 2) continue;
                    if (games.TryAdd(name.ToLowerInvariant(), new IndieGalaGame(name, $"https://www.indiegala.com/library/showcase/{r.Page}")))
                        fresh++;
                }
                if (r.Titles.Count == 0 || fresh == 0) { stop = true; break; }
            }
            if (stop) break;
        }
        if (games.Count == 0 || games.Count < expectedCount * 0.9) return null;   // suspect : on laisse le navigateur trancher
        return games;
    }
}
