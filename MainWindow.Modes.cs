namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Modes de jeu (solo, multijoueur, coop…) des jeux de la bibliothèque : une requête IGDB pour 100 jeux, en tâche de fond, une seule fois par jeu. Sert au filtre « jouable à plusieurs ».</summary>
    bool modesRunning;

    /// <summary>Pour les jeux sans mode de jeu sur IGDB : les catégories de leur page Steam (solo, multijoueur, coop, écran partagé…), une requête toutes les 1,6 s pour rester sous la limite de Steam.</summary>
    async Task BackfillSteamModesAsync()
    {
        List<Game> todo;
        lock (lib.Lock) todo = lib.Games.Values.Where(g => g.ModesBits == 0 && !g.ModesSteamChecked && g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-")).ToList();
        if (todo.Count == 0) return;
        using var sh = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        sh.DefaultRequestHeaders.UserAgent.ParseAdd("RAWGame/1.0");
        int done = 0, fails = 0, n = 0;
        foreach (var g in todo)
        {
            try
            {
                int app = g.SteamApp > 0 ? g.SteamApp : (await igdb.SteamAppIdAsync(g.Id)) ?? 0;
                if (app <= 0) { g.ModesSteamChecked = true; continue; }
                var j = System.Text.Json.Nodes.JsonNode.Parse(await sh.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={app}&filters=categories&l=french"));
                g.ModesSteamChecked = true;
                var cats = j?[app.ToString()]?["data"]?["categories"] as System.Text.Json.Nodes.JsonArray;
                if (cats != null)
                {
                    int bits = 0;
                    foreach (var c in cats)
                    {
                        int id = int.TryParse(c?["id"]?.ToString(), out var ci) ? ci : 0;
                        bits |= id switch
                        {
                            2 => 2,                 // un joueur
                            1 or 49 or 36 or 27 or 47 => 4,          // multijoueur, JcJ, en ligne, multiplateforme, LAN
                            9 or 38 or 39 or 48 => 4 | 8,          // coopération
                            24 or 37 => 4 | 16,          // écran partagé
                            20 => 4 | 32,          // massivement multijoueur
                            _ => 0,
                        };
                    }
                    if (bits != 0) { g.ModesBits = bits; done++; }
                }
                fails = 0;
            }
            catch { if (++fails >= 4) break; await Task.Delay(10000); }
            if (++n % 25 == 0) lib.Save();
            await Task.Delay(1600);
        }
        lib.Save();
        LogAdd($"Modes de jeu (Steam) : {done} jeu(x) renseigné(s) de plus.");
    }
    async Task BackfillModesAsync()
    {
        bool own = false;
        try
        {
            if (!igdb.HasIgdb || modesRunning) return;
            modesRunning = true; own = true;
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => !(g.ModesChecked && g.PlayersChecked) && g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-")).ToList();
            int done = 0, fails = 0;
            for (int i = 0; i < todo.Count; i += 100)
            {
                var batch = todo.Skip(i).Take(100).ToList();
                try
                {
                    var js = await igdb.ModesOfAsync(batch.Select(g => g.Id));
                    foreach (var g in batch)
                    {
                        g.ModesChecked = true; g.PlayersChecked = true;
                        if (js.TryGetValue(g.Id, out var md))
                        {
                            if (md.Bits != 0) { g.ModesBits = md.Bits; done++; }
                            if (md.Max > 0) g.PlayersMax = md.Max;
                        }
                    }
                    fails = 0; lib.Save();
                }
                catch { if (++fails >= 3) break; await Task.Delay(8000); i -= 100; }
                await Task.Delay(1000);
            }
            if (todo.Count > 0) LogAdd($"Modes de jeu : {done} jeu(x) renseigné(s) pour les filtres « à plusieurs » et « nombre de joueurs ».");
            await BackfillSteamModesAsync();
        }
        catch (Exception ex) { LogAdd("Modes de jeu : " + ex.Message); }
        finally { if (own) modesRunning = false; }
    }
}
