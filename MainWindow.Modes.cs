namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Modes de jeu (solo, multijoueur, coop…) des jeux de la bibliothèque : une requête IGDB pour 100 jeux, en tâche de fond, une seule fois par jeu. Sert au filtre « jouable à plusieurs ».</summary>
    bool modesRunning;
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
        }
        catch (Exception ex) { LogAdd("Modes de jeu : " + ex.Message); }
        finally { if (own) modesRunning = false; }
    }
}
