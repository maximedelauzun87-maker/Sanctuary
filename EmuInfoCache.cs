using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RAWGame;

/// <summary>Infos retrouvées chez IGDB pour les jeux d'émulation (date, genres, note, modes, joueurs), gardées entre deux lancements. Un jeu introuvable n'est redemandé qu'après 14 jours.</summary>
public static class EmuInfoCache
{
    public class Item
    {
        [JsonPropertyName("found")] public bool Found { get; set; }
        [JsonPropertyName("released")] public string Released { get; set; }
        [JsonPropertyName("genres")] public List<string> Genres { get; set; } = new();
        [JsonPropertyName("rating")] public double? Rating { get; set; }
        [JsonPropertyName("bits")] public int Bits { get; set; }
        [JsonPropertyName("max")] public int Max { get; set; }
        [JsonPropertyName("date")] public DateTime Date { get; set; }
    }

    static readonly object gate = new();
    static Dictionary<string, Item> data;
    static string FilePath => Path.Combine(Paths.Data, "emu_info.json");
    static string Key(string name) => MainWindow.NormName(System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\s*[\(\[][^\)\]]*[\)\]]", ""));

    static void Load()
    {
        if (data != null) return;
        try { data = JsonSerializer.Deserialize<Dictionary<string, Item>>(File.ReadAllText(FilePath)) ?? new(); } catch { data = new(); }
    }

    /// <summary>Entrée gardée pour ce jeu, ou null si inconnue (ou si l'échec date de plus de 14 jours).</summary>
    public static Item Get(string name)
    {
        lock (gate)
        {
            Load();
            if (!data.TryGetValue(Key(name), out var it)) return null;
            if (!it.Found && (DateTime.Now - it.Date).TotalDays > 14) return null;
            return it;
        }
    }

    public static void Set(string name, Item it)
    {
        lock (gate)
        {
            Load();
            it.Date = DateTime.Now; data[Key(name)] = it;
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(data)); } catch { }
        }
    }
}
