using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Accueil de « Découvrir » : étagères horizontales (tendances, prochaines sorties, mieux notés, pour toi…).</summary>
public partial class MainWindow
{
    int homeToken;
    DateTime homeBuilt = DateTime.MinValue;
    string homeKey = "";

    /// <summary>Vrai tant qu'aucune recherche ni aucun filtre n'est actif : on affiche alors les étagères.</summary>
    bool IsDecHome() => string.IsNullOrEmpty(decCompany) && SearchBox.Text.Trim().Length == 0 && GenreBox.SelectedIndex <= 0 && PlatBox.SelectedIndex <= 0 && SortBox.SelectedIndex <= 0;

    void ShowDecHome()
    {
        DecHome.Visibility = Visibility.Visible;
        DiscHost.Visibility = Visibility.Visible; OpenDiscoverPage();          // file de découverte en tête de la page
        DecItems.Visibility = Visibility.Collapsed;
        DecEmpty.Visibility = Visibility.Collapsed;
        var key = (DecHideOwned.IsChecked == true ? "h" : "a") + lib.Games.Count;
        if (DecHome.Children.Count > 0 && key == homeKey && (DateTime.Now - homeBuilt).TotalMinutes < 15) return;
        homeKey = key; homeBuilt = DateTime.Now;
        _ = BuildHomeAsync();
    }

    string TopGenreSlug()
    {
        List<Game> mine;
        lock (lib.Lock) mine = lib.Games.Values.Where(g => g.Status != "toplay" && !g.Hidden).ToList();
        var scored = mine.SelectMany(g => g.Genres.Select(x => (Genre: x, W: 1 + Math.Max(0, g.MyRating))))
            .GroupBy(x => x.Genre).OrderByDescending(x => x.Sum(y => y.W));
        foreach (var grp in scored)
        {
            var label = Fr.Genre(grp.Key);
            var hit = GenresList.FirstOrDefault(x => x.Value != null && string.Equals(x.Label, label, StringComparison.CurrentCultureIgnoreCase));
            if (hit.Value != null) return hit.Value;
        }
        return null;
    }

    async Task BuildHomeAsync()
    {
        if (!igdb.HasIgdb) { SetStatus("Ajoutez vos identifiants IGDB dans Paramètres."); return; }
        int tok = ++homeToken;
        decCts.Cancel(); decCts = new CancellationTokenSource();
        var ct = decCts.Token;
        DecHome.Children.Clear();
        var inv = CultureInfo.InvariantCulture;
        var today = DateTime.Today;
        string D(DateTime d) => d.ToString("yyyy-MM-dd", inv);
        string pcOnly = PcOnlyLibrary() ? "4" : null;       // 4 = PC
        var genre = TopGenreSlug();
        var genreLabel = GenresList.FirstOrDefault(x => x.Value == genre).Label;

        var shelves = new List<(string Title, string Sub, Func<Task<List<Game>>> Load)>
        {
            ("🔥 Tendances du moment", "Les plus ajoutés ces 60 derniers jours", () => igdb.ReleasesAsync(D(today.AddDays(-60)), D(today), pcOnly)),
            ("📅 Prochaines sorties", "Dans les 3 prochains mois", () => igdb.ReleasesAsync(D(today.AddDays(1)), D(today.AddDays(90)), pcOnly)),
        };
        if (genre != null)
            shelves.Add(($"🎯 Pour toi · {genreLabel}", "Selon les genres de ta bibliothèque", async () => (await igdb.SearchAsync("", 1, "-added", genre, pcOnly)).Item1));
        shelves.Add(("⭐ Les mieux notés", "Les meilleurs jeux de tous les temps", async () => (await igdb.SearchAsync("", 1, "-metacritic", null, pcOnly)).Item1));
        shelves.Add(("🕹 Indépendants à découvrir", "Les pépites du moment", async () => (await igdb.SearchAsync("", 1, "-added", "indie", pcOnly)).Item1));
        shelves.Add(("💎 Classiques à (re)découvrir", "Avant 2013", () => igdb.ReleasesAsync("1995-01-01", "2012-12-31", pcOnly)));

        bool hide = DecHideOwned.IsChecked == true;
        var loads = new List<Task>();
        foreach (var (title, sub, load) in shelves)
        {
            var status = new TextBlock { Text = "Chargement…", Foreground = Res("MutedBrush"), Margin = new Thickness(4, 0, 0, 0) };
            var items = new ItemsControl { ItemTemplate = (DataTemplate)FindResource("GameCard"), };
            var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = items };
            scroll.PreviewMouseWheel += (_, e) => { e.Handled = true; DecScroll.ScrollToVerticalOffset(DecScroll.VerticalOffset - e.Delta); };
            items.ItemsPanel = new ItemsPanelTemplate(MakeHorizontal());

            Button Arrow(string t, int dir)
            {
                var b = new Button { Content = t, Width = 34, Height = 34, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(0), Cursor = Cursors.Hand };
                b.Click += (_, _) => scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + dir * Math.Max(300, scroll.ViewportWidth - 160));
                return b;
            }
            var head = new DockPanel { Margin = new Thickness(20, 18, 20, 2) };
            var arrows = new StackPanel { Orientation = Orientation.Horizontal };
            arrows.Children.Add(Arrow("‹", -1)); arrows.Children.Add(Arrow("›", 1));
            DockPanel.SetDock(arrows, Dock.Right);
            var titles = new StackPanel();
            titles.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush") });
            titles.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 1, 0, 0) });
            head.Children.Add(arrows); head.Children.Add(titles);
            var body = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            body.Children.Add(status); body.Children.Add(scroll);
            DecHome.Children.Add(head); DecHome.Children.Add(body);

            loads.Add(Task.Run(async () =>
            {
                try
                {
                    var games = await load();
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (tok != homeToken) return;
                        var list = new List<Game>();
                        foreach (var g in games)
                        {
                            ApplyLibStatus(g); g.OwnedBadge = g.InLib;
                            if (hide && g.InLib && g.Status != "toplay") continue;
                            list.Add(g);
                            if (list.Count >= 20) break;
                        }
                        status.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                        status.Text = list.Count == 0 ? "Rien à afficher pour l'instant." : "";
                        items.ItemsSource = list;
                        foreach (var g in list) StartCover(g, ct);
                    });
                }
                catch (Exception ex) { await Dispatcher.InvokeAsync(() => { if (tok == homeToken) status.Text = "Erreur IGDB : " + ex.Message; }); }
            }));
        }
        SetStatus("Découvrir · sélection du moment");
        await Task.WhenAll(loads);
    }

    static FrameworkElementFactory MakeHorizontal()
    {
        var f = new FrameworkElementFactory(typeof(StackPanel));
        f.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        return f;
    }
}
