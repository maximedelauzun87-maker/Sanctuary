using System.IO;

namespace RAWGame;

/// <summary>Dernière façon de jouer choisie sur la fiche d'un jeu (ROM d'émulateur, recompilation, launcher…) : ce bouton passe en premier la fois suivante.</summary>
public partial class MainWindow
{
    static string LastLaunchFile => Path.Combine(Paths.Data, "dernier_lancement.json");
    Dictionary<string, string> lastLaunchMap;

    internal string LastLaunchKey(Game g)
    {
        try { lastLaunchMap ??= Json.Read<Dictionary<string, string>>(LastLaunchFile) ?? new Dictionary<string, string>(); return lastLaunchMap.TryGetValue(g.Id.ToString(), out var k) ? k : null; }
        catch { return null; }
    }

    internal void SetLastLaunch(Game g, string key)
    {
        try
        {
            lastLaunchMap ??= Json.Read<Dictionary<string, string>>(LastLaunchFile) ?? new Dictionary<string, string>();
            if (lastLaunchMap.TryGetValue(g.Id.ToString(), out var k) && k == key) return;
            lastLaunchMap[g.Id.ToString()] = key; Json.Write(LastLaunchFile, lastLaunchMap);
        }
        catch { }
    }
}
