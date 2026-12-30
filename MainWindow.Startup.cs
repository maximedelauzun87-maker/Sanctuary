using System.IO;

namespace RAWGame;

public partial class MainWindow
{
    static readonly object startupLock = new();
    static string StartupFile => Path.Combine(Paths.Data, "demarrage_lectures.txt");

    /// <summary>Vrai si cette lecture lourde (scan des ROM, comptes des boutiques) n'a pas été faite depuis plus de « hours » heures ; l'heure est alors notée. Évite de tout relire à chaque démarrage.</summary>
    static bool StartupDue(string key, double hours)
    {
        try
        {
            lock (startupLock)
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var map = new Dictionary<string, long>();
                if (File.Exists(StartupFile))
                    foreach (var l in File.ReadAllLines(StartupFile))
                    {
                        var i = l.IndexOf('=');
                        if (i > 0 && long.TryParse(l.Substring(i + 1), out var t)) map[l.Substring(0, i)] = t;
                    }
                if (map.TryGetValue(key, out var last) && now - last < hours * 3600 && now >= last) return false;
                map[key] = now;
                File.WriteAllLines(StartupFile, map.Select(kv => kv.Key + "=" + kv.Value));
                return true;
            }
        }
        catch { return true; }
    }
}
