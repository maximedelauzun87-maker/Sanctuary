using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>Trouve les médias (surtout la bande-annonce) d'un jeu, même importé depuis un launcher sans fiche IGDB : IGDB par identifiant, sinon Steam (appdetails), sinon recherche IGDB par nom.</summary>
public static class TrailerFinder
{
    static readonly Dictionary<string, List<IgdbClient.MediaItem>> cache = new();

    public static async Task<List<IgdbClient.MediaItem>> FindAsync(MainWindow main, Game g, CancellationToken ct = default)
    {
        var key = g.Id + "|" + g.Name;
        lock (cache) if (cache.TryGetValue(key, out var c)) return c;
        var res = new List<IgdbClient.MediaItem>();
        try
        {
            // vidéos : Steam (fichier mp4 direct) ; captures : IGDB et Steam
            int app = 0;
            if (g.Id > 0 && main.Igdb.HasIgdb) { try { app = await main.Igdb.SteamAppIdAsync(g.Id) ?? 0; } catch { } }          // IGDB d'abord : un nom identique (« Alone in the Dark » 2008 / 2024) ne doit pas donner les images de l'autre jeu
            var emu = main.EmuEntryOf(g);          // jeu d'un émulateur (PS2, GameCube…) : la version Steam du même nom est un autre jeu (God of War 2005 / 2018)
            if (app <= 0 && emu == null) app = g.SteamLaunchId > 0 ? g.SteamLaunchId : g.SteamApp;
            int year = 0; if (!string.IsNullOrEmpty(g.Released) && g.Released.Length >= 4) int.TryParse(g.Released.Substring(0, 4), out year);
            if (year == 0) { var ym = System.Text.RegularExpressions.Regex.Match(g.Name ?? "", @"\b(19|20)\d\d\b"); if (ym.Success) int.TryParse(ym.Value, out year); }
            var steam = app > 0 ? await SteamMoviesAsync(app, year, ct) : new List<IgdbClient.MediaItem>();

            var ig = new List<IgdbClient.MediaItem>();
            if (g.Id > 0) ig = await main.Igdb.MediaAsync(g.Id, null);
            else if (main.Igdb.HasIgdb)
            {
                // jeu local : on cherche sa fiche IGDB par le nom
                var (games, _, _) = await main.Igdb.SearchAsync(g.Name, 1, "", "", "");
                var n = MainWindow.NormName(g.Name);
                var same = games.Where(x => MainWindow.NormName(x.Name) == n).ToList();
                string plat = emu?.Console switch { "ps1" => "PlayStation", "ps2" => "PlayStation 2", "ps3" => "PlayStation 3", "wii" => "Wii", _ => null };
                int Yr(Game x) => !string.IsNullOrEmpty(x.Released) && x.Released.Length >= 4 && int.TryParse(x.Released.Substring(0, 4), out var yy) ? yy : 0;
                Game hit = null;
                if (year > 0) hit = same.FirstOrDefault(x => Yr(x) == year) ?? same.FirstOrDefault(x => Math.Abs(Yr(x) - year) <= 1);          // même année d'abord : plusieurs jeux portent le même nom
                if (hit == null && plat != null) hit = same.FirstOrDefault(x => x.Platforms != null && x.Platforms.Any(p => p.Equals(plat, StringComparison.OrdinalIgnoreCase)));
                if (hit == null && year == 0 && plat == null) hit = same.FirstOrDefault() ?? games.FirstOrDefault();
                if (hit != null) ig = await main.Igdb.MediaAsync(hit.Id, null);
            }
            var vid = ig.FirstOrDefault(m => m.IsVideo) ?? steam.FirstOrDefault(m => m.IsVideo);      // 1 vidéo : YouTube (IGDB), à défaut Steam
            var pics = ig.Where(m => !m.IsVideo).Concat(steam.Where(m => !m.IsVideo)).Take(4);          // 4 captures
            res = (vid != null ? new[] { vid } : Array.Empty<IgdbClient.MediaItem>()).Concat(pics).ToList();
        }
        catch (Exception ex) { main.LogAdd("Bande-annonce : " + ex.Message); }
        if (res.Count > 0) lock (cache) cache[key] = res;          // un résultat vide (réseau coupé un instant, IGDB occupé) n'est pas mémorisé : la prochaine ouverture de la fiche réessaie
        return res;
    }

    static async Task<List<IgdbClient.MediaItem>> SteamMoviesAsync(int app, int year, CancellationToken ct)
    {
        var list = new List<IgdbClient.MediaItem>();
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RAWGame/1.0");
            var j = JsonNode.Parse(await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={app}&l=french", ct));
            var data = j?[app.ToString()]?["data"];
            var ym = System.Text.RegularExpressions.Regex.Match(data?["release_date"]?["date"]?.ToString() ?? "", @"(19|20)\d\d");
            if (year > 0 && ym.Success && Math.Abs(int.Parse(ym.Value) - year) > 1) return list;          // autre jeu du même nom (année différente) : ses images ne sont pas utilisées
            if (data?["movies"] is JsonArray movies)
                foreach (var m in movies)
                {
                    var url = m?["mp4"]?["max"]?.ToString() ?? m?["mp4"]?["480"]?.ToString() ?? m?["webm"]?["max"]?.ToString() ?? m?["webm"]?["480"]?.ToString();
                    if (string.IsNullOrEmpty(url)) continue;
                    list.Add(new IgdbClient.MediaItem(true, m?["thumbnail"]?.ToString(), url.Replace("http://", "https://"), m?["name"]?.ToString() ?? "Bande-annonce"));
                }
            if (data?["screenshots"] is JsonArray shots)
                foreach (var s in shots.Take(8))
                    list.Add(new IgdbClient.MediaItem(false, s?["path_thumbnail"]?.ToString(), s?["path_full"]?.ToString(), "Capture"));
        }
        catch { }
        return list;
    }
}
