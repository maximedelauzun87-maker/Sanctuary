using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Moteur de recherche IGDB pour ajouter des jeux à la bibliothèque.</summary>
public partial class AddGameWindow : Window
{
    readonly MainWindow main;
    readonly ObservableCollection<Game> games = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    CancellationTokenSource cts = new();
    int page = 1, token;
    bool hasNext, loading, suppress;
    string lastQuery = "";

    public AddGameWindow(MainWindow main)
    {
        InitializeComponent();
        this.main = main;
        Owner = main;
        Results.ItemsSource = games;
        debounce.Tick += (_, _) => { debounce.Stop(); _ = SearchAsync(true); };
        Closed += (_, _) => { cts.Cancel(); debounce.Stop(); };
        Loaded += (_, _) => Query.Focus();
    }

    void Query_Changed(object sender, TextChangedEventArgs e)
    {
        debounce.Stop();
        debounce.Start();
    }

    void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        debounce.Stop();
        _ = SearchAsync(true);
    }

    void Search_Click(object sender, RoutedEventArgs e)
    {
        debounce.Stop();
        _ = SearchAsync(true);
    }

    void More_Click(object sender, RoutedEventArgs e) => _ = SearchAsync(false);

    void Scroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange == 0 && e.ExtentHeightChange == 0) return;
        if (hasNext && !loading && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 300)
            _ = SearchAsync(false);
    }

    async Task SearchAsync(bool reset)
    {
        var q = Query.Text.Trim();
        if (reset)
        {
            if (q.Length < 2)
            {
                token++;
                cts.Cancel();
                games.Clear();
                MoreBtn.Visibility = Visibility.Collapsed;
                Info.Text = "Tapez au moins 2 lettres.";
                return;
            }
            page = 1; hasNext = false; token++;
            cts.Cancel(); cts = new CancellationTokenSource();
            games.Clear();
            lastQuery = q;
        }
        else if (loading || !hasNext) return;
        else q = lastQuery;

        if (!main.Igdb.HasIgdb)
        {
            Info.Text = "Ajoutez d'abord vos identifiants IGDB dans Paramètres.";
            return;
        }

        loading = true;
        int tok = token, pg = page;
        var ct = cts.Token;
        Info.Text = "Recherche…";
        MoreBtn.Visibility = Visibility.Collapsed;
        try
        {
            var (list, count, next) = await main.Igdb.SearchAsync(q, pg, "", "", "");
            if (tok != token) return;
            foreach (var g in list)
            {
                main.ApplyLibStatus(g);
                games.Add(g);
                main.StartCoverFor(g, ct);
            }
            hasNext = next;
            page = pg + 1;
            Info.Text = games.Count == 0 ? $"Aucun jeu trouvé pour « {q} »." : $"{count:N0} résultat(s) pour « {q} »";
            MoreBtn.Visibility = next ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            if (tok == token) Info.Text = "Erreur IGDB : " + ex.Message;
        }
        finally
        {
            if (tok == token) loading = false;
        }
    }

    // ---- lignes de résultats
    void Row_AddLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox cb || cb.ItemsSource != null) return;
        suppress = true;
        cb.ItemsSource = new[] { "➕  Ajouter comme…" }.Concat(Statuts.All.Select(s => s.Label)).ToList();
        cb.SelectedIndex = 0;
        suppress = false;
    }

    void Row_AddChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppress || sender is not ComboBox cb || cb.DataContext is not Game g) return;
        int i = cb.SelectedIndex;
        if (i <= 0) return;
        main.SetGameStatus(g, Statuts.All[i - 1].Key);
        g.Refresh();
        suppress = true;
        cb.SelectedIndex = 0;
        suppress = false;
    }

    void Row_DetailsClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is Game g) main.OpenDetail(g);
    }

    void Row_Details(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is Game g) main.OpenDetail(g);
    }
}
