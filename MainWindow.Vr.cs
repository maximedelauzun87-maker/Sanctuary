namespace RAWGame;

public partial class MainWindow
{
    bool vrRunning;

    /// <summary>Jeux de réalité virtuelle : une requête IGDB pour 100 jeux, en tâche de fond. Les jeux VR sont repérés (filtre « Réalité virtuelle » de la bibliothèque) et rangés dans la collection « Jeux VR ».</summary>
    async Task BackfillVrAsync()
    {
        try
        {
            if (!igdb.HasIgdb || vrRunning) return;
            vrRunning = true;
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => (!g.VrChecked || !g.VrOnlyChecked) && g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-")).ToList();
            if (todo.Count == 0) return;
            var found = new List<Game>(); int fails = 0;
            for (int i = 0; i < todo.Count; i += 100)
            {
                var batch = todo.Skip(i).Take(100).ToList();
                try
                {
                    var js = await igdb.VrOfAsync(batch.Select(g => g.Id));
                    foreach (var g in batch)
                    {
                        if (!js.TryGetValue(g.Id, out var r)) continue;          // pas trouvé chez IGDB : on réessaiera
                        bool was = g.VrChecked && g.Vr;
                        g.VrChecked = true; g.VrOnlyChecked = true; g.Vr = r.Vr; g.VrOnly = r.Only; if (r.Vr && !was) found.Add(g);
                    }
                    fails = 0; lib.Save();
                }
                catch { if (++fails >= 3) break; await Task.Delay(8000); i -= 100; }
                await Task.Delay(1000);
            }
            if (found.Count > 0)
            {
                var col = NewCollection("Jeux VR");          // seuls les jeux nouvellement repérés sont ajoutés : un jeu retiré à la main de la collection n'y revient pas
                if (col != null) { BulkAddToCollection(col, found); BuildColList(); RefreshLibrary(); }
                LogAdd($"Réalité virtuelle : {found.Count} jeu(x) repéré(s) et rangé(s) dans la collection « Jeux VR » : " + string.Join(", ", found.Select(g => g.Name).Take(60)));
            }
        }
        catch (Exception ex) { LogAdd("Réalité virtuelle : " + ex.Message); }
        finally { vrRunning = false; }
    }
}
