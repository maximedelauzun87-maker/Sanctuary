using System.IO;

namespace RAWGame;

/// <summary>Dernières parties sur console Xbox : dates lues chez Xbox (OpenXBL), gardées sur ce PC, pour « Joués récemment » de l'accueil.</summary>
public partial class MainWindow
{
    static string XboxLastFile => Path.Combine(Paths.Data, "xbox_derniere_partie.json");
    Dictionary<string, double> xboxLastMap; DateTime xboxLastMapAt = DateTime.MinValue; bool xboxLastMapBusy;

    Dictionary<string, double> XboxLastDates()
    {
        xboxLastMap ??= Json.Read<Dictionary<string, double>>(XboxLastFile) ?? new Dictionary<string, double>();
        return xboxLastMap;
    }

    /// <summary>Relit les dates chez Xbox au plus toutes les 30 minutes ; si elles ont changé, l'accueil est redessiné.</summary>
    async Task RefreshXboxLastAsync()
    {
        if (xboxLastMapBusy || string.IsNullOrWhiteSpace(cfg.XblKey) || (DateTime.Now - xboxLastMapAt).TotalMinutes < 30) return;
        xboxLastMapBusy = true;
        try
        {
            var map = await Sources.XboxLastPlayedAsync();
            xboxLastMapAt = DateTime.Now;
            if (map.Count == 0) return;
            var oldMap = XboxLastDates();
            bool changed = map.Count != oldMap.Count || map.Any(kv => !oldMap.TryGetValue(kv.Key, out var o2) || Math.Abs(o2 - kv.Value) > 1);
            xboxLastMap = map; Json.Write(XboxLastFile, map);
            if (changed) _ = Dispatcher.BeginInvoke(new Action(() => { try { if (page == "home") OpenHomePage(); } catch { } }));
        }
        catch (Exception ex) { LogAdd("Xbox (dernières parties) : " + ex.Message); }
        finally { xboxLastMapBusy = false; }
    }
}
