using System.IO;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>Jeux Epic Games installés sur ce PC : lecture des manifestes du launcher Epic (ProgramData\Epic\EpicGamesLauncher\Data\Manifests).</summary>
public static class EpicLocal
{
    /// <summary>Nom du jeu → adresse de lancement (com.epicgames.launcher://…).</summary>
    public static Dictionary<string, string> Installed(Action<string> log = null)
    {
        var res = new Dictionary<string, string>();
        try
        {
            // jeux installés par Legendary : ~\.config\legendary\installed.json (nom → lancement par Legendary)
            try
            {
                var lf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "legendary", "installed.json");
                if (File.Exists(lf) && JsonNode.Parse(File.ReadAllText(lf)) is JsonObject lo)
                    foreach (var kv in lo)
                    {
                        var title = kv.Value?["title"]?.ToString(); var loc = kv.Value?["install_path"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(title) && (string.IsNullOrEmpty(loc) || Directory.Exists(loc))) res[title] = "legendary://launch/" + kv.Key;
                    }
            }
            catch { }
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) { log?.Invoke("Epic : launcher non trouvé (aucun manifeste)"); return res; }
            foreach (var f in Directory.GetFiles(dir, "*.item"))
            {
                try
                {
                    var j = JsonNode.Parse(File.ReadAllText(f));
                    var name = j?["DisplayName"]?.ToString();
                    var app = j?["AppName"]?.ToString();
                    var ns = j?["CatalogNamespace"]?.ToString();
                    var item = j?["CatalogItemId"]?.ToString();
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(app) || string.IsNullOrWhiteSpace(ns) || string.IsNullOrWhiteSpace(item)) continue;
                    var loc = j?["InstallLocation"]?.ToString();
                    if (!string.IsNullOrEmpty(loc) && !Directory.Exists(loc)) continue;           // désinstallé
                    res[name] = $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true";
                }
                catch { }
            }
            log?.Invoke($"Epic : {res.Count} jeu(x) installé(s)");
        }
        catch (Exception ex) { log?.Invoke("Epic (jeux installés) : " + ex.Message); }
        return res;
    }
}
