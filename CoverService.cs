using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>
/// Jaquettes verticales : Steam (exact) > SteamGridDB (clé optionnelle) > capture IGDB
/// (affichée floutée en fond avec le titre, par le modèle de carte).
/// </summary>
public class CoverService
{
    /// <summary>Jaquettes fournies avec Sanctuary (logos/cover_&lt;nom&gt;.png) : une entrée par fichier ajouté.</summary>
    static readonly HashSet<string> BundledCovers = new() { "achievementtrackervr", "motionsoccer", "ashadowstale", "shadowstalea" };

    readonly IgdbClient igdb;
    readonly Config cfg;
    readonly Action<string> log;
    readonly SemaphoreSlim gate = new(6);     // téléchargements simultanés
    readonly SemaphoreSlim disk = new(3);     // lectures de cache simultanées

    readonly HttpClient img;
    int failures;

    public CoverService(IgdbClient igdb, Config cfg, Action<string> log)
    {
        this.igdb = igdb; this.cfg = cfg; this.log = log;
        // les serveurs d'images acceptent mieux un navigateur qu'un client inconnu
        img = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        img.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        img.DefaultRequestHeaders.Referrer = new Uri("https://igdb.io/");
        img.DefaultRequestHeaders.Accept.ParseAdd("image/jpeg,image/png,image/*;q=0.8");
    }

    static string P(int id, string suffix = "") => System.IO.Path.Combine(Paths.Cache, $"{id}{suffix}.jpg");

    public static string Hires(string url, int width = 640)
    {
        if (string.IsNullOrEmpty(url) || !url.Contains("media.igdb.io")) return url;
        url = Regex.Replace(url, @"/media/(?:crop/\d+/\d+|resize/\d+/-)/", "/media/");
        var i = url.IndexOf("/media/", StringComparison.Ordinal);
        return url.Substring(0, i) + $"/media/resize/{width}/-/" + url.Substring(i + "/media/".Length);
    }

    static BitmapSource Load(string path, int decodeWidth)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelWidth = decodeWidth;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch
        {
            try { File.Delete(path); } catch { }
            return null;
        }
    }

    readonly Dictionary<string, BitmapSource> thumbCache = new();

    /// <summary>Image quelconque (capture, miniature de vidéo) téléchargée comme un navigateur — les serveurs d'images refusent parfois le chargement direct de WPF.</summary>
    public async Task<BitmapSource> ThumbAsync(string url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var key = url + "@" + width;
        lock (thumbCache) if (thumbCache.TryGetValue(key, out var c)) return c;
        byte[] b;
        await gate.WaitAsync();
        try { b = await DownloadAsync(Hires(url, width), false) ?? await DownloadAsync(url, false); }
        finally { gate.Release(); }
        if (b == null) return null;
        var bs = await Task.Run(() =>
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = width;
                bi.StreamSource = new MemoryStream(b);
                bi.EndInit();
                bi.Freeze();
                return (BitmapSource)bi;
            }
            catch { return null; }
        });
        if (bs != null) lock (thumbCache) { if (thumbCache.Count > 300) thumbCache.Clear(); thumbCache[key] = bs; }
        return bs;
    }

    async Task<byte[]> DownloadAsync(string url, bool portrait)
    {
        try
        {
            using var r = await img.GetAsync(url);
            if (!r.IsSuccessStatusCode)
            {
                if (!portrait && Interlocked.Increment(ref failures) <= 5) log($"Image {url} -> HTTP {(int)r.StatusCode}");
                return null;
            }
            var bytes = await r.Content.ReadAsByteArrayAsync();
            using var ms = new MemoryStream(bytes);
            var f = BitmapDecoder.Create(ms, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (f.PixelWidth < 120) return null;
            if (portrait && f.PixelHeight < f.PixelWidth * 1.2) return null;
            return bytes;
        }
        catch (Exception ex)
        {
            if (!portrait && Interlocked.Increment(ref failures) <= 5) log($"Image {url} : {ex.Message}");
            return null;
        }
    }

    readonly System.Collections.Concurrent.ConcurrentDictionary<int, int?> appIds = new();

    async Task<int?> AppIdAsync(Game g)
    {
        if (appIds.TryGetValue(g.Id, out var known)) return known;
        var id = await igdb.SteamAppIdAsync(g.Id);
        appIds[g.Id] = id;
        return id;
    }

    async Task<byte[]> SteamAsync(Game g)
    {
        var appid = await AppIdAsync(g);
        if (appid == null) return null;
        foreach (var name in new[] { "library_600x900_2x.jpg", "library_600x900.jpg" })
        {
            var b = await DownloadAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{appid}/{name}", true);
            if (b != null) return b;
        }
        return null;
    }

    const string SgdbApi = "https://www.steamgriddb.com/api/v2";
    const string SgdbFilter = "dimensions=600x900&types=static&mimes=image/png,image/jpeg&nsfw=false&humor=any";

    async Task<JsonNode> SgdbGet(string key, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {key}");
        using var r = await igdb.Http.SendAsync(req);
        if (!r.IsSuccessStatusCode)
        {
            if ((int)r.StatusCode is 401 or 403) throw new Exception("clé SteamGridDB refusée (HTTP " + (int)r.StatusCode + ")");
            if ((int)r.StatusCode == 429) throw new Exception("SteamGridDB limite les requêtes (HTTP 429) : réessayez dans une minute");
            if ((int)r.StatusCode != 404) throw new Exception($"SteamGridDB a répondu HTTP {(int)r.StatusCode}");
            return null;
        }
        return JsonNode.Parse(await r.Content.ReadAsStringAsync());
    }

    static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]+", "");

    /// <summary>Jaquette 600x900 de SteamGridDB : par identifiant Steam si connu, sinon par recherche du nom.</summary>
    async Task<byte[]> SgdbAsync(Game g)
    {
        var key = cfg.SgdbKey?.Trim();
        if (string.IsNullOrEmpty(key)) return null;

        JsonArray grids = null;
        int? appid = null;
        try { appid = await AppIdAsync(g); } catch { }
        if (appid != null)
            grids = (await SgdbGet(key, $"{SgdbApi}/grids/steam/{appid}?{SgdbFilter}"))?["data"] as JsonArray;

        if (grids == null || grids.Count == 0)
        {
            var s = await SgdbGet(key, $"{SgdbApi}/search/autocomplete/" + Uri.EscapeDataString(g.Name));
            var hits = (s?["data"] as JsonArray)?.Where(x => x != null).ToList() ?? new List<JsonNode>();
            var best = hits.FirstOrDefault(x => Norm(IgdbClient.S(x["name"])) == Norm(g.Name)) ?? hits.FirstOrDefault();
            if (best == null) return null;
            grids = (await SgdbGet(key, $"{SgdbApi}/grids/game/{IgdbClient.I(best["id"])}?{SgdbFilter}"))?["data"] as JsonArray;
        }
        foreach (var gr in (grids ?? new JsonArray()).Take(4))
        {
            var b = await DownloadAsync(IgdbClient.S(gr?["url"]) ?? "", true);
            if (b != null) return b;
        }
        return null;
    }

    /// <summary>Jaquettes proposées par SteamGridDB pour un nom de jeu (plusieurs jeux homonymes possibles) : (adresse, miniature, jeu).</summary>
    public async Task<List<(string Url, string Thumb, string Game)>> SgdbCandidatesAsync(string name, int max = 36)
    {
        var key = cfg.SgdbKey?.Trim();
        if (string.IsNullOrEmpty(key)) throw new Exception("aucune clé SteamGridDB : ajoutez-la dans Paramètres");
        var res = new List<(string, string, string)>();
        var s = await SgdbGet(key, $"{SgdbApi}/search/autocomplete/" + Uri.EscapeDataString(name));
        var hits = (s?["data"] as JsonArray)?.Where(x => x != null).ToList() ?? new List<JsonNode>();
        // les jeux au nom identique d'abord, puis les plus proches
        hits = hits.OrderByDescending(x => Norm(IgdbClient.S(x["name"])) == Norm(name) ? 1 : 0).Take(3).ToList();
        const string filter = "dimensions=342x482,600x900,660x930&types=static&mimes=image/png,image/jpeg&nsfw=false&humor=any";
        foreach (var h in hits)
        {
            var grids = (await SgdbGet(key, $"{SgdbApi}/grids/game/{IgdbClient.I(h["id"])}?{filter}"))?["data"] as JsonArray;
            foreach (var gr in grids ?? new JsonArray())
            {
                var url = IgdbClient.S(gr?["url"]);
                if (string.IsNullOrEmpty(url)) continue;
                res.Add((url, url, IgdbClient.S(h["name"]) ?? name));      // l'image elle-même : les miniatures de SteamGridDB sont en WebP, illisibles par Windows
                if (res.Count >= max) return res;
            }
        }
        return res;
    }

    // ---------------------------------------------------------------- IGDB (Twitch)
    string igdbToken; DateTime igdbExpires;

    async Task<string> IgdbTokenAsync(string id, string secret)
    {
        if (igdbToken != null && DateTime.UtcNow < igdbExpires) return igdbToken;
        using var req = new HttpRequestMessage(HttpMethod.Post,
            $"https://id.twitch.tv/oauth2/token?client_id={Uri.EscapeDataString(id)}&client_secret={Uri.EscapeDataString(secret)}&grant_type=client_credentials");
        using var r = await igdb.Http.SendAsync(req);
        var text = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new Exception($"identifiants IGDB/Twitch refusés (HTTP {(int)r.StatusCode})");
        var j = JsonNode.Parse(text);
        igdbToken = IgdbClient.S(j?["access_token"]);
        igdbExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, IgdbClient.I(j?["expires_in"]) - 120));
        return igdbToken;
    }

    /// <summary>Jaquette verticale d'IGDB : recherche par nom, jeu au nom identique avec jaquette de préférence.</summary>
    async Task<byte[]> IgdbAsync(Game g)
    {
        var id = cfg.IgdbId?.Trim(); var secret = cfg.IgdbSecret?.Trim();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret)) return null;
        var token = await IgdbTokenAsync(id, secret);
        var name = Regex.Replace(g.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Trim().Replace("\"", "");
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
        {
            Content = new StringContent($"search \"{name}\"; fields name,cover.image_id,platforms,first_release_date; where cover != null; limit 12;", System.Text.Encoding.UTF8, "text/plain"),
        };
        req.Headers.TryAddWithoutValidation("Client-ID", id);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        using var r = await igdb.Http.SendAsync(req);
        if (!r.IsSuccessStatusCode)
        {
            if ((int)r.StatusCode is 401 or 403) { igdbToken = null; throw new Exception("accès IGDB refusé (HTTP " + (int)r.StatusCode + ")"); }
            return null;
        }
        var arr = JsonNode.Parse(await r.Content.ReadAsStringAsync()) as JsonArray;
        if (arr == null || arr.Count == 0) return null;
        var n = Norm(name);
        var hits = arr.Where(x => x != null).ToList();
        // même nom exact ; sinon rien (mieux vaut une capture IGDB qu'une jaquette d'un autre jeu)
        var same = hits.Where(x => Norm(IgdbClient.S(x["name"])) == n).ToList();
        foreach (var h in same.Take(3))
        {
            var imageId = IgdbClient.S(h["cover"]?["image_id"]);
            if (string.IsNullOrEmpty(imageId)) continue;
            var b = await DownloadAsync($"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/{imageId}.jpg", true);
            if (b != null) return b;
        }
        return null;
    }

    public async Task<string> TestIgdbAsync(string id, string secret)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret)) return "Saisissez le Client ID et le Client Secret.";
        try
        {
            igdbToken = null;
            await IgdbTokenAsync(id.Trim(), secret.Trim());
            return "✔ Identifiants IGDB valides.";
        }
        catch (Exception ex) { return "✖ " + ex.Message; }
    }

    /// <summary>Vérifie la clé SteamGridDB saisie dans les Paramètres.</summary>
    public async Task<string> TestSgdbAsync(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Saisissez d'abord une clé SteamGridDB.";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{SgdbApi}/search/autocomplete/zelda");
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {key.Trim()}");
            using var r = await igdb.Http.SendAsync(req);
            int code = (int)r.StatusCode;
            return code == 200 ? "✔ Clé SteamGridDB valide."
                 : code is 401 or 403 ? "✖ Clé refusée par SteamGridDB (vérifiez-la dans votre profil)."
                 : $"✖ SteamGridDB a répondu HTTP {code}.";
        }
        catch (Exception ex) { return "✖ SteamGridDB injoignable : " + ex.Message; }
    }

    /// <summary>
    /// Deux temps : (1) la capture IGDB s'affiche tout de suite (une seule requête rapide) ;
    /// (2) en arrière-plan, la vraie jaquette verticale (Steam, puis SteamGridDB) la remplace si elle existe.
    /// L'absence de jaquette verticale est mémorisée pour ne pas la rechercher à chaque affichage.
    /// En mode léger (miniatures), seule la capture IGDB est utilisée.
    /// </summary>
    public Task LoadAsync(Game g, CancellationToken ct, bool lite = false) => Task.Run(async () =>
    {
        BitmapSource portrait = null, land = null;

        void Publish()
        {
            if (ct.IsCancellationRequested) return;
            var p = portrait; var l = land;
            Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() =>
                {
                    if (p != null) g.Cover = p;
                    if (l != null && g.Cover == null) g.Landscape = l;
                }));
        }

        // 0) jaquette choisie à la main (Éditer > image) : elle remplace Steam / SteamGridDB / IGDB
        var custom = MetaOverrides.Get(g.Id)?.Image?.Trim();
        if (!string.IsNullOrEmpty(custom))
        {
            var cfile = P(g.Id, ".c" + (custom.GetHashCode() & 0x7fffffff).ToString("x"));      // un fichier par adresse : jamais d'ancienne image
            await gate.WaitAsync(ct);
            try
            {
                if (!File.Exists(cfile))
                {
                    byte[] cb = null;
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, custom);
                        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
                        req.Headers.TryAddWithoutValidation("Accept", "image/png,image/jpeg,image/*;q=0.8");
                        using var r = await img.SendAsync(req, ct);
                        if (r.IsSuccessStatusCode) cb = await r.Content.ReadAsByteArrayAsync(ct);
                        else log($"Jaquette choisie {g.Name} : HTTP {(int)r.StatusCode} ({custom})");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { log($"Jaquette choisie {g.Name} : {ex.Message}"); }
                    if (cb != null) await File.WriteAllBytesAsync(cfile, cb, ct);
                }
                if (File.Exists(cfile))
                {
                    portrait = Load(cfile, 360);
                    if (portrait != null)
                    {
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => { g.Landscape = null; g.Cover = portrait; g.CoverChecked = true; }));
                        return;
                    }
                    try { File.Delete(cfile); } catch { }
                    log($"Jaquette choisie {g.Name} : image illisible ({custom})");
                }
            }
            finally { gate.Release(); }
        }

        // 0 bis) jaquette fournie avec Sanctuary (dossier logos, « cover_<nom sans espaces>.png ») : jeux sans jaquette fiable chez IGDB
        try
        {
            var bundledKey = MainWindow.NormName(g.Name);
            var sri = BundledCovers.Contains(bundledKey) ? Application.GetResourceStream(new Uri("pack://application:,,,/logos/cover_" + bundledKey + ".png")) : null;
            if (sri != null)
            {
                var bb = new BitmapImage(); bb.BeginInit(); bb.CacheOption = BitmapCacheOption.OnLoad; bb.DecodePixelWidth = 360; bb.StreamSource = sri.Stream; bb.EndInit(); bb.Freeze();
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => { g.Landscape = null; g.Cover = bb; g.CoverChecked = true; }));
                return;
            }
        }
        catch { }

        // 1) cache disque
        await disk.WaitAsync(ct);
        try
        {
            if (File.Exists(P(g.Id))) portrait = Load(P(g.Id), 360);
            if (portrait == null)
            {
                foreach (var s in new[] { ".land", ".lite" })
                    if (land == null && File.Exists(P(g.Id, s))) land = Load(P(g.Id, s), 640);
            }
        }
        finally { disk.Release(); }
        if (portrait != null || land != null) Publish();
        if (portrait != null) { g.CoverChecked = true; return; }

        // 2) capture IGDB (rapide), affichée aussitôt
        if (land == null)
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var url = g.Image;
                if (string.IsNullOrEmpty(url))
                {
                    try { url = IgdbClient.S((await igdb.GameAsync(g.Id))?["background_image"]); g.Image = url; }
                    catch (Exception ex) { log($"Image {g.Name} : {ex.Message}"); }
                }
                if (!string.IsNullOrEmpty(url))
                {
                    var lb = await DownloadAsync(Hires(url), false) ?? await DownloadAsync(url, false);
                    if (lb != null)
                    {
                        await File.WriteAllBytesAsync(P(g.Id, ".land"), lb, ct);
                        land = Load(P(g.Id, ".land"), 640);
                    }
                }
            }
            finally { gate.Release(); }
            if (land != null) Publish();
        }
        if (lite) return;
        if (File.Exists(P(g.Id, ".nopt"))) { g.CoverChecked = true; return; }

        // 3) vraie jaquette verticale
        await gate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            byte[] b = null;
            bool clean = true;
            bool sgFirst = cfg.SgdbFirst && !string.IsNullOrWhiteSpace(cfg.SgdbKey);
            var sources = (sgFirst
                ? new (string Name, Func<Game, Task<byte[]>> Get)[] { ("SteamGridDB", x => SgdbAsync(x)), ("Steam", x => SteamAsync(x)) }
                : new (string Name, Func<Game, Task<byte[]>> Get)[] { ("Steam", x => SteamAsync(x)), ("SteamGridDB", x => SgdbAsync(x)) }).ToList();
            if (!string.IsNullOrWhiteSpace(cfg.IgdbId) && !string.IsNullOrWhiteSpace(cfg.IgdbSecret))
            {
                if (cfg.IgdbFirst) sources.Insert(0, ("IGDB", x => IgdbAsync(x)));
                else sources.Add(("IGDB", x => IgdbAsync(x)));
            }
            foreach (var (name, get) in sources)
            {
                if (b != null) break;
                try { b = await get(g); }
                catch (Exception ex) { clean = false; log($"Jaquette {name} {g.Name} : {ex.Message}"); }
            }
            if (b != null)
            {
                await File.WriteAllBytesAsync(P(g.Id), b, ct);
                portrait = Load(P(g.Id), 360);
                Publish();
                g.CoverChecked = true;
            }
            else if (clean)
            {
                await File.WriteAllBytesAsync(P(g.Id, ".nopt"), Array.Empty<byte>(), ct);
                g.CoverChecked = true;
            }
        }
        finally { gate.Release(); }
    }, ct);

    public void ClearFallback()
    {
        foreach (var f in Directory.GetFiles(Paths.Cache, "*.land.jpg").Concat(Directory.GetFiles(Paths.Cache, "*.lite.jpg")).Concat(Directory.GetFiles(Paths.Cache, "*.nopt.jpg")))
            try { File.Delete(f); } catch { }
    }

    public void ClearAll()
    {
        foreach (var f in Directory.GetFiles(Paths.Cache))
            try { File.Delete(f); } catch { }
    }
}
