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
            if (!xboxPlayTried.Add(k)) return 0;          // une seule vérification par jeu et par session
            bool isXbox = InXboxPc(g) || StoresOf(g).Any(s => s.Contains("xbox", StringComparison.OrdinalIgnoreCase));
            if (isXbox) { lock (xboxPlayQueue) xboxPlayQueue.Enqueue((g.Name, k)); if (!xboxPlayBusy) _ = XboxPlayRunAsync(); }
            return 0;
        }
        catch { return 0; }
    }

    readonly Queue<(string Name, string Key)> xboxPlayQueue = new(); bool xboxPlayDirty;

    /// <summary>Lit les temps Xbox un par un, en arrière-plan, avec une pause entre deux jeux ; la bibliothèque n'est redessinée qu'une fois, à la fin (avant : un redessin complet par jeu, ce qui gelait l'interface).</summary>
    async Task XboxPlayRunAsync()
    {
        if (xboxPlayBusy) return;
        xboxPlayBusy = true;
        try
        {
            await Task.Delay(8000);          // laisse d'abord la page s'afficher
            while (true)
            {
                (string Name, string Key) it;
                lock (xboxPlayQueue) { if (xboxPlayQueue.Count == 0) break; it = xboxPlayQueue.Dequeue(); }
                try
                {
                    var mins = await Task.Run(() => Sources.XboxMinutesAsync(it.Name));
                    if (mins > 0) { xboxPlay[it.Key] = mins; xboxPlayDirty = true; }
                }
                catch (Exception ex) { LogAdd("Xbox (temps de jeu) : " + ex.Message); }
                await Task.Delay(8000);          // OpenXBL : 60 requêtes par 5 minutes pour tout Sanctuary
            }
            if (xboxPlayDirty)
            {
                xboxPlayDirty = false; Json.Write(XboxPlayFile, xboxPlay);
                _ = Dispatcher.BeginInvoke(new Action(() => { try { if (page == "bib") RefreshLibrary(); } catch { } }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        }
        finally { xboxPlayBusy = false; bool more; lock (xboxPlayQueue) more = xboxPlayQueue.Count > 0; if (more) _ = XboxPlayRunAsync(); }
    }
}
