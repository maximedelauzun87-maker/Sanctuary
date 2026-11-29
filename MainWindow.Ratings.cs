namespace RAWGame;

/// <summary>Complète automatiquement la note (IGDB : joueurs + presse) de tous les jeux de la bibliothèque et des collections qui n'en ont pas.</summary>
public partial class MainWindow
{
    internal async Task FillRatingsAsync()
    {
        try
        {
            if (!igdb.HasIgdb) return;
            var triedFile = System.IO.Path.Combine(Paths.Data, "ratings_tried_v2.json");
            var tried = Json.Read<List<int>>(triedFile) ?? new List<int>();
            var triedSet = tried.ToHashSet();
            var all = new List<Game>();
            lock (lib.Lock) all.AddRange(lib.Games.Values);
            foreach (var c in colStore.Collections) all.AddRange(c.Games);
            var todo = all.Where(g => g.Rating.GetValueOrDefault() <= 0 && !triedSet.Contains(g.Id)).Select(g => g.Id).Distinct().ToList();
            if (todo.Count == 0) return;
            LogAdd($"Notes : recherche pour {todo.Count} jeu(x) sur IGDB…");
            var found = new Dictionary<int, double>();
            for (int i = 0; i < todo.Count; i += 200)
            {
                var part = todo.Skip(i).Take(200).ToList();
                try { foreach (var kv in await igdb.RatingsAsync(part)) found[kv.Key] = kv.Value; tried.AddRange(part); }
                catch (Exception ex) { LogAdd("Notes : " + ex.Message); break; }
            }
            if (found.Count > 0)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    foreach (var g in all) if (g.Rating.GetValueOrDefault() <= 0 && found.TryGetValue(g.Id, out var r)) g.Rating = r;
                    lib.Save(); colStore.Save(); RefreshLibrary();
                });
            }
            Json.Write(triedFile, tried.Distinct().ToList());
            LogAdd($"Notes : {found.Count} jeu(x) notés.");
        }
        catch (Exception ex) { LogAdd("Notes : " + ex.Message); }
    }
}
