using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Jeux de console Xbox en double (même jeu écrit de deux façons, ou même jaquette) : on garde l'entrée la plus complète (fiche IGDB, statut, note, temps de jeu) et on retire les autres de la bibliothèque et des collections.</summary>
    void DedupXboxConsole()
    {
        static string Key(string n) => NormName(Regex.Replace(n ?? "", @"\s*[\(\[][^\)\]]*(xbox|windows|pc|edition|édition)[^\)\]]*[\)\]]|\s*[-:–]\s*(xbox (one|series[^ ]*)( x\|s| x/s)?|windows)\s*$", "", RegexOptions.IgnoreCase));
        bool IsXb(Game g) => (g.Platforms ?? new()).Count > 0 && (g.Platforms ?? new()).All(p => PlatformIcons.KeyOf(p ?? "") == "xbox");
        int Score(Game g) => (g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-") ? 4 : 0) + (g.Status != "owned" ? 3 : 0) + (g.MyRating > 0 ? 2 : 0) + (PlayMinutesTotal(g) >= 1 ? 2 : 0) + ((g.Genres?.Count ?? 0) > 0 ? 1 : 0);
        var removed = new List<Game>();
        lock (lib.Lock)
        {
            var xb = lib.Games.Values.Where(IsXb).ToList();
            var parent = new Dictionary<Game, Game>();
            Game Find(Game g) { while (parent.TryGetValue(g, out var p) && p != g) g = p; return g; }
            void Union(Game a, Game b) { var ra = Find(a); var rb = Find(b); if (ra != rb) parent[rb] = ra; }
            foreach (var g in xb) parent[g] = g;
            foreach (var grp in xb.GroupBy(g => Key(g.Name)).Where(x => x.Key.Length >= 3 && x.Count() > 1)) { var f = grp.First(); foreach (var o in grp.Skip(1)) Union(f, o); }
            foreach (var grp in xb.Where(g => !string.IsNullOrWhiteSpace(g.Image)).GroupBy(g => g.Image).Where(x => x.Count() > 1))
            {
                // même jaquette ET titres voisins seulement : une image par défaut partagée ne doit pas fusionner deux jeux différents (c'est ce qui faisait disparaître des jeux récents sans jaquette propre)
                var f = grp.First(); var kf = Key(f.Name);
                foreach (var o in grp.Skip(1)) { var ko = Key(o.Name); if (kf.Length >= 5 && ko.Length >= 5 && (kf.Contains(ko) || ko.Contains(kf))) Union(f, o); }
            }
            foreach (var grp in xb.GroupBy(Find).Where(x => x.Count() > 1))
            {
                var keep = grp.OrderByDescending(Score).ThenBy(g => g.Name.Length).First();
                foreach (var o in grp.Where(g => g != keep))
                {
                    keep.Platforms ??= new List<string>();
                    foreach (var p in o.Platforms ?? new()) if (!keep.Platforms.Contains(p)) keep.Platforms.Add(p);
                    lib.Games.Remove(o.Id.ToString()); removed.Add(o);
                }
            }
        }
        if (removed.Count == 0) return;
        lib.Save();
        var ids = removed.Select(g => g.Id).ToHashSet();
        foreach (var c in colStore.Collections) c.Games.RemoveAll(x => ids.Contains(x.Id) && !lib.Games.ContainsKey(x.Id.ToString()));
        colStore.Save(); BuildColList();
        LogAdd("Xbox : " + removed.Count + " doublon(s) retiré(s) : " + string.Join(", ", removed.Select(g => g.Name).Take(15)));
    }
}
