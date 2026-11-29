using System.IO;

namespace RAWGame;

/// <summary>Dossiers de données. Les données de l'ancienne version « MesJeux » sont reprises au premier lancement.</summary>
public static class Paths
{
    static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static readonly string Data =
        Environment.GetEnvironmentVariable("RAWGAME_DATA")
        ?? System.IO.Path.Combine(AppData, "Sanctuary");

    public static readonly string Cache = System.IO.Path.Combine(Data, "jaquettes");
    public static readonly string CfgFile = System.IO.Path.Combine(Data, "config.json");
    public static readonly string LibFile = System.IO.Path.Combine(Data, "bibliotheque.json");

    static Paths()
    {
        try { Migrate(); } catch { }
        Directory.CreateDirectory(Cache);
    }

    static void Migrate()
    {
        if (Environment.GetEnvironmentVariable("RAWGAME_DATA") != null) return;
        if (Directory.Exists(Data)) return;
        // l'ancien dossier « RAWGame » devient « Sanctuary » (déplacé tel quel, ou copié s'il est verrouillé) ; plus ancien encore : « MesJeux »
        var rawgame = System.IO.Path.Combine(AppData, "RAWGame");
        if (Directory.Exists(rawgame))
        {
            try { Directory.Move(rawgame, Data); return; }
            catch { CopyDir(rawgame, Data); return; }
        }
        var old = System.IO.Path.Combine(AppData, "MesJeux");
        if (Directory.Exists(old)) CopyDir(old, Data);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
            File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from))
            CopyDir(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
    }
}
