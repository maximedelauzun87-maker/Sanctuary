using System.IO;

namespace RAWGame;

/// <summary>Temps de jeu Xbox : statistique « MinutesPlayed » lue chez Xbox avec ta clé OpenXBL (Paramètres), gardée sur ce PC.</summary>
public partial class MainWindow
{
    static string XboxPlayFile => Path.Combine(Paths.Data, "xbox_playtime.json");
    Dictionary<string, double> xboxPlay; readonly HashSet<string> xboxPlayTried = new(); bool xboxPlayBusy;

    double XboxMinutes(Game g)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.XblKey)) return 0;
            xboxPlay ??= Json.Read<Dictionary<string, double>>(XboxPlayFile) ?? new Dictionary<string, double>();
            var k = NormName(g.Name);
            if (xboxPlay.TryGetValue(k, out var m)) return m;
            if (xboxPlayBusy || !xboxPlayTried.Add(k)) return 0;          // une seule vérification par jeu et par session
            bool isXbox = InXboxPc(g) || StoresOf(g).Any(s => s.Contains("xbox", StringComparison.OrdinalIgnoreCase));
            if (isXbox) _ = XboxPlayFetchAsync(g, k);
            return 0;
        }
        catch { return 0; }
    }

    async Task XboxPlayFetchAsync(Game g, string key)
    {
        xboxPlayBusy = true;
        try
        {
            var mins = await Sources.XboxMinutesAsync(g.Name);
            if (mins > 0) { xboxPlay[key] = mins; Json.Write(XboxPlayFile, xboxPlay); _ = Dispatcher.BeginInvoke(new Action(() => { try { RefreshLibrary(); } catch { } })); }
        }
        catch (Exception ex) { LogAdd("Xbox (temps de jeu) : " + ex.Message); }
        finally { xboxPlayBusy = false; }
    }
}
