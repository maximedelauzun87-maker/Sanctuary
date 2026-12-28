using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Reste de l'ancienne synchro de compte (supprimée avec IGDB) : toujours vide.</summary>
public class PullResult
{
    public Dictionary<int, (JsonNode Game, string Status)> Games { get; } = new();
    public Dictionary<string, int> PerStatus { get; } = new();
    public int? Reported;
    public bool Complete = true;
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Source des métadonnées : IGDB (recherche, fiches, sorties, captures, vidéos, boutiques).
/// Le nom de la classe est conservé pour le reste de l'application ; les résultats gardent la forme des anciennes fiches,
/// les identifiants IGDB sont décalés de <see cref="IgdbBase"/> pour ne jamais être confondus avec d'anciens identifiants.
/// </summary>
public class IgdbClient
{
    public const int IgdbBase = 1_000_000_000;

    readonly HttpClient http;
    readonly Config cfg;
    public Action<string> Log = _ => { };
    /// <summary>Retrouve le nom d'un jeu de la bibliothèque à partir de son identifiant (anciens identifiants, jeux locaux).</summary>
    public Func<int, string> NameOf = _ => null;
    public HttpClient Http => http;

    public IgdbClient(Config cfg)
    {
        this.cfg = cfg;
        http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RAWGame/4.0");
    }

    public bool HasIgdb => !string.IsNullOrWhiteSpace(cfg.IgdbId) && !string.IsNullOrWhiteSpace(cfg.IgdbSecret);

    // ---------------------------------------------------------------- utilitaires
    public static string S(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static double? D(JsonNode n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    public static int I(JsonNode n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;

    static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^\p{L}\p{N}]+", "");

    async Task<JsonNode> Q(string endpoint, string body)
    {
        if (!HasIgdb) throw new Exception("saisis tes identifiants IGDB dans Paramètres (Client ID et Client Secret, gratuits sur dev.twitch.tv)");
        return await MetaSources.IgdbPostAsync(http, endpoint, body, cfg.IgdbId.Trim(), cfg.IgdbSecret.Trim());
    }

    static string Img(JsonNode imageId, string size = "t_cover_big") =>
        S(imageId) is string id && id.Length > 0 ? $"https://images.igdb.com/igdb/image/upload/{size}/{id}.jpg" : null;

    /// <summary>Jeu IGDB -> nœud à l'ancienne forme (id, name, slug, background_image, released, rating, genres, platforms).</summary>
    static JsonObject ToNode(JsonNode x)
    {
        var o = new JsonObject
        {
            ["id"] = IgdbBase + I(x["id"]),
            ["name"] = S(x["name"]) ?? "",
            ["slug"] = S(x["slug"]) ?? "",
            ["background_image"] = Img(x["cover"]?["image_id"]),
        };
        if (x["first_release_date"] != null)
            o["released"] = DateTimeOffset.FromUnixTimeSeconds(x["first_release_date"].GetValue<long>()).UtcDateTime.ToString("yyyy-MM-dd");
        if (D(x["total_rating"]) is double r) o["rating"] = Math.Round(r / 20, 1);
        var ga = new JsonArray(); if (x["genres"] is JsonArray g) foreach (var q in g) if (S(q?["name"]) is string n) ga.Add(new JsonObject { ["name"] = n });
        o["genres"] = ga;
        var pa = new JsonArray(); if (x["platforms"] is JsonArray p) foreach (var q in p) if (S(q?["name"]) is string n) pa.Add(new JsonObject { ["platform"] = new JsonObject { ["name"] = PlatName(n) } });
        o["platforms"] = pa;
        return o;
    }

    public static Game ParseGame(JsonNode n)
    {
        var g = new Game
        {
            Id = I(n["id"]),
            Name = S(n["name"]) ?? "",
            Slug = S(n["slug"]) ?? "",
            Image = S(n["background_image"]),
            Released = S(n["released"]),
            Rating = D(n["rating"]),
        };
        if (n["genres"] is JsonArray ga)
            g.Genres = ga.Select(x => S(x?["name"])).Where(x => x != null).ToList();
        if (n["platforms"] is JsonArray pa)
            g.Platforms = pa.Select(x => S(x?["platform"]?["name"])).Where(x => x != null).ToList();
        if (n["involved_companies"] is JsonArray ic)
        {
            var devs = ic.Where(c => c?["developer"]?.GetValue<bool>() == true).Select(c => S(c["company"]?["name"])).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            if (devs.Count > 0) g.Developers = string.Join(", ", devs);
            var pubs = ic.Where(c => c?["publisher"]?.GetValue<bool>() == true).Select(c => S(c["company"]?["name"])).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            if (pubs.Count > 0) g.Publishers = string.Join(", ", pubs);
        }
        MetaOverrides.Apply(g);                    // métadonnées éditées à la main
        return g;
    }

    /// <summary>Noms de plateformes IGDB -> noms utilisés dans Sanctuary (« PC (Microsoft Windows) » devient « PC »).</summary>
    public static string PlatName(string n) => n switch
    {
        "PC (Microsoft Windows)" => "PC", "Mac" => "macOS", "Xbox Series X|S" => "Xbox Series S/X", "Web browser" => "Web", _ => n,
    };

    const string ListFields = "id,name,slug,first_release_date,cover.image_id,genres.name,platforms.name,total_rating,involved_companies.developer,involved_companies.publisher,involved_companies.company.name";

    // anciens identifiants de plateformes -> plateformes IGDB
    static readonly Dictionary<string, string> Plat = new()
    {
        ["4"] = "6", ["187"] = "167", ["18"] = "48", ["186"] = "169", ["1"] = "49", ["7"] = "130", ["5"] = "14", ["6"] = "3", ["3"] = "39", ["21"] = "34",
        ["16"] = "9", ["14"] = "12", ["10"] = "41", ["11"] = "5", ["8"] = "37",
    };
    // genres de la liste de recherche -> genres IGDB (« action » est un thème, « famille » n'existe pas)
    static readonly Dictionary<string, string> Genre = new()
    {
        ["adventure"] = "genres = (31)", ["role-playing-games-rpg"] = "genres = (12)", ["strategy"] = "genres = (11,15,16)", ["shooter"] = "genres = (5)",
        ["indie"] = "genres = (32)", ["platformer"] = "genres = (8)", ["racing"] = "genres = (10)", ["sports"] = "genres = (14)", ["simulation"] = "genres = (13)",
        ["puzzle"] = "genres = (9)", ["fighting"] = "genres = (4)", ["arcade"] = "genres = (33)", ["action"] = "themes = (1)",
    };

    // ---------------------------------------------------------------- recherche / fiches
    public async Task<(List<Game> Games, int Count, bool HasNext)> SearchAsync(
        string query, int page, string ordering, string genres, string platforms, string company = null)
    {
        query = (query ?? "").Replace("\"", " ").Trim();
        var w = new List<string> { "version_parent = null" };
        if (!string.IsNullOrEmpty(genres) && Genre.TryGetValue(genres, out var gw)) w.Add(gw);
        if (!string.IsNullOrEmpty(platforms) && platforms.StartsWith("igdb:")) w.Add($"platforms = ({platforms.Substring(5)})");          // identifiant de plateforme IGDB direct (émulation : « igdb:5 » = Wii)
        else if (!string.IsNullOrEmpty(platforms) && Plat.TryGetValue(platforms, out var pw)) w.Add($"platforms = ({pw})");
        bool co = !string.IsNullOrWhiteSpace(company);
        if (co)          // tous les jeux d'un développeur / éditeur
        {
            var cids = await CompanyIdsAsync(company);
            if (cids.Count == 0) return (new List<Game>(), 0, false);
            w.Add($"involved_companies.company = ({string.Join(",", cids)})");
        }
        string sort = "";
        if (co && query.Length == 0)
        {
            switch (ordering)
            {
                case "-released": sort = "sort first_release_date desc;"; break;
                case "name": sort = "sort name asc;"; break;
                default: sort = "sort total_rating_count desc;"; break;
            }
        }
        else if (query.Length == 0)
        {
            switch (ordering)
            {
                case "-rating": case "-metacritic": w.Add("total_rating_count > 15"); sort = "sort total_rating desc;"; break;
                case "-released": w.Add($"first_release_date < {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"); sort = "sort first_release_date desc;"; break;
                case "name": sort = "sort name asc;"; break;
                default: w.Add("total_rating_count > 0"); sort = "sort total_rating_count desc;"; break;
            }
        }
        var where = "where " + string.Join(" & ", w) + ";";
        var search = query.Length > 0 ? $"search \"{query}\"; " : "";
        var js = await Q("games", $"{search}fields {ListFields}; {where} {sort} limit 40; offset {(Math.Max(1, page) - 1) * 40};");
        var games = new List<Game>();
        if (js is JsonArray arr) foreach (var x in arr) if (x != null && S(x["name"]) != null) games.Add(ParseGame(ToNode(x)));
        int count = games.Count;
        try { count = (await Q("games/count", $"{search}{where}"))?["count"]?.GetValue<int>() ?? games.Count; } catch { }
        return (games, count, games.Count >= 40);
    }

    /// <summary>Jeux PC édités par un éditeur (« Ubisoft », « Ubisoft Entertainment »…), triés par popularité : approximation d'un catalogue d'abonnement.</summary>
    public async Task<List<Game>> PublisherPcGamesAsync(string prefix, int max = 1000, params string[] morePrefixes)
    {
        var ids = new List<int>();
        foreach (var pf in new[] { prefix }.Concat(morePrefixes ?? Array.Empty<string>()))
        {
            var cj = await Q("companies", $"search \"{pf.Replace("\"", " ")}\"; fields id,name; limit 50;");
            if (cj is JsonArray ca) foreach (var c in ca) if ((S(c?["name"]) ?? "").StartsWith(pf, StringComparison.OrdinalIgnoreCase)) ids.Add(I(c["id"]));
        }
        var res = new List<Game>();
        if (ids.Count == 0) return res;
        for (int off = 0; off < max; off += 500)
        {
            var js = await Q("games", $"fields {ListFields}; where involved_companies.company = ({string.Join(",", ids)}) & involved_companies.publisher = true & platforms = (6) & version_parent = null & parent_game = null & first_release_date != null; sort total_rating_count desc; limit 500; offset {off};");
            int n = 0;
            if (js is JsonArray arr) foreach (var x in arr) { n++; if (x != null && S(x["name"]) != null) res.Add(ParseGame(ToNode(x))); }
            if (n < 500) break;
        }
        return res.GroupBy(g => g.Id).Select(x => x.First()).ToList();
    }

    /// <summary>Numéro IGDB d'un jeu : direct pour un identifiant IGDB, sinon par le nom exact du jeu (anciens identifiants, jeux locaux).</summary>
    readonly Dictionary<int, int> resolved = new();
    async Task<int?> IgdbIdAsync(int id)
    {
        if (id >= IgdbBase) return id - IgdbBase;
        lock (resolved) if (resolved.TryGetValue(id, out var v)) return v;
        var name = NameOf?.Invoke(id);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var js = await Q("games", $"search \"{name.Replace("\"", " ")}\"; fields id,name; where version_parent = null; limit 8;");
        var hit = (js as JsonArray)?.FirstOrDefault(x => Norm(S(x?["name"])) == Norm(name));
        if (hit == null) return null;
        int ig = I(hit["id"]);
        lock (resolved) resolved[id] = ig;
        return ig;
    }

    /// <summary>Notes IGDB (moyenne joueurs + presse, sur 5) de plusieurs jeux d'un coup. Les jeux sans note ne figurent pas dans le résultat.</summary>
    public async Task<Dictionary<int, double>> RatingsAsync(IEnumerable<int> ids)
    {
        var res = new Dictionary<int, double>();
        var map = new Dictionary<int, List<int>>();       // numéro IGDB -> identifiants Sanctuary
        foreach (var id in ids.Distinct())
        {
            int? ig = null; try { ig = await IgdbIdAsync(id); } catch { }
            if (ig == null) continue;
            if (!map.TryGetValue(ig.Value, out var l)) map[ig.Value] = l = new List<int>();
            l.Add(id);
        }
        var keys = map.Keys.ToList();
        for (int i = 0; i < keys.Count; i += 100)
        {
            var chunk = keys.Skip(i).Take(100).ToList();
            var js = await Q("games", $"fields id,total_rating; where id = ({string.Join(",", chunk)}) & total_rating != null; limit 100;");
            if (js is JsonArray arr)
                foreach (var x in arr)
                    if (D(x?["total_rating"]) is double r && r > 0 && map.TryGetValue(I(x["id"]), out var l))
                        foreach (var sid in l) res[sid] = Math.Round(r / 20, 1);
        }
        return res;
    }

    readonly Dictionary<int, JsonNode> detailCache = new();

    // une seule requête par jeu, même si plusieurs parties de la fiche la demandent en même temps
    readonly Dictionary<int, Task<JsonNode>> inflight = new();

    public Task<JsonNode> GameAsync(int id)
    {
        lock (inflight)
        {
            if (inflight.TryGetValue(id, out var t) && !t.IsFaulted) return t;
            t = GameCoreAsync(id);
            inflight[id] = t;
            return t;
        }
    }

    async Task<JsonNode> GameCoreAsync(int id)
    {
        var ig = await IgdbIdAsync(id) ?? throw new Exception("jeu introuvable sur IGDB");
        lock (detailCache) if (detailCache.TryGetValue(ig, out var cached)) return cached;
        var disk = DiskDetail(ig);          // fiche déjà vue : affichée tout de suite, puis mise à jour en arrière-plan
        if (disk != null)
        {
            disk["id"] = id;
            lock (detailCache) detailCache[ig] = disk;
            _ = Task.Run(async () => { try { await FetchDetailAsync(id, ig); } catch { } });
            return disk;
        }
        return await FetchDetailAsync(id, ig);
    }

    // ---- cache disque des fiches IGDB (description, captures, jeux similaires, liens boutiques…)
    static string DetailFile => System.IO.Path.Combine(Paths.Data, "igdb_detail_cache.json");
    Dictionary<int, string> diskDetail;
    readonly List<int> diskOrder = new();
    DateTime diskSaved = DateTime.MinValue;
    JsonNode DiskDetail(int ig)
    {
        lock (detailCache)
        {
            if (diskDetail == null)
            {
                try { diskDetail = Json.Read<Dictionary<int, string>>(DetailFile) ?? new(); } catch { diskDetail = new(); }
                diskOrder.AddRange(diskDetail.Keys);
            }
            if (!diskDetail.TryGetValue(ig, out var js)) return null;
            try { return JsonNode.Parse(js); } catch { return null; }
        }
    }
    void SaveDiskDetail(int ig, JsonNode o)
    {
        try
        {
            lock (detailCache)
            {
                DiskDetail(-1);          // charge le fichier si besoin
                if (!diskDetail.ContainsKey(ig)) diskOrder.Add(ig);
                diskDetail[ig] = o.ToJsonString();
                while (diskOrder.Count > 500) { diskDetail.Remove(diskOrder[0]); diskOrder.RemoveAt(0); }
                if ((DateTime.UtcNow - diskSaved).TotalSeconds < 4) return;
                diskSaved = DateTime.UtcNow;
                var snap = new Dictionary<int, string>(diskDetail);
                _ = Task.Run(() => { try { Json.Write(DetailFile, snap); } catch { } });
            }
        }
        catch { }
    }

    async Task<JsonNode> FetchDetailAsync(int id, int ig)
    {
        var js = await Q("games",
            "fields " + ListFields + ",summary,storyline,aggregated_rating,involved_companies.developer,involved_companies.publisher,involved_companies.company.name," +
            "screenshots.image_id,artworks.image_id,videos.video_id,videos.name,websites.url,websites.category,similar_games.id,similar_games.name,similar_games.slug,similar_games.first_release_date,similar_games.cover.image_id,similar_games.genres.name,similar_games.platforms.name,similar_games.total_rating," +
            $"external_games.uid,external_games.category; where id = {ig};");
        var x = (js as JsonArray)?.FirstOrDefault() ?? throw new Exception("jeu introuvable sur IGDB");
        var o = ToNode(x);
        o["id"] = id;
        var summary = S(x["summary"]);
        var story = S(x["storyline"]);
        o["description_raw"] = string.IsNullOrWhiteSpace(summary) ? story : summary;
        if (D(x["aggregated_rating"]) is double mc) o["metacritic"] = (int)Math.Round(mc);
        var devs = new JsonArray(); var pubs = new JsonArray();
        if (x["involved_companies"] is JsonArray ic)
            foreach (var c in ic)
            {
                var cn = S(c?["company"]?["name"]); if (string.IsNullOrEmpty(cn)) continue;
                if (c["developer"]?.GetValue<bool>() == true) devs.Add(new JsonObject { ["name"] = cn });
                if (c["publisher"]?.GetValue<bool>() == true) pubs.Add(new JsonObject { ["name"] = cn });
            }
        o["developers"] = devs; o["publishers"] = pubs;
        var shot = (x["screenshots"] as JsonArray)?.FirstOrDefault() ?? (x["artworks"] as JsonArray)?.FirstOrDefault();
        if (shot != null) o["background_image"] = Img(shot["image_id"], "t_1080p");
        o["_igdb"] = JsonNode.Parse(x.ToJsonString());
        lock (detailCache) detailCache[ig] = o;
        SaveDiskDetail(ig, o);
        return o;
    }

    async Task<JsonNode> RawDetailAsync(int id, JsonNode detail)
    {
        if (detail?["_igdb"] is JsonNode r) return r;
        return (await GameAsync(id))?["_igdb"];
    }

    static string TtbFile => System.IO.Path.Combine(Paths.Data, "ttb_cache.json");
    readonly object ttbGate = new();
    Dictionary<int, int[]> ttb;
    void LoadTtb() { if (ttb != null) return; try { ttb = Json.Read<Dictionary<int, int[]>>(TtbFile) ?? new(); } catch { ttb = new(); } }

    /// <summary>Durée pour finir le jeu (IGDB « time to beat », en secondes) : rapide / normale / complète. Null si IGDB n'a rien.</summary>
    public async Task<(int Fast, int Normal, int Full)?> TimeToBeatAsync(int id)
    {
        try
        {
            var igN = await IgdbIdAsync(id); if (igN == null) return null;
            int ig = igN.Value;
            lock (ttbGate) { LoadTtb(); if (ttb.TryGetValue(ig, out var t)) return (t[0], t[1], t[2]); }          // durée déjà lue : instantané
            var js = await Q("game_time_to_beats", $"fields hastily,normally,completely; where game_id = {ig}; limit 1;");
            foreach (var x in js as JsonArray ?? new JsonArray())
            {
                int h = I(x?["hastily"]), n = I(x?["normally"]), c = I(x?["completely"]);
                if (h + n + c > 0) { Dictionary<int, int[]> sn; lock (ttbGate) { ttb[ig] = new[] { h, n, c }; sn = new Dictionary<int, int[]>(ttb); } _ = Task.Run(() => { try { Json.Write(TtbFile, sn); } catch { } }); return (h, n, c); }
            }
        }
        catch (Exception ex) { Log("Durée (IGDB) : " + ex.Message); }
        return null;
    }

    readonly Dictionary<int, (int Dlc, int Exp, int Other, List<string> Names, string Url)?> extrasMem = new();

    /// <summary>DLC, extensions et remasters / remakes du jeu (IGDB) ; null si IGDB ne connaît pas le jeu.</summary>
    public async Task<(int Dlc, int Exp, int Other, List<string> Names, string Url)?> ExtrasAsync(int id)
    {
        try
        {
            var igN = await IgdbIdAsync(id); if (igN == null) return null;
            int ig = igN.Value;
            lock (extrasMem) if (extrasMem.TryGetValue(ig, out var m)) return m;
            var js = await Q("games", $"fields url,dlcs.name,expansions.name,standalone_expansions.name,remakes.name,remasters.name; where id = {ig}; limit 1;");
            foreach (var x in js as JsonArray ?? new JsonArray())
            {
                int Cnt(string k) => x?[k] is JsonArray a ? a.Count : 0;
                var names = new List<string>();
                foreach (var k in new[] { "dlcs", "expansions", "standalone_expansions", "remakes", "remasters" })
                    if (x?[k] is JsonArray a) foreach (var n in a) { var s = n?["name"]?.ToString(); if (!string.IsNullOrEmpty(s)) names.Add(s); }
                var r = (Cnt("dlcs"), Cnt("expansions") + Cnt("standalone_expansions"), Cnt("remakes") + Cnt("remasters"), names, x?["url"]?.ToString());
                lock (extrasMem) extrasMem[ig] = r;
                return r;
            }
        }
        catch (Exception ex) { Log("DLC (IGDB) : " + ex.Message); }
        return null;
    }

    readonly Dictionary<int, (bool Solo, bool Multi, bool Split, int Fr)?> modesMem = new();

    /// <summary>Modes de jeu (solo, multijoueur en ligne, écran partagé) et français (0 inconnu, 1 absent, 2 textes, 3 textes + voix) d'après IGDB : sert aux jeux qui ne sont pas sur Steam.</summary>
    public async Task<(bool Solo, bool Multi, bool Split, int Fr)?> ModesAsync(int id)
    {
        try
        {
            var igN = await IgdbIdAsync(id); if (igN == null) return null;
            int ig = igN.Value;
            lock (modesMem) if (modesMem.TryGetValue(ig, out var m)) return m;
            var js = await Q("games", $"fields game_modes.name,multiplayer_modes.onlinecoop,multiplayer_modes.splitscreen,multiplayer_modes.offlinecoop,language_supports.language.locale,language_supports.language_support_type.name; where id = {ig}; limit 1;");
            foreach (var x in js as JsonArray ?? new JsonArray())
            {
                bool solo = false, multi = false, split = false; int fr = 0;
                if (x?["game_modes"] is JsonArray gm) foreach (var n in gm)
                {
                    var s = n?["name"]?.ToString() ?? "";
                    if (s.Contains("Single", StringComparison.OrdinalIgnoreCase)) solo = true;
                    if (s.Contains("Multiplayer", StringComparison.OrdinalIgnoreCase) || s.Contains("Co-op", StringComparison.OrdinalIgnoreCase) || s.Contains("MMO", StringComparison.OrdinalIgnoreCase) || s.Contains("Battle", StringComparison.OrdinalIgnoreCase)) multi = true;
                    if (s.Contains("Split", StringComparison.OrdinalIgnoreCase)) split = true;
                }
                if (x?["multiplayer_modes"] is JsonArray mm) foreach (var n in mm)
                {
                    try { if (n?["onlinecoop"]?.GetValue<bool>() == true) multi = true; } catch { }
                    try { if (n?["splitscreen"]?.GetValue<bool>() == true) split = true; } catch { }
                }
                if (x?["language_supports"] is JsonArray ls && ls.Count > 0)
                {
                    fr = 1;
                    foreach (var n in ls)
                    {
                        var loc = n?["language"]?["locale"]?.ToString() ?? "";
                        if (!loc.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) continue;
                        var ty = n?["language_support_type"]?["name"]?.ToString() ?? "";
                        fr = Math.Max(fr, ty.Contains("Audio", StringComparison.OrdinalIgnoreCase) ? 3 : 2);
                    }
                }
                var r = (solo, multi, split, fr);
                lock (modesMem) modesMem[ig] = r;
                return r;
            }
        }
        catch (Exception ex) { Log("Modes (IGDB) : " + ex.Message); }
        return null;
    }

    readonly Dictionary<int, (List<string> Editions, string Series, List<string> SeriesGames)> seriesMem = new();

    /// <summary>Éditions du jeu (Deluxe, Game of the Year…) et série (collection ou franchise) avec les jeux qui la composent.</summary>
    public async Task<(List<string> Editions, string Series, List<string> SeriesGames)?> EditionsSeriesAsync(int id)
    {
        try
        {
            var igN = await IgdbIdAsync(id); if (igN == null) return null;
            int ig = igN.Value;
            lock (seriesMem) if (seriesMem.TryGetValue(ig, out var m)) return m;
            var eds = new List<string>();
            foreach (var x in await Q("games", $"fields name; where version_parent = {ig}; limit 10;") as JsonArray ?? new JsonArray())
            { var n = x?["name"]?.ToString(); if (!string.IsNullOrEmpty(n)) eds.Add(n); }
            string series = null; var sg = new List<string>();
            foreach (var x in await Q("games", $"fields collections.name,collections.games.name,franchises.name,franchises.games.name; where id = {ig}; limit 1;") as JsonArray ?? new JsonArray())
            {
                foreach (var key in new[] { "collections", "franchises" })
                {
                    if (series != null) break;
                    if (x?[key] is JsonArray arr && arr.Count > 0)
                    {
                        series = arr[0]?["name"]?.ToString();
                        if (arr[0]?["games"] is JsonArray gl) foreach (var gg in gl) { var n = gg?["name"]?.ToString(); if (!string.IsNullOrEmpty(n)) sg.Add(n); }
                    }
                }
            }
            var r = (eds, series, sg);
            lock (seriesMem) seriesMem[ig] = r;
            return r;
        }
        catch (Exception ex) { Log("Éditions / série (IGDB) : " + ex.Message); }
        return null;
    }

    public async Task<int?> SteamAppIdAsync(int id)
    {
        try
        {
            var ig = await IgdbIdAsync(id); if (ig == null) return null;
            var js = await Q("external_games", $"fields uid,category; where game = {ig} & category = 1; limit 5;");
            foreach (var x in js as JsonArray ?? new JsonArray())
                if (int.TryParse(S(x?["uid"]), out var app)) return app;
        }
        catch (Exception ex) { Log("Steam (IGDB) : " + ex.Message); }
        return null;
    }

    // ---------------------------------------------------------------- sorties
    public async Task<List<Game>> ReleasesAsync(string from, string to, string platforms)
    {
        if (!HasIgdb) throw new Exception("saisis tes identifiants IGDB dans Paramètres");
        return await MetaSources.ReleasesAsync(http, cfg.IgdbId, cfg.IgdbSecret, from, to, platforms);
    }

    public async Task<(int Count, List<Game> Games)> ReleasesCountAsync(string from, string to, string platforms, int pageSize)
    {
        if (!HasIgdb) throw new Exception("saisis tes identifiants IGDB dans Paramètres");
        var gs = await MetaSources.ReleasesAsync(http, cfg.IgdbId, cfg.IgdbSecret, from, to, platforms, pageSize);
        return (await MetaSources.ReleasesCountAsync(http, cfg.IgdbId, cfg.IgdbSecret, from, to, platforms), gs);
    }

    // ---------------------------------------------------------------- captures et vidéos
    public record MediaItem(bool IsVideo, string Thumb, string Url, string Title);

    public static bool IsYoutube(string url) => !string.IsNullOrEmpty(url) && url.Contains("youtube.com");

    /// <summary>Vidéos YouTube puis captures d'écran et illustrations d'IGDB.</summary>
    public async Task<List<MediaItem>> MediaAsync(int id, JsonNode detail)
    {
        var videos = new List<MediaItem>(); var shots = new List<MediaItem>(); var seen = new HashSet<string>();
        try
        {
            var raw = await RawDetailAsync(id, detail);
            foreach (var v in raw?["videos"] as JsonArray ?? new JsonArray())
            {
                var vid = S(v?["video_id"]); if (string.IsNullOrEmpty(vid) || !seen.Add(vid)) continue;
                videos.Add(new MediaItem(true, $"https://i.ytimg.com/vi/{vid}/hqdefault.jpg", "https://www.youtube.com/watch?v=" + vid, S(v["name"]) ?? "Vidéo"));
            }
            foreach (var key in new[] { "screenshots", "artworks" })
                foreach (var s in raw?[key] as JsonArray ?? new JsonArray())
                {
                    var url = Img(s?["image_id"], "t_1080p"); if (url == null || !seen.Add(url)) continue;
                    shots.Add(new MediaItem(false, Img(s["image_id"], "t_screenshot_big"), url, "Capture d'écran"));
                }
        }
        catch (Exception ex) { Log("Médias (IGDB) : " + ex.Message); }
        Log($"Médias du jeu {id} : {videos.Count} vidéo(s), {shots.Count} image(s).");
        return videos.Concat(shots).ToList();
    }

    // ---------------------------------------------------------------- boutiques
    static readonly Dictionary<int, string> SiteNames = new()
    {
        [13] = "Steam", [16] = "Epic Games", [17] = "GOG", [15] = "itch.io", [10] = "App Store", [12] = "Google Play",
    };

    public async Task<List<(string Name, string Url)>> StoreLinksAsync(int id)
    {
        var list = new List<(string, string)>();
        var raw = await RawDetailAsync(id, null);
        foreach (var w in raw?["websites"] as JsonArray ?? new JsonArray())
        {
            var url = S(w?["url"]); if (string.IsNullOrEmpty(url) || !url.StartsWith("http")) continue;
            string name = SiteNames.TryGetValue(I(w["category"]), out var n) ? n : null;
            if (name == null)
            {
                if (url.Contains("store.playstation.com")) name = "PlayStation Store";
                else if (url.Contains("xbox.com") || url.Contains("microsoft.com/store")) name = "Xbox Store";
                else if (url.Contains("nintendo.com")) name = "Nintendo eShop";
                else continue;
            }
            if (!list.Any(x => x.Item1 == name)) list.Add((name, url));
        }
        return list;
    }

    // ---------------------------------------------------------------- jeux similaires
    public async Task<List<Game>> RelatedAsync(int id, JsonNode detail)
    {
        var raw = await RawDetailAsync(id, detail);
        var list = new List<Game>();
        foreach (var s in raw?["similar_games"] as JsonArray ?? new JsonArray())
            if (s != null && S(s["name"]) != null) list.Add(ParseGame(ToNode(s)));
        return list;
    }

    /// <summary>Modes de jeu de plusieurs jeux d'un coup (numéros IGDB) : un entier par jeu, un bit par numéro de mode.</summary>
    /// <summary>Numéros IGDB de jeux Sanctuary (direct pour un identifiant IGDB, sinon par le nom exact) : numéro IGDB -> identifiants Sanctuary.</summary>
    async Task<Dictionary<int, List<int>>> MapToIgdbAsync(IEnumerable<int> ids)
    {
        var map = new Dictionary<int, List<int>>();
        foreach (var id in ids.Distinct())
        {
            int? ig = null; try { ig = await IgdbIdAsync(id); } catch { }
            if (ig == null) continue;
            if (!map.TryGetValue(ig.Value, out var l)) map[ig.Value] = l = new List<int>();
            l.Add(id);
        }
        return map;
    }

    static readonly Dictionary<string, (string Released, List<string> Genres, double? Rating, int Bits, int Max)?> infoByName = new();

    /// <summary>Informations de base d'un jeu retrouvé par son nom seul (jeux d'émulateur qui ne sont pas dans la bibliothèque) : date, genres, note, modes et nombre de joueurs. Null si IGDB ne le trouve pas avec ce nom exact.</summary>
    public async Task<(string Released, List<string> Genres, double? Rating, int Bits, int Max)?> InfoByNameAsync(string name)
    {
        name = Regex.Replace(name ?? "", @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
        if (name.Length < 2 || !HasIgdb) return null;
        var key = Norm(name);
        lock (infoByName) if (infoByName.TryGetValue(key, out var c)) return c;
        (string, List<string>, double?, int, int)? res = null;
        var js = await Q("games", $"search \"{name.Replace("\"", " ")}\"; fields id,name,first_release_date,total_rating,genres.name,game_modes,multiplayer_modes.offlinemax,multiplayer_modes.offlinecoopmax,multiplayer_modes.onlinemax,multiplayer_modes.onlinecoopmax; where version_parent = null; limit 10;");
        var arr0 = js as JsonArray;
        var x = arr0?.FirstOrDefault(h => Norm(S(h?["name"])) == key);
        if (x == null && key.Length >= 6)          // pas de nom identique : un seul jeu dont le nom commence par le même texte (sous-titre, édition…)
        {
            var near = arr0?.Where(h => { var nk = Norm(S(h?["name"])); return nk.StartsWith(key) || key.StartsWith(nk) && nk.Length >= 6; }).ToList();
            if (near != null && near.Count == 1) x = near[0];
        }
        if (x != null)
        {
            string rel = null;
            if (x["first_release_date"] != null) { try { rel = DateTimeOffset.FromUnixTimeSeconds(x["first_release_date"].GetValue<long>()).UtcDateTime.ToString("yyyy-MM-dd"); } catch { } }
            var gen = new List<string>(); if (x["genres"] is JsonArray ga) foreach (var q in ga) if (S(q?["name"]) is string gn) gen.Add(gn);
            double? rt = D(x["total_rating"]) is double r && r > 0 ? Math.Round(r / 20, 1) : null;
            int bits = 0; foreach (var m in x["game_modes"] as JsonArray ?? new JsonArray()) { var n = I(m); if (n > 0 && n < 30) bits |= 1 << n; }
            int mx = 0;
            foreach (var mm in x["multiplayer_modes"] as JsonArray ?? new JsonArray())
                foreach (var k in new[] { "offlinemax", "offlinecoopmax", "onlinemax", "onlinecoopmax" }) mx = Math.Max(mx, mm == null ? 0 : I(mm[k]));
            if (mx == 0 && (bits & 2) != 0 && (bits & 124) == 0) mx = 1;
            res = (rel, gen, rt, bits, Math.Min(mx, 99));
        }
        lock (infoByName) infoByName[key] = res;
        return res;
    }

    /// <summary>Modes de jeu et nombre maximum de joueurs de plusieurs jeux d'un coup (identifiants Sanctuary, y compris les anciens identifiants et les jeux locaux, retrouvés par leur nom).</summary>
    public async Task<Dictionary<int, (int Bits, int Max)>> ModesOfAsync(IEnumerable<int> sanctuaryIds)
    {
        var res = new Dictionary<int, (int, int)>();
        var map = await MapToIgdbAsync(sanctuaryIds);
        var list = map.Keys.ToList(); if (list.Count == 0) return res;
        var js = await Q("games", $"fields id,game_modes,multiplayer_modes.offlinemax,multiplayer_modes.offlinecoopmax,multiplayer_modes.onlinemax,multiplayer_modes.onlinecoopmax; where id = ({string.Join(",", list)}); limit 100;");
        if (js is JsonArray arr)
            foreach (var x in arr)
            {
                if (x == null) continue;
                int bits = 0;
                foreach (var m in x["game_modes"] as JsonArray ?? new JsonArray()) { var n = I(m); if (n > 0 && n < 30) bits |= 1 << n; }
                int mx = 0;
                foreach (var mm in x["multiplayer_modes"] as JsonArray ?? new JsonArray())
                    foreach (var key in new[] { "offlinemax", "offlinecoopmax", "onlinemax", "onlinecoopmax" }) mx = Math.Max(mx, mm == null ? 0 : I(mm[key]));
                if (mx == 0 && (bits & 2) != 0 && (bits & 124) == 0) mx = 1;          // solo seul
                if (map.TryGetValue(I(x["id"]), out var sids)) foreach (var sid in sids) res[sid] = (bits, Math.Min(mx, 99));
            }
        return res;
    }

    /// <summary>Jeux de réalité virtuelle parmi plusieurs jeux (identifiants Sanctuary) : perspective IGDB « Virtual Reality » ou plateforme de casque. Renvoie seulement les jeux trouvés chez IGDB.</summary>
    public async Task<Dictionary<int, (bool Vr, bool Only)>> VrOfAsync(IEnumerable<int> sanctuaryIds)
    {
        var res = new Dictionary<int, (bool, bool)>();
        var map = await MapToIgdbAsync(sanctuaryIds);
        var list = map.Keys.ToList(); if (list.Count == 0) return res;
        var js = await Q("games", $"fields id,player_perspectives,platforms.name; where id = ({string.Join(",", list)}); limit 100;");
        var vrName = new System.Text.RegularExpressions.Regex(@"\bVR\b|SteamVR|Oculus|Quest|Vive|Valve Index|Mixed Reality|Rift|Reverb|Pico", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (js is JsonArray arr)
            foreach (var x in arr)
            {
                if (x == null) continue;
                bool vr = false, nonVr = false, anyPlat = false;
                foreach (var m in x["player_perspectives"] as JsonArray ?? new JsonArray()) if (I(m) == 7) vr = true;
                foreach (var p in x["platforms"] as JsonArray ?? new JsonArray()) { var nm = p?["name"]?.ToString() ?? ""; if (nm.Length == 0) continue; anyPlat = true; if (vrName.IsMatch(nm)) vr = true; else nonVr = true; }
                if (map.TryGetValue(I(x["id"]), out var sids)) foreach (var sid in sids) res[sid] = (vr, vr && anyPlat && !nonVr);
            }
        return res;
    }

    /// <summary>Développeurs et éditeurs de plusieurs jeux d'un coup (numéros IGDB).</summary>
    public async Task<Dictionary<int, (string Dev, string Pub)>> CompaniesOfAsync(IEnumerable<int> sanctuaryIds)
    {
        var res = new Dictionary<int, (string, string)>();
        var map = await MapToIgdbAsync(sanctuaryIds);
        var list = map.Keys.ToList(); if (list.Count == 0) return res;
        var js = await Q("games", $"fields id,involved_companies.developer,involved_companies.publisher,involved_companies.company.name; where id = ({string.Join(",", list)}); limit 100;");
        if (js is JsonArray arr)
            foreach (var x in arr)
            {
                if (x == null) continue;
                var ic = x["involved_companies"] as JsonArray ?? new JsonArray();
                string Join(string role) => string.Join(", ", ic.Where(c => c?[role]?.GetValue<bool>() == true).Select(c => S(c["company"]?["name"])).Where(n => !string.IsNullOrEmpty(n)).Distinct());
                if (map.TryGetValue(I(x["id"]), out var sids)) foreach (var sid in sids) res[sid] = (Join("developer"), Join("publisher"));
            }
        return res;
    }

    readonly Dictionary<string, List<int>> companyIds = new();
    /// <summary>Numéros IGDB d'une société à partir de son nom exact (mis en cache).</summary>
    async Task<List<int>> CompanyIdsAsync(string name)
    {
        var key = Norm(name);
        lock (companyIds) if (companyIds.TryGetValue(key, out var c)) return c;
        var ids = new List<int>();
        var cj = await Q("companies", $"fields id,name; where name ~ \"{(name ?? "").Replace("\"", " ").Trim()}\"; limit 20;");
        if (cj is JsonArray ca) foreach (var x in ca) if (Norm(S(x?["name"])) == key) ids.Add(I(x["id"]));
        lock (companyIds) companyIds[key] = ids;
        return ids;
    }

    /// <summary>Autres jeux proches (mêmes genres, les mieux notés d'abord) : page par page pour le bouton « Voir d'autres ».</summary>
    public async Task<List<Game>> MoreSimilarAsync(Game g, int offset, int count = 12)
    {
        var res = new List<Game>();
        var gen = (g.Genres ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(2).Select(x => "\"" + x.Replace("\"", " ") + "\"").ToList();
        if (gen.Count == 0) return res;
        var js = await Q("games", $"fields {ListFields}; where genres.name = ({string.Join(",", gen)}) & version_parent = null & parent_game = null & total_rating_count > 15 & first_release_date != null; sort total_rating_count desc; limit {count}; offset {offset};");
        if (js is JsonArray arr) foreach (var x in arr) if (x != null && S(x["name"]) != null) res.Add(ParseGame(ToNode(x)));
        return res;
    }

    // ---------------------------------------------------------------- ancien compte IGDB : supprimé
    public Task<string> LoginAsync(string email, string password) => throw new Exception("la connexion à IGDB n'existe plus : Sanctuary utilise IGDB");
    public Task<int?> ProfileGamesCountAsync() => Task.FromResult<int?>(null);
    public Task<PullResult> PullLibraryAsync() => Task.FromResult(new PullResult { Complete = false });
    public Task<bool> PushStatusAsync(int gid, string status) => Task.FromResult(false);
    public record CollectionInfo(int Id, string Name, string Slug, int Count);
    public Task<List<CollectionInfo>> UserCollectionsAsync() => Task.FromResult(new List<CollectionInfo>());
    public Task<bool> RemoveFromCollectionAsync(int collectionId, int gameId) => Task.FromResult(false);
    public Task<List<Game>> CollectionGamesAsync(string slug) => Task.FromResult(new List<Game>());
    public Task<bool> RemoveRemoteAsync(int gid) => Task.FromResult(false);
}
