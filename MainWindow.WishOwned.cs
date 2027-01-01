using System.IO;

namespace RAWGame;

/// <summary>Un jeu de la liste de souhaits que je possède désormais (importé d'une boutique, ou présent dans une collection de plateforme) passe en « Pas joué ».</summary>
public partial class MainWindow
{
    void WishlistOwnedSweep()
    {
        var moved = new List<string>();
        lock (lib.Lock)
        {
            var wish = lib.Games.Values.Where(g => g.Status == "toplay").ToList();
            if (wish.Count == 0) return;
            // noms des jeux possédés : autres fiches de la bibliothèque (hors liste de souhaits) et jeux des collections de plateformes (Steam, Epic, Xbox, PlayStation…)
            var ownedBy = new Dictionary<string, HashSet<int>>();
            void Own(string name, int id) { var k = NormName(name); if (k.Length < 3) return; if (!ownedBy.TryGetValue(k, out var set)) ownedBy[k] = set = new HashSet<int>(); set.Add(id); }
            foreach (var g in lib.Games.Values.Where(x => x.Status != "toplay" && !string.IsNullOrEmpty(x.Status))) Own(g.Name, g.Id);
            foreach (var c in colStore.Collections)
            {
                string key; try { key = PlatformIcons.KeyOf(c.Name ?? ""); } catch { key = ""; }
                if (string.IsNullOrEmpty(key)) continue;
                foreach (var x in c.Games) Own(x.Name, x.Id);
            }
            foreach (var g in wish)
            {
                var k = NormName(g.Name);
                bool hasRom = false; try { hasRom = EmuEntryOf(g) != null; } catch { }          // une ROM de ce jeu est sur le disque : il est possédé
                if (!hasRom && (!ownedBy.TryGetValue(k, out var ids) || !ids.Any(i => i != g.Id))) continue;
                g.Status = "owned";
                if (lib.Games.TryGetValue(g.Id.ToString(), out var e)) { e.Status = "owned"; e.Dirty = true; }
                moved.Add(g.Name);
            }
        }
        if (moved.Count == 0) return;
        try { lib.Save(); } catch { }
        LogAdd("Liste de souhaits : " + moved.Count + " jeu(x) maintenant possédé(s), passé(s) en « Pas joué » : " + string.Join(", ", moved.Take(10)) + (moved.Count > 10 ? "…" : ""));
    }
}
