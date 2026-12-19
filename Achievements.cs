using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Progression des succès/trophées d'un jeu (lu sur Exophase).</summary>
public class AchGame : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    BitmapSource _cover;
    /// <summary>Jaquette de la bibliothèque IGDB (Steam / SteamGridDB) quand le jeu y figure ; sinon l'image d'Exophase est utilisée.</summary>
    [JsonIgnore] public BitmapSource Cover { get => _cover; set { _cover = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover))); } }

    [JsonPropertyName("source")] public string Source { get; set; } = "";     // "exo" ou "rpcs3"
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("icon")] public string Icon { get; set; }
    [JsonPropertyName("earned")] public int Earned { get; set; }
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("platinum")] public bool Platinum { get; set; }
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    [JsonPropertyName("last")] public double Last { get; set; }              // dernière activité (secondes Unix)
    [JsonPropertyName("minutes")] public double Minutes { get; set; }         // temps de jeu fourni par Exophase (minutes)
    [JsonPropertyName("appid")] public int AppId { get; set; }                 // RetroAchievements : identifiant du jeu
    [JsonPropertyName("award")] public string Award { get; set; } = "";       // RetroAchievements : mastered, completed, beaten-hardcore…
    /// <summary>Adresses trouvées dans la fiche Exophase du jeu (utilisées pour lire la liste des succès un par un).</summary>
    [JsonPropertyName("links")] public Dictionary<string, string> Links { get; set; }

    [JsonIgnore] public double Percent => Total > 0 ? 100.0 * Earned / Total : 0;
    [JsonIgnore] public bool Complete => Total > 0 && Earned >= Total;
    [JsonIgnore] public string SourceLabel => Source == "rpcs3" ? "RPCS3" : Source == "exo+rpcs3" ? "Exophase + RPCS3" : "Exophase";
    [JsonIgnore] public string PercentText => $"{Math.Round(Percent)} %";
    [JsonIgnore] public string Badge => Platinum ? "💎 Platine"
        : Award == "mastered" ? "👑 Maîtrisé"
        : Award == "completed" ? "✅ Complété"
        : Award is "beaten-hardcore" or "beaten-softcore" ? "🏁 Fini"
        : Complete ? "⭐ 100 %" : "";
    [JsonIgnore] public bool IsRetro => (Detail ?? "").Contains("retro", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string Sub
    {
        get
        {
            var s = $"{Earned} / {Total} succès";
            if (!string.IsNullOrEmpty(Detail)) s += "  ·  " + Detail;
            if (Last > 0) s += "  ·  dernier : " + DateTimeOffset.FromUnixTimeSeconds((long)Last).LocalDateTime.ToString("dd/MM/yyyy");
            return s;
        }
    }
}

/// <summary>Copie locale de la progression (achievements.json) pour afficher la page sans réseau.</summary>
/// <summary>Un succès / trophée d'un jeu : titre, description, débloqué ou non.</summary>
public class AchItem
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("desc")] public string Desc { get; set; } = "";
    [JsonPropertyName("earned")] public bool? Earned { get; set; }      // null = l'état n'est pas indiqué par Exophase
    [JsonPropertyName("icon")] public string Icon { get; set; }
    [JsonPropertyName("points")] public int Points { get; set; }
    [JsonPropertyName("url")] public string Url { get; set; }           // page du succès sur Exophase
    [JsonPropertyName("rarity")] public double? Rarity { get; set; }    // % de joueurs ayant débloqué ce succès (Steam)
    [JsonPropertyName("lang")] public string Lang { get; set; }        // « fr » si le texte est déjà en français
    [JsonPropertyName("date")] public double Date { get; set; }        // date de déblocage (secondes Unix), 0 si inconnue
}

public class AchStore
{
    [JsonPropertyName("exo")] public List<AchGame> Exo { get; set; } = new();
    [JsonPropertyName("exo_summary")] public string ExoSummary { get; set; } = "";
    [JsonPropertyName("exo_updated")] public double ExoUpdated { get; set; }
    [JsonPropertyName("rpcs3")] public List<AchGame> Rpcs3 { get; set; } = new();
    [JsonPropertyName("rpcs3_updated")] public double Rpcs3Updated { get; set; }
    [JsonPropertyName("ra")] public List<AchGame> Ra { get; set; } = new();
    [JsonPropertyName("meta")] public List<AchGame> Meta { get; set; } = new();          // Meta Quest : lus sur meta-achievements.org
    [JsonPropertyName("meta_updated")] public double MetaUpdated { get; set; }
    [JsonPropertyName("retro_times")] public Dictionary<string, double> RetroTimes { get; set; } = new();      // temps de jeu (minutes) lus sur le profil Exophase Retro : titre -> minutes

    List<AchGame> combined;
    /// <summary>Tous les jeux, Exophase et RPCS3 combinés : un jeu PS3 présent dans les deux sources n'apparaît qu'une fois.</summary>
    [JsonIgnore] public IEnumerable<AchGame> AllGames { get { if (combined == null) Combine(); return combined; } }

    /// <summary>Titres des jeux de ma liste RPCS3 (clés normalisées) : leurs succès ne viennent jamais d'Exophase.</summary>
    public static HashSet<string> Ps3Library { get; set; } = new();
    public static string KeyOf(string s) => Key(s);
    static string Key(string s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^\p{L}\p{N}]+", "");
    static bool IsPlaystation(AchGame g) =>
        new[] { "ps3", "psn", "playstation" }.Any(k => (g.Detail ?? "").Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Fusionne les trophées RPCS3 avec l'entrée Exophase PlayStation du même jeu (meilleure progression, dernière activité la plus récente).</summary>
    public void Combine()
    {
        Rpcs3.RemoveAll(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name ?? "", @"shadow\s+of\s+the\s+colossus", System.Text.RegularExpressions.RegexOptions.IgnoreCase));      // jeu ignoré
        var list = new List<AchGame>();
        var used = new HashSet<AchGame>();
        foreach (var e in Exo)
        {
            if (IsPlaystation(e) && Ps3Library.Contains(Key(e.Name)) && !Rpcs3.Any(x => Key(x.Name) == Key(e.Name))) continue;      // jeu RPCS3 : pas d'Exophase
            var r = IsPlaystation(e) ? Rpcs3.FirstOrDefault(x => !used.Contains(x) && Key(x.Name) == Key(e.Name)) : null;
            if (r == null) { list.Add(e); continue; }
            // jeu présent dans RPCS3 : seuls les trophées lus par RPCS3 comptent (Exophase est ignoré pour ce jeu)
            used.Add(r);
            if (string.IsNullOrEmpty(r.Icon)) r.Icon = e.Icon;
            list.Add(r);
        }
        list.AddRange(Rpcs3.Where(x => !used.Contains(x)));
        // RetroAchievements : on garde les jeux lus directement via l'API et on retire le doublon Exophase du même jeu
        var raList = Ra ?? new();
        // même jeu (même nom et même nombre de succès) déjà fourni par Exophase : on ne garde que la version RetroAchievements
        list.RemoveAll(x => raList.Any(r => Key(r.Name) == Key(x.Name) && r.Total == x.Total && !IsPlaystation(x)));
        list.AddRange(Ra ?? new());
        list.AddRange(Meta ?? new());
        combined = list;
    }

    static string FilePath => System.IO.Path.Combine(Paths.Data, "achievements.json");

    public static AchStore Load()
    {
        var s = Json.Read<AchStore>(FilePath) ?? new AchStore();
        s.Exo ??= new(); s.Rpcs3 ??= new(); s.Ra ??= new(); s.Meta ??= new(); s.Combine();
        return s;
    }

    public void Save() => Json.Write(FilePath, this);
}
