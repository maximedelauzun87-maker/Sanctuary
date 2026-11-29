using System.Text.Json.Serialization;

namespace RAWGame;

/// <summary>Une collection du compte IGDB, avec les jeux qu'elle contient (copie locale).</summary>
public class CollectionData
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("games_count")] public int GamesCount { get; set; }
    [JsonPropertyName("games")] public List<Game> Games { get; set; } = new();

    /// <summary>Nom affiché dans Sanctuary (« Xbox Series X » devient « XBOX SERIES »).</summary>
    [JsonIgnore]
    public string Shown => MainWindow.EmuChipName(System.Text.RegularExpressions.Regex.Replace(Name ?? "", @"xbox\s+series\s+x\b", "XBOX SERIES", System.Text.RegularExpressions.RegexOptions.IgnoreCase));          // PS1 → DuckStation, PS2 → PCSX2
}

/// <summary>Les collections importées depuis IGDB, enregistrées dans collections.json.</summary>
public class CollectionStore
{
    [JsonPropertyName("updated")] public double Updated { get; set; }
    [JsonPropertyName("collections")] public List<CollectionData> Collections { get; set; } = new();

    static string FilePath => System.IO.Path.Combine(Paths.Data, "collections.json");

    public static CollectionStore Load()
    {
        var s = Json.Read<CollectionStore>(FilePath) ?? new CollectionStore();
        s.Collections ??= new();
        foreach (var c in s.Collections)
        {
            c.Games ??= new();
            foreach (var g in c.Games)
            {
                g.Genres ??= new();
                g.Platforms ??= new();
            }
        }
        return s;
    }

    public void Save() => Json.Write(FilePath, this);
}
