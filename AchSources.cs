using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>Liste détaillée des succès d'un jeu, lue à la source : RPCS3 (local), RetroAchievements, Steam.</summary>
public class AchSources
{
    readonly Config cfg;
    readonly IgdbClient igdb;
    readonly Rpcs3Client rpcs3;
    public string Rpcs3LastMatch => rpcs3.LastMatch;
    /// <summary>Dossier de trophées que RPCS3 attribue automatiquement à ce jeu (null si aucun).</summary>
    public string Rpcs3DirFor(string name) { try { if (!rpcs3.Configured) return null; rpcs3.Trophies(name); return rpcs3.LastDir; } catch { return null; } }
    readonly ExophaseClient exo;
    readonly Action<string> log;
    readonly Func<AchGame, Task<Game>> resolve;
    HttpClient Http => igdb.Http;

    public AchSources(Config cfg, IgdbClient igdb, Rpcs3Client rpcs3, ExophaseClient exo, Action<string> log, Func<AchGame, Task<Game>> resolve)
    { this.cfg = cfg; this.igdb = igdb; this.rpcs3 = rpcs3; this.exo = exo; this.log = log; this.resolve = resolve; }

    /// <summary>Remarque sur la dernière lecture (progression illisible, profil privé…), affichée dans la fenêtre.</summary>
    public string Note { get; private set; }
    /// <summary>Origine de la dernière liste lue (Xbox, Steam, RPCS3, RetroAchievements, Exophase).</summary>
    public string LastSource { get; private set; }
    /// <summary>Réglé par Sanctuary : lit les succès d'un jeu Epic avec Legendary.</summary>
    public Func<AchGame, Task<List<AchItem>>> EpicHook;
    static bool IsEpic(AchGame g) => Norm((g.Detail ?? "") + (g.SourceLabel ?? "")).Contains("epic");

    static string Norm(string s) => MainWindow.NormName(s);
    static JsonNode Parse(string t) { try { return JsonNode.Parse(t); } catch { return null; } }
    static double Num(JsonNode n) => n != null && double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static string Str(JsonNode n) => n?.ToString();

    async Task<string> GetAsync(string url)
    {
        using var r = await Http.GetAsync(url);
        var text = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) { log?.Invoke($"Succès : HTTP {(int)r.StatusCode} sur {url.Split('?')[0]} → " + (text.Length > 200 ? text.Substring(0, 200) : text)); throw new Exception($"HTTP {(int)r.StatusCode}"); }
        return text;
    }

    /// <summary>Liste des succès : page « achievements » d'Exophase en français, complétée par l'état réel (Steam, RetroAchievements, RPCS3) quand il est lisible.</summary>
    public async Task<List<AchItem>> GetAsync(AchGame g)
    {
        Note = null; LastSource = "Exophase";
        if (g.Source == "meta") { LastSource = "meta-achievements.org"; Note = "Meta Quest : seule la progression (débloqués / total) est disponible, pas la liste détaillée."; return new List<AchItem>(); }
        // jeu RPCS3 : trophées lus directement dans le dossier de RPCS3 (rien à chercher sur Exophase)
        if (g.Source == "rpcs3" && rpcs3.Configured) { LastSource = "RPCS3 (dossier local)"; return rpcs3.Trophies(g.Name); }
        if (g.Source == "ra" && !string.IsNullOrWhiteSpace(cfg.RaUser) && !string.IsNullOrWhiteSpace(cfg.RaKey)) { LastSource = "RetroAchievements"; return await RetroAsync(g); }
        // jeu Xbox : succès lus directement chez Xbox (via OpenXBL) quand la clé est saisie
        if (!string.IsNullOrWhiteSpace(cfg.XblKey) && IsXbox(g))
        {
            try { var xb = await XboxAsync(g); if (xb.Count > 0) { LastSource = "Xbox (direct)"; return xb; } }
            catch (Exception ex) { log?.Invoke("Succès Xbox : " + ex.Message); }
        }
        // jeu Epic : succès lus directement par Legendary (compte déjà connecté pour la bibliothèque)
        if (IsEpic(g) && EpicHook != null)
        {
            try { var ep = await EpicHook(g); if (ep != null && ep.Count > 0) { LastSource = "Epic (Legendary)"; return ep; } }
            catch (Exception ex) { log?.Invoke("Succès Epic : " + ex.Message); }
        }
        // source directe d'abord (Steam, RetroAchievements, RPCS3…) : Exophase n'est consulté que si aucune source directe n'existe pour ce jeu
        List<AchItem> direct = null; string directErr = null;
        try { direct = await DirectAsync(g); }
        catch (Exception ex) { directErr = ex.Message; }
        var directNote = Note; Note = null;
        if (direct != null && direct.Count > 0 && direct.Any(d => d.Earned.HasValue)) { Note = directNote; return direct; }

        LastSource = "Exophase";
        List<AchItem> page = null; string pageErr = null;
        try { page = await exo.GameAchievementsAsync(g); }
        catch (Exception ex) { pageErr = ex.Message; log?.Invoke("Succès Exophase : " + ex.Message); }


        // état réel du profil Exophase : API interne du joueur (débloqué / verrouillé, date), quand la page publique ne l'indique pas
        List<AchItem> api = null;
        if (g.Source == "exo" || g.Source == "exo+rpcs3")
        {
            bool needState = page == null || !page.Any(p => p.Earned.HasValue);
            if (needState && !(direct != null && direct.Count > 0 && direct.Any(d => d.Earned.HasValue)))
            {
                try { api = await exo.AchievementsAsync(g); }
                catch (Exception ex) { log?.Invoke("Succès Exophase (profil) : " + ex.Message); }
            }
        }
        if (api != null && api.Count > 0)
        {
            if (page == null) { LastSource = "Exophase (ton profil)"; return api; }
            static string K2(string t) { var i = t?.IndexOf(" | ", StringComparison.Ordinal) ?? -1; return Norm(i >= 0 ? t.Substring(i + 3) : t); }
            var amap = new Dictionary<string, AchItem>();
            foreach (var a in api) amap[K2(a.Title)] = a;
            int found = 0;
            foreach (var p in page)
                if (amap.TryGetValue(K2(p.Title), out var a))
                {
                    found++;
                    if (a.Earned.HasValue) p.Earned = a.Earned;
                    if (a.Date > 0) p.Date = a.Date;
                    if (!p.Rarity.HasValue) p.Rarity = a.Rarity;
                    if (string.IsNullOrEmpty(p.Icon)) p.Icon = a.Icon;
                }
            if (found == 0 && page.Count == api.Count) for (int i = 0; i < page.Count; i++) { page[i].Earned = api[i].Earned; if (api[i].Date > 0) page[i].Date = api[i].Date; }
            LastSource = "Exophase (ton profil)";
        }

        if (page == null)
        {
            if (direct != null) { Note = (pageErr != null ? "Page Exophase illisible (" + pageErr + ") — " : "") + directNote; return direct; }
            throw new Exception(pageErr + (directErr != null ? " ; " + directErr : ""));
        }
        if (direct != null)
        {
            static string K(string t) { var i = t?.IndexOf(" | ", StringComparison.Ordinal) ?? -1; return Norm(i >= 0 ? t.Substring(i + 3) : t); }
            var map = new Dictionary<string, AchItem>();
            foreach (var d in direct) map[K(d.Title)] = d;
            int hit = 0;
            foreach (var p in page)
            {
                if (!map.TryGetValue(K(p.Title), out var d)) continue;
                hit++;
                if (d.Earned.HasValue) p.Earned = d.Earned;
                if (d.Date > 0) p.Date = d.Date;
                if (!p.Rarity.HasValue) p.Rarity = d.Rarity;
                if (string.IsNullOrEmpty(p.Icon)) p.Icon = d.Icon;
            }
            Note = directNote;
        }
        else if (!page.Any(p => p.Earned.HasValue))
        {
            // la page publique ne dit pas ce que tu as débloqué : on recopie l'état depuis ton profil Exophase (liste des succès obtenus)
            bool copied = false;
            if (g.Links != null && g.Links.Count > 0)
            {
                try
                {
                    var mine = await exo.AchievementsAsync(g);
                    static string K2(string t) { var i = t?.IndexOf(" | ", StringComparison.Ordinal) ?? -1; return Norm(i >= 0 ? t.Substring(i + 3) : t); }
                    var byTitle = new Dictionary<string, AchItem>();
                    foreach (var m in mine) byTitle[K2(m.Title)] = m;
                    bool explicitStates = mine.Any(m => m.Earned == false);
                    int matched = 0;
                    foreach (var p in page)
                    {
                        if (byTitle.TryGetValue(K2(p.Title), out var m))
                        {
                            matched++;
                            p.Earned = m.Earned ?? true;
                            if (m.Date > 0) p.Date = m.Date;
                            if (!p.Rarity.HasValue) p.Rarity = m.Rarity;
                        }
                        else if (explicitStates) p.Earned = false;
                    }
                    // liste ne contenant que les succès obtenus : les autres sont donc verrouillés
                    if (!explicitStates && matched > 0) foreach (var p in page) p.Earned ??= false;
                    copied = matched > 0;
                    if (copied) Note = "État copié depuis ton profil Exophase.";
                }
                catch (Exception ex) { log?.Invoke("État Exophase : " + ex.Message); }
            }
            if (!copied)
                Note = "État débloqué/verrouillé indisponible pour cette plateforme : la page publique d'Exophase ne l'indique pas.";
        }
        return page;
    }

    static bool IsXbox(AchGame g) => Norm((g.Detail ?? "") + (g.SourceLabel ?? "")).Contains("xbox");

    readonly Dictionary<string, (DateTime At, JsonNode Data)> xblCache = new(); DateTime xblBlockUntil = DateTime.MinValue;
    async Task<JsonNode> XblAsync(string path)
    {
        // OpenXBL : 60 requêtes par 5 min au plus. Réponses gardées 10 min ; après un refus (429), pause de 5 min
        lock (xblCache) if (xblCache.TryGetValue(path, out var hit) && (DateTime.Now - hit.At).TotalMinutes < 10) return hit.Data;
        if (DateTime.Now < xblBlockUntil) throw new Exception("OpenXBL : limite de requêtes atteinte (réessaie dans quelques minutes)");
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://xbl.io/api/v2/" + path);
        req.Headers.TryAddWithoutValidation("X-Authorization", cfg.XblKey.Trim());
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        req.Headers.TryAddWithoutValidation("Accept-Language", "fr-FR");
        using var r = await Http.SendAsync(req);
        var text = await r.Content.ReadAsStringAsync();
        if ((int)r.StatusCode is 401 or 403) throw new Exception("clé OpenXBL refusée (vérifie-la dans Paramètres)");
        if ((int)r.StatusCode == 429) { xblBlockUntil = DateTime.Now.AddMinutes(5); throw new Exception("OpenXBL : limite de requêtes atteinte (réessaie dans quelques minutes)"); }
        if (!r.IsSuccessStatusCode) throw new Exception($"OpenXBL HTTP {(int)r.StatusCode}");
        var parsed = Parse(text);
        if (parsed?["code"]?.ToString() == "429" || parsed?["content"]?["limitType"] != null)          // OpenXBL répond parfois « trop de requêtes » avec un code HTTP 200 : ne pas le garder en mémoire comme une vraie réponse
        {
            xblBlockUntil = DateTime.Now.AddMinutes(5);
            throw new Exception("OpenXBL : limite de requêtes atteinte (réessaie dans quelques minutes)");
        }
        if (parsed != null) lock (xblCache) xblCache[path] = (DateTime.Now, parsed);
        return parsed;
    }

    /// <summary>Temps de jeu Xbox en minutes (statistique « MinutesPlayed » du jeu, via OpenXBL) ; 0 si introuvable. Les réponses sont écrites dans le Journal pour pouvoir ajuster.</summary>
    public async Task<double> XboxMinutesAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(cfg.XblKey)) return 0;
        try
        {
            var acc = await XblAsync("account");
            var accRoot = acc?["content"] ?? acc;          // OpenXBL range parfois la réponse dans « content »
            var xuid = Str(accRoot?["profileUsers"]?[0]?["id"]) ?? Str(accRoot?["xuid"]) ?? Str(acc?["profileUsers"]?[0]?["id"]);
            if (string.IsNullOrEmpty(xuid)) { var raw = acc?.ToJsonString() ?? "(vide)"; log?.Invoke("Xbox (temps de jeu) : compte introuvable, réponse : " + (raw.Length > 300 ? raw.Substring(0, 300) : raw)); return 0; }
            var want = Norm(name); string titleId = null;
            var list = await XblAsync("achievements");
            var listRoot = list?["content"] ?? list;
            foreach (var t in (listRoot?["titles"] as JsonArray) ?? new JsonArray())
            {
                var n = Norm(Str(t?["name"]) ?? "");
                if (n.Length > 0 && (n == want || (n.Length >= 6 && want.Length >= 6 && (ContainsSameGame(n, want) || ContainsSameGame(want, n))))) { titleId = Str(t["titleId"]); break; }
            }
            if (string.IsNullOrEmpty(titleId)) { log?.Invoke("Xbox (temps de jeu) : « " + name + " » introuvable dans ton historique Xbox"); return 0; }
            var body = "{\"xuids\":[\"" + xuid + "\"],\"stats\":[{\"name\":\"MinutesPlayed\",\"titleId\":\"" + titleId + "\"}]}";
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://xbl.io/api/v2/player/stats");
            req.Headers.TryAddWithoutValidation("X-Authorization", cfg.XblKey.Trim());
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var r = await Http.SendAsync(req);
            var text = await r.Content.ReadAsStringAsync();
            log?.Invoke("Xbox (temps de jeu) " + name + " : HTTP " + (int)r.StatusCode + " " + (text.Length > 300 ? text.Substring(0, 300) : text));
            double found = 0;
            void Walk(JsonNode n)
            {
                if (n is JsonObject o)
                {
                    if (Str(o["name"]) == "MinutesPlayed") { var v = Num(o["value"]); if (v > found) found = v; }
                    foreach (var kv in o) Walk(kv.Value);
                }
                else if (n is JsonArray a) foreach (var x in a) Walk(x);
            }
            Walk(Parse(text));
            return found;
        }
        catch (Exception ex) { log?.Invoke("Xbox (temps de jeu) : " + ex.Message); return 0; }
    }

    /// <summary>Date de dernière partie de chaque jeu de ton historique Xbox (OpenXBL, même requête que les succès, gardée 10 min) : nom du jeu -> secondes Unix.</summary>
    public async Task<Dictionary<string, double>> XboxLastPlayedAsync()
    {
        var res = new Dictionary<string, double>();
        if (string.IsNullOrWhiteSpace(cfg.XblKey)) return res;
        var list = await XblAsync("achievements");
        var root = list?["content"] ?? list;
        int n = 0; string sample = null;
        foreach (var t in (root?["titles"] as JsonArray) ?? new JsonArray())
        {
            var name = Str(t?["name"]); if (string.IsNullOrEmpty(name)) continue; n++;
            double ts = FindXboxLast(t, 0);
            if (sample == null) { var js = t.ToJsonString(); sample = name + " : " + (js.Length > 300 ? js.Substring(0, 300) : js); }
            if (ts > 0 && (!res.TryGetValue(name, out var old) || ts > old)) res[name] = ts;
        }
        log?.Invoke("Xbox (dernières parties) : " + n + " jeu(x) lus, " + res.Count + " avec une date. Exemple : " + sample);
        return res;
    }

    static double FindXboxLast(JsonNode node, int depth)
    {
        if (node == null || depth > 4) return 0;
        if (node is JsonObject o)
        {
            foreach (var kv in o)
            {
                var k = kv.Key.ToLowerInvariant();
                if (k.Contains("lasttimeplayed") || k.Contains("lastplayed"))
                {
                    var txt = Str(kv.Value);
                    if (txt != null && DateTimeOffset.TryParse(txt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var dt) && dt.Year > 2000) return dt.ToUnixTimeSeconds();
                }
                var r = FindXboxLast(kv.Value, depth + 1); if (r > 0) return r;
            }
        }
        else if (node is JsonArray a) foreach (var x in a) { var r = FindXboxLast(x, depth + 1); if (r > 0) return r; }
        return 0;
    }

    /// <summary>Succès Xbox lus chez Xbox (OpenXBL, clé gratuite) : état débloqué/verrouillé, date, rareté, icône.</summary>
    async Task<List<AchItem>> XboxAsync(AchGame g)
    {
        bool x360 = Norm(g.Detail ?? "").Contains("360");
        var want = Norm(g.Name);
        string titleId = null, xuid = null;
        if (x360)
        {
            var acc = await XblAsync("account");
            xuid = Str(acc?["profileUsers"]?[0]?["id"]);
            if (string.IsNullOrEmpty(xuid)) throw new Exception("compte Xbox introuvable");
        }
        var list = await XblAsync(x360 ? $"achievements/x360/{xuid}" : "achievements");
        var titles = (list?["titles"] as JsonArray) ?? (list?["achievements"] as JsonArray) ?? new JsonArray();
        foreach (var t in titles)
        {
            if (t == null) continue;
            var n = Norm(Str(t["name"]) ?? Str(t["title"]) ?? "");
            if (n.Length > 0 && (n == want || (n.Length >= 6 && want.Length >= 6 && (ContainsSameGame(n, want) || ContainsSameGame(want, n))))) { titleId = Str(t["titleId"]) ?? Str(t["id"]); break; }
        }
        if (string.IsNullOrEmpty(titleId)) throw new Exception("jeu introuvable dans ton historique Xbox");
        var det = await XblAsync(x360 ? $"achievements/x360/{xuid}/title/{titleId}" : $"achievements/title/{titleId}");
        var arr = (det?["achievements"] as JsonArray) ?? (det as JsonArray);
        if (arr == null || arr.Count == 0) throw new Exception("aucun succès renvoyé par Xbox");
        var res = new List<AchItem>();
        foreach (var a in arr)
        {
            if (a == null) continue;
            bool? earned = null; double date = 0;
            var ps = Str(a["progressState"]);
            if (ps != null) earned = ps.Equals("Achieved", StringComparison.OrdinalIgnoreCase);
            else if (a["unlocked"] != null) earned = a["unlocked"]!.ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
            var tu = Str(a["progression"]?["timeUnlocked"]) ?? Str(a["timeUnlocked"]);
            if (earned == true && DateTime.TryParse(tu, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt) && dt.Year > 2000)
                date = new DateTimeOffset(dt, TimeSpan.Zero).ToUnixTimeSeconds();
            string icon = null;
            if (a["mediaAssets"] is JsonArray ma) icon = ma.Select(m => Str(m?["url"])).FirstOrDefault(u => !string.IsNullOrEmpty(u));
            icon ??= Str(a["imageUnlocked"]) ?? Str(a["imageUrl"]);
            var desc = Str(a["description"]);
            if (string.IsNullOrWhiteSpace(desc) || earned != true) desc = string.IsNullOrWhiteSpace(Str(a["lockedDescription"])) ? desc : Str(a["lockedDescription"]);
            double? rar = a["rarity"]?["currentPercentage"] != null ? Num(a["rarity"]["currentPercentage"]) : null;
            int pts = (int)Num(a["gamerscore"]);
            if (pts == 0 && a["rewards"] is JsonArray rw) pts = (int)rw.Select(x => Num(x?["value"])).FirstOrDefault();
            res.Add(new AchItem { Title = Str(a["name"]) ?? "", Desc = desc ?? "", Earned = earned, Date = date, Icon = icon, Rarity = rar, Points = pts, Lang = "fr" });
        }
        Note = "Succès lus directement chez Xbox.";
        return res;
    }

    async Task<List<AchItem>> DirectAsync(AchGame g)
    {
        var det = Norm(g.Detail ?? "");
        bool ps3 = g.Source.Contains("rpcs3") || det.Contains("ps3") || det.Contains("playstation3") || det.Contains("rpcs3");
        string why = null;

        if (ps3 && rpcs3.Configured)
        {
            try { LastSource = "RPCS3 (dossier local)"; return rpcs3.Trophies(g.Name); }
            catch (Exception ex) { why = "RPCS3 : " + ex.Message; log?.Invoke("Succès " + why); }
        }
        if (det.Contains("retro"))
        {
            if (string.IsNullOrWhiteSpace(cfg.RaUser) || string.IsNullOrWhiteSpace(cfg.RaKey))
                throw new Exception("RetroAchievements : saisissez votre pseudo et votre clé API dans Paramètres (Liste des succès)");
            LastSource = "RetroAchievements"; return await RetroAsync(g);
        }
        if (det.Contains("steam") || det.Contains("pc") || det.Contains("windows") || det.Contains("epic") || det.Contains("gog") || det.Contains("ubisoft") || det == "ea")
        {
            if (string.IsNullOrWhiteSpace(cfg.SteamKey) || string.IsNullOrWhiteSpace(cfg.SteamUser))
                throw new Exception("Steam : saisissez votre clé API et votre pseudo dans Paramètres (Liste des succès)");
            LastSource = "Steam (direct)"; return await SteamAsync(g);
        }
        if (why != null) throw new Exception(why);
        throw new Exception($"pas de source directe pour la plateforme « {g.Detail} » (disponibles : Steam, RetroAchievements, PS3 via RPCS3)");
    }

    /// <summary>Tous les jeux RetroAchievements du compte (progression par jeu) : sert à la barre des plateformes et au filtre « Retro ».</summary>
    public async Task<List<AchGame>> RaGamesAsync()
    {
        var res = new List<AchGame>();
        if (string.IsNullOrWhiteSpace(cfg.RaUser) || string.IsNullOrWhiteSpace(cfg.RaKey)) return res;
        var u = Uri.EscapeDataString(cfg.RaUser.Trim());
        var k = Uri.EscapeDataString(cfg.RaKey.Trim());
        for (int offset = 0; offset < 5000; offset += 500)
        {
            var j = Parse(await GetAsync($"https://retroachievements.org/API/API_GetUserCompletionProgress.php?z={u}&y={k}&u={u}&c=500&o={offset}"));
            var results = j?["Results"] as JsonArray;
            if (results == null || results.Count == 0) break;
            foreach (var x in results)
            {
                if (x == null) continue;
                var title = Str(x["Title"]); if (string.IsNullOrWhiteSpace(title)) continue;
                int earned = (int)Math.Max(Num(x["NumAwarded"]), Num(x["NumAwardedHardcore"]));
                var icon = Str(x["ImageIcon"]);
                double last = 0;
                if (DateTime.TryParse(Str(x["MostRecentAwardedDate"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
                    last = new DateTimeOffset(dt, TimeSpan.Zero).ToUnixTimeSeconds();
                var kind = (Str(x["HighestAwardKind"]) ?? "").ToLowerInvariant();
                var console = Str(x["ConsoleName"]);
                res.Add(new AchGame
                {
                    Source = "ra", Name = title, AppId = (int)Num(x["GameID"]), Earned = earned, Total = (int)Num(x["MaxPossible"]),
                    Detail = string.IsNullOrWhiteSpace(console) ? "RetroAchievements" : "RetroAchievements · " + console,
                    Icon = string.IsNullOrEmpty(icon) ? null : "https://media.retroachievements.org" + (icon.StartsWith("/") ? icon : "/" + icon),
                    Last = last, Award = kind.Contains("mastered") ? "mastered" : kind.Contains("completed") ? "completed" : kind.Contains("beaten-hardcore") ? "beaten-hardcore" : kind.Contains("beaten") ? "beaten-softcore" : "",
                });
            }
            if (results.Count < 500) break;
        }
        log?.Invoke($"RetroAchievements : {res.Count} jeux, {res.Sum(g => g.Earned)} succès");
        return res;
    }

    // ---------------------------------------------------------------- Steam (API officielle, en français)
    async Task<List<AchItem>> SteamAsync(AchGame g)
    {
        var key = Uri.EscapeDataString(cfg.SteamKey.Trim());
        int appId = 0;
        try
        {
            var game = await resolve(g);
            if (game != null) appId = await igdb.SteamAppIdAsync(game.Id) ?? 0;
        }
        catch (Exception ex) { log?.Invoke("Steam : fiche IGDB : " + ex.Message); }
        if (appId == 0)
        {
            var s = Parse(await GetAsync("https://store.steampowered.com/api/storesearch/?cc=fr&l=french&term=" + Uri.EscapeDataString(g.Name)));
            var items = (s?["items"] as JsonArray)?.Where(x => x != null).ToList() ?? new List<JsonNode>();
            var best = items.FirstOrDefault(x => Norm(Str(x["name"])) == Norm(g.Name));
            if (best != null) appId = (int)Num(best["id"]);
        }
        if (appId == 0) throw new Exception("Steam : jeu introuvable sur Steam");

        var user = cfg.SteamUser.Trim();
        string steamId = user.Length == 17 && user.All(char.IsDigit) ? user : null;
        if (steamId == null)
        {
            var v = Parse(await GetAsync($"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={key}&vanityurl={Uri.EscapeDataString(user)}"));
            steamId = Str(v?["response"]?["steamid"]);
            if (string.IsNullOrEmpty(steamId)) throw new Exception("Steam : pseudo introuvable (utilisez le SteamID à 17 chiffres, ou l'identifiant de l'adresse de votre profil)");
        }

        var schema = Parse(await GetAsync($"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={key}&appid={appId}&l=french"));
        var defs = schema?["game"]?["availableGameStats"]?["achievements"] as JsonArray;
        if (defs == null || defs.Count == 0) throw new Exception("Steam : ce jeu n'a pas de succès");

        var earned = new Dictionary<string, (bool Done, double Time)>();
        try
        {
            var pl = Parse(await GetAsync($"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?key={key}&steamid={steamId}&appid={appId}&l=french"));
            if (pl?["playerstats"]?["achievements"] is JsonArray pa)
                foreach (var a in pa) earned[Str(a["apiname"]) ?? ""] = (Num(a["achieved"]) != 0, Num(a["unlocktime"]));
            else
            {
                var err = Str(pl?["playerstats"]?["error"]);
                log?.Invoke("Steam : pas de progression : " + err);
                Note = "⚠ Steam ne donne pas ta progression" + (string.IsNullOrEmpty(err) ? "" : " (" + err + ")") + ". Mets « Détails du jeu » en Public : Steam > Profil > Modifier le profil > Confidentialité.";
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("Steam : progression illisible : " + ex.Message);
            Note = "⚠ Progression Steam illisible (" + ex.Message + "). Mets ton profil et « Détails du jeu » en Public : Steam > Profil > Modifier le profil > Confidentialité.";
        }
        if (Note == null && earned.Count == 0) Note = "⚠ Aucune donnée de progression reçue pour ce jeu (SteamID " + steamId + ", jeu " + appId + ").";

        var rarity = new Dictionary<string, double>();
        try
        {
            var gp = Parse(await GetAsync($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appId}"));
            if (gp?["achievementpercentages"]?["achievements"] is JsonArray ga)
                foreach (var x in ga) rarity[Str(x["name"]) ?? ""] = Num(x["percent"]);
        }
        catch (Exception ex) { log?.Invoke("Steam : pourcentages mondiaux indisponibles : " + ex.Message); }

        var res = new List<AchItem>();
        foreach (var d in defs)
        {
            var name = Str(d["name"]) ?? "";
            earned.TryGetValue(name, out var e);
            bool hidden = Num(d["hidden"]) != 0;
            var desc = Str(d["description"]) ?? "";
            res.Add(new AchItem
            {
                Title = Str(d["displayName"]) ?? name,
                Desc = desc.Length > 0 ? desc : hidden ? "Succès caché" : "",
                Earned = earned.Count > 0 ? e.Done : null,
                Date = e.Done ? e.Time : 0,
                Icon = Str(e.Done ? d["icon"] : d["icongray"]) ?? Str(d["icon"]),
                Lang = "fr", Rarity = rarity.TryGetValue(name, out var pc) ? pc : null,
            });
        }
        return res;
    }

    // ---------------------------------------------------------------- RetroAchievements (API officielle)
    /// <summary>Un nom contient l'autre, mais ce n'est pas une suite / un numéro différent (« Galaxy » ≠ « Galaxy 2 », « II », « III »…).</summary>
    internal static bool ContainsSameGame(string shorter, string longer)
    {
        if (shorter.Length < 6 || !longer.Contains(shorter)) return false;
        // ce qui dépasse doit être uniquement une mention d'édition ; tout autre mot (suite, sous-titre, DLC : « Origins », « Ragnarök »…) = autre jeu
        var rest = longer.Replace(shorter, "");
        if (rest.Length == 0) return true;
        foreach (var w in EditionWords) rest = rest.Replace(w, "");
        return rest.Length == 0;
    }

    static readonly string[] EditionWords =
    {
        "gameoftheyearedition", "gameoftheyear", "definitiveedition", "completeedition", "deluxeedition", "ultimateedition", "standardedition", "enhancededition",
        "anniversaryedition", "legendaryedition", "limitededition", "goldedition", "premiumedition", "specialedition", "digitaldeluxe", "directorscut", "editionspeciale",
        "remastered", "remaster", "definitive", "complete", "deluxe", "ultimate", "enhanced", "anniversary", "premium", "special", "edition", "version", "goty", "gold", "hd",
    };

    static string Loose(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant(), @"[\(\[].*?[\)\]]", " ");
        s = Norm(s);
        return s.StartsWith("the") ? s.Substring(3) : s;
    }

    internal static int RaConsoleId(string text)
    {
        var t = (text ?? "").ToLowerInvariant();
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"ps2|playstation ?2")) return 21;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"psp|portable")) return 41;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"ps1|psx|playstation( ?1)?$|playstation$")) return 12;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"snes|super nintendo|super famicom")) return 3;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"nintendo 64|\bn64\b")) return 2;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"gamecube")) return 16;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"mega drive|genesis")) return 1;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"master system")) return 11;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"saturn")) return 39;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"dreamcast")) return 40;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"pc engine|turbografx")) return 8;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"\bnes\b|famicom")) return 7;
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"wii(?!\s?u)")) return 19;
        return 0;
    }

    /// <summary>Cherche le jeu par son nom dans la liste RetroAchievements de sa console (PS2 = 21, PS1 = 12, PSP = 41, SNES = 3).</summary>
    async Task<int> RaFindInConsoleAsync(AchGame g, string u, string k)
    {
        int cid = RaConsoleId(g.Detail); if (cid == 0) return 0;
        var want = Loose(g.Name);
        foreach (int c in cid == 19 ? new[] { 19, 16 } : new[] { cid })          // Dolphin : jeux Wii puis GameCube
        {
            var rawList = await GetAsync($"https://retroachievements.org/API/API_GetGameList.php?z={u}&y={k}&i={c}&f=1");
            var j = Parse(rawList);
            var arr = j as JsonArray ?? j?["Results"] as JsonArray;
            if (arr == null) { log?.Invoke($"RetroAchievements : liste de la console {c} illisible : " + (rawList.Length > 160 ? rawList.Substring(0, 160) : rawList)); continue; }
            var hit = arr.Where(x => x != null).Select(x => (x, l: Loose(Str(x["Title"]))))
                .Where(t => t.l == want || (t.l.Length >= 6 && want.Length >= 6 && (t.l.Length <= want.Length ? ContainsSameGame(t.l, want) : ContainsSameGame(want, t.l))))
                .OrderByDescending(t => t.l == want ? 1 : 0).ThenByDescending(t => Num(t.x["NumAchievements"])).FirstOrDefault();
            try
            {
                var near = arr.Where(x => x != null).Select(x => Str(x["Title"]) ?? "").Where(t => Loose(t).Contains(want.Length > 8 ? want.Substring(0, 8) : want)).Take(6).ToList();
                log?.Invoke($"RetroAchievements : liste de la console {c} = {arr.Count} jeux ; « {g.Name} » (recherché « {want} ») → " + (hit.x != null ? "trouvé" : "introuvable") + " ; titres proches : " + string.Join(" | ", near));
            }
            catch { }
            if (hit.x != null) return (int)Num(hit.x["ID"]);
        }
        return 0;
    }

    /// <summary>Liste des jeux d'une console qui ont des succès sur RetroAchievements (titre, identifiant, nombre de succès) ; null si la liste est illisible.</summary>
    internal async Task<List<(string Title, int Id, int Ach)>> RaConsoleListAsync(int cid)
    {
        var u = Uri.EscapeDataString(cfg.RaUser.Trim());
        var k = Uri.EscapeDataString(cfg.RaKey.Trim());
        var j = Parse(await GetAsync($"https://retroachievements.org/API/API_GetGameList.php?z={u}&y={k}&i={cid}&f=1"));
        var arr = j as JsonArray ?? j?["Results"] as JsonArray;
        if (arr == null) return null;
        var res = new List<(string Title, int Id, int Ach)>();
        foreach (var x in arr) if (x != null) res.Add((Str(x["Title"]) ?? "", (int)Num(x["ID"]), (int)Num(x["NumAchievements"])));
        return res;
    }

    /// <summary>Jeu de la liste RetroAchievements qui correspond au nom (Id = 0 si aucun).</summary>
    internal static (string Title, int Id, int Ach) RaPickMatch(List<(string Title, int Id, int Ach)> list, string name)
    {
        var want = Loose(name);
        return list.Where(t => { var l = Loose(t.Title); return l == want || (l.Length >= 6 && want.Length >= 6 && (l.Length <= want.Length ? ContainsSameGame(l, want) : ContainsSameGame(want, l))); })
            .OrderByDescending(t => Loose(t.Title) == want ? 1 : 0).ThenByDescending(t => t.Ach).FirstOrDefault();
    }

    /// <summary>Trouve le jeu dans RetroAchievements et lit la liste de ses versions reconnues (noms des fichiers de référence, avec leur région).</summary>
    /// <summary>Versions du dernier jeu lu qui demandent un correctif (traduction, MSU-1…) : nom du fichier de référence et étiquettes.</summary>
    internal List<string> RaPatches = new();

    internal async Task<(int Id, List<string> Names)> RaGameHashesAsync(AchGame g)
    {
        RaPatches = new List<string>();
        var u = Uri.EscapeDataString(cfg.RaUser.Trim());
        var k = Uri.EscapeDataString(cfg.RaKey.Trim());
        int id = g.AppId;
        if (id == 0) id = await RaFindInConsoleAsync(g, u, k);
        if (id == 0) return (0, new List<string>());
        var j = Parse(await GetAsync($"https://retroachievements.org/API/API_GetGameHashes.php?z={u}&y={k}&i={id}"));
        var arr = j?["Results"] as JsonArray ?? j as JsonArray;
        var names = arr == null ? new List<string>() : arr.Where(x => x != null).Select(x => Str(x["Name"]) ?? "").Where(n => n != "").ToList();
        try
        {
            if (arr != null)
                foreach (var x in arr)
                {
                    if (x == null) continue;
                    var pu = Str(x["PatchUrl"]); var nm = Str(x["Name"]) ?? "";
                    var labels = x["Labels"] is JsonArray la ? string.Join(", ", la.Where(l => l != null).Select(l => l.ToString())) : "";
                    if (!string.IsNullOrEmpty(pu) || labels.IndexOf("patch", StringComparison.OrdinalIgnoreCase) >= 0 || labels.IndexOf("msu", StringComparison.OrdinalIgnoreCase) >= 0) RaPatches.Add(nm + (labels != "" ? "  [" + labels + "]" : ""));
                }
        }
        catch { }
        return (id, names);
    }

    async Task<List<AchItem>> RetroAsync(AchGame g)
    {
        var u = Uri.EscapeDataString(cfg.RaUser.Trim());
        var k = Uri.EscapeDataString(cfg.RaKey.Trim());
        int gameId = g.AppId;
        if (gameId == 0)
        {
            var want = Loose(g.Name);
            for (int offset = 0; offset < 2000 && gameId == 0; offset += 500)
            {
                var j = Parse(await GetAsync($"https://retroachievements.org/API/API_GetUserCompletionProgress.php?z={u}&y={k}&u={u}&c=500&o={offset}"));
                var results = j?["Results"] as JsonArray;
                if (results == null || results.Count == 0) break;
                var hit = results.Where(x => x != null).Select(x => (x, l: Loose(Str(x["Title"]))))
                    .Where(t => t.l == want || (t.l.Length >= 8 && want.Length >= 8 && (t.l.Length <= want.Length ? ContainsSameGame(t.l, want) : ContainsSameGame(want, t.l))))
                    .OrderByDescending(t => t.l == want ? 1 : 0).ThenByDescending(t => Num(t.x["MaxPossible"])).FirstOrDefault();          // à titre égal, l'ensemble le plus fourni (pas un sous-ensemble de 1 succès)
                if (hit.x != null) gameId = (int)Num(hit.x["GameID"]);
            }
        }
        if (gameId == 0) gameId = await RaFindInConsoleAsync(g, u, k);          // jeu jamais joué sur ton compte RA : cherché dans la liste de sa console
        if (gameId == 0) throw new Exception("RetroAchievements : jeu introuvable (ni dans tes jeux joués, ni dans la liste de sa console)");
        try { g.AppId = gameId; } catch { }          // identifiant retenu : les actualisations suivantes n'ont plus à rechercher le jeu

        var info = Parse(await GetAsync($"https://retroachievements.org/API/API_GetGameInfoAndUserProgress.php?z={u}&y={k}&u={u}&g={gameId}"));
        var ach = info?["Achievements"] as JsonObject;
        if (ach == null || ach.Count == 0) throw new Exception("RetroAchievements : aucun succès pour ce jeu");
        var res = new List<AchItem>();
        foreach (var kv in ach.OrderBy(x => Num(x.Value?["DisplayOrder"])))
        {
            var a = kv.Value; if (a == null) continue;
            var dateStr = Str(a["DateEarnedHardcore"]) ?? Str(a["DateEarned"]);
            double date = 0; bool got = !string.IsNullOrEmpty(dateStr);
            if (got && DateTime.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
                date = new DateTimeOffset(dt, TimeSpan.Zero).ToUnixTimeSeconds();
            var badge = Str(a["BadgeName"]);
            res.Add(new AchItem
            {
                Title = Str(a["Title"]) ?? "", Desc = Str(a["Description"]) ?? "", Earned = got, Date = date,
                Icon = badge == null ? null : $"https://media.retroachievements.org/Badge/{badge}{(got ? "" : "_lock")}.png",
            });
        }
        return res;
    }
}
