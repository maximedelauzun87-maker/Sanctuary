using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    string decCompany, decBackPage;
    Game decBackGame; List<Game> decBackList;
    /// <summary>Depuis la fiche d'un jeu : ouvre « Découvrir » sur tous les jeux d'un développeur ou d'un éditeur.</summary>
    public void SearchLibraryFor(string q, Game from = null, List<Game> fromList = null)
    {
        try
        {
            if (from != null) { decBackGame = from; decBackList = fromList; decBackPage = page; }
            DecBackBtn.Visibility = decBackGame != null ? Visibility.Visible : Visibility.Collapsed;
            decCompany = q;
            DecCompanyChip.Content = "✖  Studio : " + q;
            DecCompanyChip.Visibility = Visibility.Visible;
            ShowPage("dec");
            SearchBox.Text = ""; GenreBox.SelectedIndex = 0; PlatBox.SelectedIndex = 0; SortBox.SelectedIndex = 0;
            DecSearch();
            Activate();
        }
        catch { }
    }

    /// <summary>« ← Retour » : revient à la fiche du jeu d'où l'on est parti (et à la page d'avant).</summary>
    void DecBack_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var g = decBackGame; var l = decBackList; var pg = decBackPage;
        decCompany = null; decBackGame = null;
        DecCompanyChip.Visibility = Visibility.Collapsed; DecBackBtn.Visibility = Visibility.Collapsed;
        if (!string.IsNullOrEmpty(pg)) ShowPage(pg);
        DecSearch();
        if (g != null) OpenDetail(g, l);
    }

    void DecCompanyChip_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        decCompany = null; DecCompanyChip.Visibility = Visibility.Collapsed; decBackGame = null; DecBackBtn.Visibility = Visibility.Collapsed;
        DecSearch();
    }

    /// <summary>Éditeurs des jeux de la bibliothèque : une seule requête IGDB pour 100 jeux (pas une par jeu), en tâche de fond.</summary>
    async Task BackfillPublishersAsync()
    {
        try
        {
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => !g.PubChecked && g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-")).ToList();
            int done = 0, fails = 0;
            for (int i = 0; i < todo.Count; i += 100)
            {
                var batch = todo.Skip(i).Take(100).ToList();
                try
                {
                    var js = await igdb.CompaniesOfAsync(batch.Select(g => g.Id));
                    foreach (var g in batch)
                    {
                        g.PubChecked = true;
                        if (js.TryGetValue(g.Id, out var t))
                        {
                            if (!string.IsNullOrEmpty(t.Pub)) { g.Publishers = t.Pub; done++; }
                            if (string.IsNullOrEmpty(g.Developers) && !string.IsNullOrEmpty(t.Dev)) g.Developers = t.Dev;
                        }
                    }
                    fails = 0; lib.Save();
                }
                catch { if (++fails >= 3) break; await Task.Delay(8000); i -= 100; }
                await Task.Delay(3000);
            }
            LogAdd($"Éditeurs : {done} jeu(x) renseigné(s).");
        }
        catch (Exception ex) { LogAdd("Éditeurs : " + ex.Message); }
    }

    /// <summary>Récupère en tâche de fond le développeur des jeux de la bibliothèque qui n'en ont pas encore (une seule fois par jeu, enregistré ensuite).</summary>
    async Task BackfillDevelopersAsync()
    {
        try
        {
            if (!igdb.HasIgdb) return;
            List<Game> todo;
            lock (lib.Lock) todo = lib.Games.Values.Where(g => string.IsNullOrEmpty(g.Developers) && !g.DevChecked && g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-")).ToList();
            int done = 0, fails = 0;
            foreach (var g in todo)
            {
                try
                {
                    var d = await igdb.GameAsync(g.Id);
                    var names = string.Join(", ", (d?["developers"] as JsonArray ?? new JsonArray()).Select(x => IgdbClient.S(x?["name"])).Where(x => !string.IsNullOrEmpty(x)).Distinct());
                    g.DevChecked = true;
                    if (names.Length > 0) { g.Developers = names; done++; }
                    fails = 0;
                }
                catch { if (++fails >= 5) break; await Task.Delay(5000); }
                await Task.Delay(700);          // reste sous la limite de requêtes d'IGDB
                if (done > 0 && done % 25 == 0) lib.Save();
            }
            if (done > 0) lib.Save();
            LogAdd($"Développeurs : {done} jeu(x) renseigné(s) pour la recherche.");
            await BackfillPublishersAsync();
        }
        catch (Exception ex) { LogAdd("Développeurs : " + ex.Message); }
    }
}
