using System.Text.Json;

namespace RAWGame;

/// <summary>Jeux émulés : si ta ROM n'est pas une version reconnue par RetroAchievements (autre région), ses succès ne sont pas affichés.</summary>
public partial class MainWindow
{
    readonly Dictionary<string, bool> raRegionOk = new();          // « console|jeu|région » -> version reconnue ?
    readonly Dictionary<string, DateTime> raRegionTried = new();
    bool raRegionLoaded;
    string RaRegionFile => System.IO.Path.Combine(Paths.Data, "ra_region.json");

    void RaRegionLoad()
    {
        if (raRegionLoaded) return; raRegionLoaded = true;
        try
        {
            if (!System.IO.File.Exists(RaRegionFile)) return;
            var d = JsonSerializer.Deserialize<Dictionary<string, bool>>(System.IO.File.ReadAllText(RaRegionFile));
            if (d != null) lock (raRegionOk) foreach (var kv in d) raRegionOk[kv.Key] = kv.Value;
        }
        catch { }
    }

    void RaRegionSave()
    {
        try { string json; lock (raRegionOk) json = JsonSerializer.Serialize(raRegionOk); System.IO.File.WriteAllText(RaRegionFile, json); } catch { }
    }

    static string RaRegionKey(EmuEntry ee, string region) => ee.Console + "|" + NormName(Emulators.CleanName(ee.Title ?? "")) + "|" + region;

    /// <summary>Retient si la version du fichier est reconnue (appelé aussi par le bouton « Vérifier la région » des Paramètres).</summary>
    internal void RaRegionStore(EmuEntry ee, bool recognized)
    {
        try
        {
            var reg = RaFileRegion(ee); if (reg == null) return;
            RaRegionLoad();
            lock (raRegionOk) raRegionOk[RaRegionKey(ee, reg)] = recognized;
            RaRegionSave();
        }
        catch { }
    }

    /// <summary>Faux si on sait que ta version du jeu n'est pas reconnue par RetroAchievements : on n'affiche alors pas de succès. Premier passage : on affiche, et la vérification se fait en arrière-plan (une fois par jeu).</summary>
    bool RaVersionAllowed(EmuEntry ee, AchGame ra)
    {
        try
        {
            var reg = RaFileRegion(ee); if (reg == null) return true;          // région du fichier inconnue : rien n'est masqué
            RaRegionLoad();
            var key = RaRegionKey(ee, reg);
            lock (raRegionOk) { if (raRegionOk.TryGetValue(key, out var ok)) return ok; }
            lock (raRegionTried)
            {
                if (raRegionTried.TryGetValue(key, out var at) && (DateTime.Now - at).TotalMinutes < 30) return true;
                raRegionTried[key] = DateTime.Now;
            }
            _ = RaRegionCheckAsync(key, ee, ra, reg);
        }
        catch { }
        return true;
    }

    async Task RaRegionCheckAsync(string key, EmuEntry ee, AchGame ra, string mine)
    {
        try
        {
            var res = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", Name = ra.Name, Detail = ra.Detail });
            if (res.Id == 0 || res.Names.Count == 0) return;
            var set = RaRegionsIn(res.Names);
            bool ok = set.Count == 0 || set.Contains(mine);
            lock (raRegionOk) raRegionOk[key] = ok;
            RaRegionSave();
            if (!ok) LogAdd($"RetroAchievements : « {ra.Name} » ({mine}) n'est pas une version reconnue (reconnues : {string.Join(", ", set)}) — succès masqués");
        }
        catch { }
    }
}
