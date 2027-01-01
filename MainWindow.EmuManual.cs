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
