using System.Text.Json.Serialization;

namespace RAWGame;

/// <summary>Métadonnées modifiées à la main (nom, date, genres, plateformes, image, description) : gardées dans meta_overrides.json et réappliquées à chaque lecture de IGDB.</summary>
public class MetaEdit
{
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("released")] public string Released { get; set; }
    [JsonPropertyName("genres")] public List<string> Genres { get; set; }
    [JsonPropertyName("platforms")] public List<string> Platforms { get; set; }
    [JsonPropertyName("image")] public string Image { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; }
    [JsonPropertyName("target")] public string Target { get; set; }            // cible du jeu sur ce PC : .exe ou lien (steam://…, uplay://…)
}

public static class MetaOverrides
{
    static string FilePath => System.IO.Path.Combine(Paths.Data, "meta_overrides.json");
    static Dictionary<string, MetaEdit> data;
    static readonly object gate = new();

    static Dictionary<string, MetaEdit> Data()
    {
        lock (gate) return data ??= Json.Read<Dictionary<string, MetaEdit>>(FilePath) ?? new Dictionary<string, MetaEdit>();
    }

    public static MetaEdit Get(int id) { lock (gate) return Data().TryGetValue(id.ToString(), out var m) ? m : null; }

    public static void Set(int id, MetaEdit m)
    {
        lock (gate)
        {
            if (m == null) Data().Remove(id.ToString()); else Data()[id.ToString()] = m;
            Json.Write(FilePath, Data());
        }
    }

    /// <summary>Efface les descriptions remplies automatiquement (entrées sans nom modifié) : elles sont relues sur IGDB. Les descriptions écrites à la main (fenêtre Éditer) sont gardées.</summary>
    public static int ClearAutoDescriptions()
    {
        int n = 0;
        lock (gate)
        {
            var d = Data();
            foreach (var k in d.Keys.ToList())
            {
                var m = d[k];
                if (m.Name != null || m.Description == null) continue;
                m.Description = null; n++;
                if (m.Released == null && m.Genres == null && m.Platforms == null && string.IsNullOrEmpty(m.Image) && string.IsNullOrEmpty(m.Target)) d.Remove(k);
            }
            if (n > 0) Json.Write(FilePath, d);
        }
        return n;
    }

    /// <summary>Applique les modifications manuelles à un jeu (appelé à chaque lecture de IGDB).</summary>
    public static void Apply(Game g)
    {
        var m = Get(g.Id);
        if (m == null) return;
        if (!string.IsNullOrWhiteSpace(m.Name)) g.Name = m.Name;
        if (m.Released != null) g.Released = m.Released.Length == 0 ? null : m.Released;
        if (m.Genres != null) g.Genres = m.Genres.ToList();
        if (m.Platforms != null) g.Platforms = m.Platforms.ToList();
        if (!string.IsNullOrWhiteSpace(m.Image)) g.Image = m.Image;
    }
}
