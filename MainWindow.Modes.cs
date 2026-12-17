namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Modes de jeu (solo, multijoueur, coop…) des jeux de la bibliothèque : une requête IGDB pour 100 jeux, en tâche de fond, une seule fois par jeu. Sert au filtre « jouable à plusieurs ».</summary>
    async Task BackfillModesAsync()
    {
        try
        {
            if (!igdb.HasIgdb) return;
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => !g.ModesChecked && g.Id >= IgdbClient.IgdbBase).ToList();
            int done = 0, fails = 0;
            for (int i = 0; i < todo.Count; i += 100)
            {
                var batch = todo.Skip(i).Take(100).ToList();
                try
                {
                    var js = await igdb.ModesOfAsync(batch.Select(g => g.Id - IgdbClient.IgdbBase));
                    foreach (var g in batch)
                    {
                        g.ModesChecked = true;
                        if (js.TryGetValue(g.Id - IgdbClient.IgdbBase, out var bits) && bits != 0) { g.ModesBits = bits; done++; }
                    }
                    fails = 0; lib.Save();
                }
                catch { if (++fails >= 3) break; await Task.Delay(8000); i -= 100; }
                await Task.Delay(3000);
            }
            if (todo.Count > 0) LogAdd($"Modes de jeu : {done} jeu(x) renseigné(s) pour le filtre « à plusieurs ».");
        }
        catch (Exception ex) { LogAdd("Modes de jeu : " + ex.Message); }
    }
}
