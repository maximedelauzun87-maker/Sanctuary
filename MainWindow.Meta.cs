using System.Threading;

namespace RAWGame;

/// <summary>Complète automatiquement, en arrière-plan, les métadonnées des jeux locaux (sans fiche IGDB) via Steam, Wikipédia et IGDB.</summary>
public partial class MainWindow
{
    bool metaBusy;

    internal async Task AutoMetaAsync(int maxGames = 200)
    {
        if (metaBusy) return;
        metaBusy = true;
        try
        {
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => g.Id < 0 && (string.IsNullOrEmpty(g.Released) || g.Genres.Count == 0 || MetaOverrides.Get(g.Id)?.Description == null)).Take(maxGames).ToList();
            if (todo.Count == 0) return;
            int done = 0;
            foreach (var g in todo)
            {
                WebMeta wm = null;
                try { wm = await MetaSources.FetchAsync(igdb.Http, g, LogAdd, cfg.IgdbId, cfg.IgdbSecret); }
                catch (Exception ex) { LogAdd("Métadonnées : " + ex.Message); }
                if (wm == null) continue;
                bool changed = false;
                if (string.IsNullOrEmpty(g.Released) && !string.IsNullOrWhiteSpace(wm.Released)
                    && DateTime.TryParse(wm.Released, new System.Globalization.CultureInfo("fr-FR"), System.Globalization.DateTimeStyles.None, out var dt))
                { g.Released = dt.ToString("yyyy-MM-dd"); changed = true; }
                if (g.Genres.Count == 0 && wm.Genres.Count > 0) { g.Genres = wm.Genres.ToList(); changed = true; }
                var meta = MetaOverrides.Get(g.Id);
                if (meta?.Description == null && !string.IsNullOrWhiteSpace(wm.Description))
                {
                    var text = wm.Description;
                    if (wm.English && cfg.Translate)
                    {
                        try { text = await translator.TranslateAsync(g.Id, text, CancellationToken.None); } catch { text = null; }
                    }
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        meta ??= new MetaEdit();
                        meta.Description = text;
                        MetaOverrides.Set(g.Id, meta);
                        changed = true;
                    }
                }
                if (changed) done++;
                await Task.Delay(350);       // IGDB : 4 requêtes par seconde au maximum
            }
            if (!string.IsNullOrEmpty(MetaSources.LastIgdbError) && !string.IsNullOrWhiteSpace(cfg.IgdbId))
                await Dispatcher.InvokeAsync(() => SetStatus("IGDB : " + MetaSources.LastIgdbError + " — vérifie ID client et secret dans Paramètres."));
            if (done > 0)
            {
                lib.Save();
                await Dispatcher.InvokeAsync(() => { RefreshLibrary(); SetStatus($"✔ Métadonnées : {done} jeu{(done > 1 ? "x" : "")} complété{(done > 1 ? "s" : "")} (Steam, Wikipédia, IGDB)."); });
            }
        }
        catch (Exception ex) { LogAdd("Métadonnées auto : " + ex.Message); }
        finally { metaBusy = false; }
    }
}
