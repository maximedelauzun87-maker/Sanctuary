namespace RAWGame;

/// <summary>Descriptions IGDB déjà lues : la fiche d'un jeu déjà ouvert affiche sa description immédiatement.</summary>
public static class DescCache
{
    public class Entry { public string Desc { get; set; } public string Dev { get; set; } public string Pub { get; set; } }
    static Dictionary<int, Entry> map;
    static readonly object gate = new();
    static DateTime lastSave = DateTime.MinValue;
    static string FilePath => System.IO.Path.Combine(Paths.Data, "desc_cache.json");

    static void Load()
    {
        if (map != null) return;
        try { map = Json.Read<Dictionary<int, Entry>>(FilePath) ?? new(); } catch { map = new(); }
    }

    public static Entry Get(int id) { lock (gate) { Load(); return map.TryGetValue(id, out var e) ? e : null; } }

    public static void Put(int id, string desc, string dev, string pub)
    {
        lock (gate)
        {
            Load();
            if (map.TryGetValue(id, out var o) && o.Desc == desc && o.Dev == dev && o.Pub == pub) return;
            map[id] = new Entry { Desc = desc, Dev = dev, Pub = pub };
            if ((DateTime.UtcNow - lastSave).TotalSeconds < 3) return;      // évite d'écrire le fichier à chaque fiche
            lastSave = DateTime.UtcNow;
            var snap = new Dictionary<int, Entry>(map);
            _ = Task.Run(() => { try { Json.Write(FilePath, snap); } catch { } });
        }
    }

    /// <summary>Écrit le cache (à la fermeture d'une fiche).</summary>
    public static void Flush() { Dictionary<int, Entry> snap; lock (gate) { if (map == null) return; snap = new Dictionary<int, Entry>(map); } _ = Task.Run(() => { try { Json.Write(FilePath, snap); } catch { } }); }
}
