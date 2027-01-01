using System.IO;

namespace RAWGame;

/// <summary>Choix faits à la main sur la fiche d'un jeu : console d'émulation ajoutée (add:) ou retirée (del:) pour un jeu. Le scan des ROM les respecte au lieu de les défaire.</summary>
public partial class MainWindow
{
    static string EmuManualFile => Path.Combine(Paths.Data, "emu_manuel.json");

    Dictionary<string, List<int>> emuManCache;

    Dictionary<string, List<int>> EmuManual()
    {
        if (emuManCache != null) return emuManCache;
        try { emuManCache = Json.Read<Dictionary<string, List<int>>>(EmuManualFile) ?? new Dictionary<string, List<int>>(); }
        catch { emuManCache = new Dictionary<string, List<int>>(); }
        return emuManCache;
    }

    /// <summary>Vrai si tu as décoché cette console pour ce jeu (la pastille de sa jaquette ne revient pas).</summary>
    bool EmuManualRemoved(string consoleKey, int id) => EmuManual().TryGetValue("del:" + consoleKey, out var l) && l.Contains(id);

    /// <summary>ROM liée à la main à cette fiche : la fiche est dans une collection d'émulation (ou cochée à la main) et une ROM de cette console a un titre qui commence pareil (« GoldenEye 007 » pour la fiche « GoldenEye 007: Reloaded »).</summary>
    internal EmuEntry ManualRom(Game g)
    {
        try
        {
            if (g == null || emuCache.Entries.Count == 0) return null;
            var gn = NormName(g.Name); if (gn.Length < 3) return null;
            var keys = new HashSet<string>();
            foreach (var c in colStore.Collections) if (IsEmuName(c.Name) && c.Games.Any(x => x.Id == g.Id)) keys.Add(EmuColKey(c.Name));
            foreach (var kv in EmuManual()) if (kv.Key.StartsWith("add:") && kv.Value.Contains(g.Id)) keys.Add(kv.Key.Substring(4));
            foreach (var k in keys)
            {
                if (EmuManualRemoved(k, g.Id)) continue;
                var hit = emuCache.Entries.FirstOrDefault(x => x.Console == k && EmuEnabled.Contains(x.Console) && (x.Game == null || x.Game.Id == g.Id)
                    && NormName(x.Title).Length >= 3 && (gn.StartsWith(NormName(x.Title)) || NormName(x.Title).StartsWith(gn)));
                if (hit != null) return hit;
            }
        }
        catch { }
        return null;
    }

    bool ManualRomTaken(EmuEntry e)
    {
        try
        {
            foreach (var c in colStore.Collections.Where(k => IsEmuName(k.Name) && EmuColKey(k.Name) == e.Console))
                foreach (var cg in c.Games) { var mr = ManualRom(cg); if (mr != null && ReferenceEquals(mr, e)) return true; }
        }
        catch { }
        return false;
    }

    /// <summary>Tu as décoché « Recompilation » pour ce jeu : le rangement automatique des dossiers de recompilation ne l'y remet plus.</summary>
    internal bool RecompRemoved(int id) => EmuManual().TryGetValue("del:recomp", out var l) && l.Contains(id);

    internal void RecompManualSet(Game g, bool add)
    {
        try
        {
            var m = EmuManual();
            if (!m.TryGetValue("del:recomp", out var d)) m["del:recomp"] = d = new List<int>();
            if (add) d.Remove(g.Id); else if (!d.Contains(g.Id)) d.Add(g.Id);
            Json.Write(EmuManualFile, m); emuManCache = m; recompIdsCache = null;
        }
        catch (Exception ex) { LogAdd("Recompilation (choix manuel) : " + ex.Message); }
    }

    internal void EmuManualSet(CollectionData c, Game g, bool add)
    {
        try
        {
            var k = EmuColKey(c.Name); var m = EmuManual();
            List<int> L(string key) { if (!m.TryGetValue(key, out var l)) m[key] = l = new List<int>(); return l; }
            var a = L("add:" + k); var d = L("del:" + k);
            if (add) { d.Remove(g.Id); if (!a.Contains(g.Id)) a.Add(g.Id); }
            else { a.Remove(g.Id); if (!d.Contains(g.Id)) d.Add(g.Id); }
            Json.Write(EmuManualFile, m); emuManCache = m;
        }
        catch (Exception ex) { LogAdd("Émulation (choix manuel) : " + ex.Message); }
    }
}
