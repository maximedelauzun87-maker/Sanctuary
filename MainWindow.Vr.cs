namespace RAWGame;

public partial class MainWindow
{
    bool vrRunning;

    /// <summary>Jeux VR de Steam : la fiche du magasin dit « VR Only » (uniquement VR) ou « VR Supported » (jouable aussi sans casque). Plus fiable qu'IGDB (Half-Life: Alyx y est aussi listé sur PC).</summary>
    async Task BackfillVrSteamAsync()
    {
        try
        {
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => g.Vr && !g.VrSteamChecked && (g.SteamApp > 0 || g.SteamLaunchId > 0)).OrderByDescending(g => g.SteamLaunchId > 0).ToList();
            int fails = 0, changed = 0, noCats = 0;
            foreach (var g in todo)
            {
                int app = g.SteamLaunchId > 0 ? g.SteamLaunchId : g.SteamApp;
                try
                {
                    var txt = await igdb.Http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={app}&filters=categories&l=english");
                    var cats = System.Text.Json.Nodes.JsonNode.Parse(txt)?[app.ToString()]?["data"]?["categories"] as System.Text.Json.Nodes.JsonArray;
                    if (cats == null && ++noCats <= 5) LogAdd($"Réalité virtuelle : fiche Steam de « {g.Name} » (app {app}) sans catégories.");
                    if (cats != null)
                    {
                        var ds = cats.Select(c => c?["description"]?.ToString() ?? "").ToList();
                        bool only = ds.Any(d => d.Contains("VR Only", StringComparison.OrdinalIgnoreCase));
                        bool sup = ds.Any(d => d.Contains("VR Support", StringComparison.OrdinalIgnoreCase));
                        if (only && !g.VrOnly) { g.VrOnly = true; changed++; }
                        else if (!only && sup && g.VrOnly) { g.VrOnly = false; changed++; }
                    }
                    g.VrSteamChecked = true; fails = 0;
                }
                catch { if (++fails >= 4) break; }
                await Task.Delay(1500);
            }
            if (todo.Count > 0) lib.Save();
            if (todo.Count > 0) LogAdd($"Réalité virtuelle : {todo.Count} jeu(x) VR vérifié(s) sur Steam, {changed} corrigé(s) (uniquement VR ou non)."); if (changed > 0) RefreshInstalled();
        }
        catch (Exception ex) { LogAdd("Réalité virtuelle (Steam) : " + ex.Message); }
    }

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
                        g.VrChecked = true; g.VrOnlyChecked = true; g.Vr = r.Vr; g.VrOnly = g.VrSteamChecked ? g.VrOnly : r.Only; if (r.Vr && !was) found.Add(g);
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
