using System.IO;

namespace RAWGame;

/// <summary>Les jeux recompilés ne sont plus gérés par Sanctuary : au démarrage, on retire une seule fois l'ancienne plateforme « Recompilés » et ses jeux.</summary>
public partial class MainWindow
{
    internal async Task RecompCleanupAsync()
    {
        try
        {
            var roots = new[] { @"F:\Recompilés\", @"F:\Recompiles\", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recompiles") + "\\" };
            var gone = new List<Game>();
            lock (lib.Lock)
                foreach (var g in lib.Games.Values.ToList())
                {
                    var t = MetaOverrides.Get(g.Id)?.Target;
                    if (!string.IsNullOrEmpty(t) && roots.Any(r => t.StartsWith(r, StringComparison.OrdinalIgnoreCase))) gone.Add(g);
                }
            int cols = colStore.Collections.RemoveAll(c => c.Name.Trim().Equals("Recompilés", StringComparison.OrdinalIgnoreCase));
            if (gone.Count == 0 && cols == 0) return;
            lock (lib.Lock) foreach (var g in gone) lib.Games.Remove(g.Id.ToString());
            foreach (var c in colStore.Collections) c.Games.RemoveAll(x => gone.Any(g => g.Id == x.Id));
            colStore.Save(); lib.Save();
            await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); });
            LogAdd($"Recompilés : plateforme et {gone.Count} jeu(x) retiré(s) de Sanctuary.");
        }
        catch (Exception ex) { LogAdd("Recompilés (nettoyage) : " + ex.Message); }
    }
}
