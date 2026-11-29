using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Retire les doublons de la bibliothèque (même nom, identifiants différents) : on garde la meilleure fiche (identifiant IGDB, jaquette, Steam…), on fusionne ses données et on remplace le doublon dans les collections.</summary>
    internal int DedupeLibrary()
    {
        int removed = 0;
        try
        {
            var remap = new Dictionary<int, Game>();       // id supprimé -> jeu gardé
            lock (lib.Lock)
            {
                foreach (var grp in lib.Games.Values.Where(g => !string.IsNullOrWhiteSpace(g.Name)).GroupBy(g => NormName(g.Name)).Where(x => x.Key.Length > 0 && x.Count() > 1))
                {
                    var keep = grp.OrderByDescending(g => g.Id > 0 ? 1 : 0)
                                  .ThenByDescending(g => string.IsNullOrEmpty(g.Image) ? 0 : 1)
                                  .ThenByDescending(g => g.SteamApp > 0 ? 1 : 0)
                                  .ThenByDescending(g => MetaOverrides.Get(g.Id) != null ? 1 : 0)
                                  .ThenBy(g => g.Added).First();
                    foreach (var dup in grp.Where(g => g != keep).ToList())
                    {
                        if (keep.SteamApp == 0) keep.SteamApp = dup.SteamApp;
                        if (string.IsNullOrEmpty(keep.Image)) keep.Image = dup.Image;
                        if (string.IsNullOrEmpty(keep.Released)) keep.Released = dup.Released;
                        if (keep.MyRating == 0) keep.MyRating = dup.MyRating;
                        if (keep.Rating == null) keep.Rating = dup.Rating;
                        if (keep.Genres.Count == 0) keep.Genres = dup.Genres.ToList();
                        foreach (var p in dup.Platforms) if (!keep.Platforms.Contains(p)) keep.Platforms.Add(p);
                        if (!dup.Hidden) keep.Hidden = false;
                        if (string.IsNullOrEmpty(keep.Status)) keep.Status = dup.Status;
                        // modifications manuelles du doublon : reprises si le jeu gardé n'en a pas
                        var dm = MetaOverrides.Get(dup.Id);
                        if (dm != null && MetaOverrides.Get(keep.Id) == null) MetaOverrides.Set(keep.Id, dm);
                        lib.Games.Remove(dup.Id.ToString());
                        if (!lib.Tombstones.Contains(dup.Id)) lib.Tombstones.Add(dup.Id);
                        remap[dup.Id] = keep; removed++;
                    }
                }
            }
            if (removed == 0) return 0;
            bool colChanged = false;
            foreach (var c in colStore.Collections)
            {
                for (int i = c.Games.Count - 1; i >= 0; i--)
                {
                    if (!remap.TryGetValue(c.Games[i].Id, out var keep)) continue;
                    colChanged = true;
                    if (c.Games.Any(x => x.Id == keep.Id)) c.Games.RemoveAt(i);
                    else c.Games[i] = keep.CloneForLibrary();
                }
                c.GamesCount = c.Games.Count;
            }
            // un même jeu présent deux fois dans une collection
            foreach (var c in colStore.Collections)
            {
                var seen = new HashSet<int>();
                if (c.Games.RemoveAll(x => !seen.Add(x.Id)) > 0) colChanged = true;
            }
            lib.Save();
            if (colChanged) colStore.Save();
            foreach (var id in remap.Keys)
                foreach (var suffix in new[] { "", ".land", ".lite", ".nopt" })
                    try { System.IO.File.Delete(System.IO.Path.Combine(Paths.Cache, $"{id}{suffix}.jpg")); } catch { }
            LogAdd($"Doublons : {removed} retiré{(removed > 1 ? "s" : "")}.");
            Dispatcher.Invoke(() => { try { BuildColList(); RefreshLibrary(); if (page == "home") OpenHomePage(); } catch { } });
        }
        catch (Exception ex) { LogAdd("Doublons : " + ex.Message); }
        return removed;
    }
}
