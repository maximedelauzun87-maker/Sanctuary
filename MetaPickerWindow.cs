using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Recherche par nom façon LaunchBox : on tape le titre, on choisit le bon jeu, ses métadonnées sont reprises.</summary>
public class MetaPickerWindow : Window
{
    readonly MainWindow main;
    readonly TextBox query = new();
    readonly TextBlock info = new();
    readonly ListBox list = new();
    readonly ComboBox site = new();
    List<MetaHit> hits = new();
    public MetaHit Picked { get; private set; }

    public MetaPickerWindow(Window owner, MainWindow main, string name)
    {
        this.main = main; Owner = owner; Title = "Chercher les métadonnées";
        Width = 720; Height = 640; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        FontFamily = new FontFamily("Segoe UI");

        query.Text = name; query.Padding = new Thickness(6, 6, 6, 6); query.Margin = new Thickness(0, 0, 8, 0);
        query.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Go(); };
        var go = new Button { Content = "🔎  Chercher", Padding = new Thickness(14, 6, 14, 6) };
        go.SetResourceReference(StyleProperty, "AccentButton");
        go.Click += (_, _) => _ = Go();
        site.Items.Add("Tous les sites"); site.Items.Add("IGDB"); site.Items.Add("Steam"); site.Items.Add("RAWG");
        site.SelectedIndex = main.Cfg.MetaSite switch { "igdb" => 1, "steam" => 2, "rawg" => 3, _ => 0 };
        site.Margin = new Thickness(0, 0, 8, 0); site.MinWidth = 120;
        site.SelectionChanged += (_, _) => { main.Cfg.MetaSite = SiteKey(); try { main.Cfg.Save(); } catch { } if (IsLoaded) _ = Go(); };
        var top = new DockPanel { Margin = new Thickness(14, 14, 14, 6) };
        DockPanel.SetDock(go, Dock.Right); top.Children.Add(go); DockPanel.SetDock(site, Dock.Right); top.Children.Add(site); top.Children.Add(query);

        info.Margin = new Thickness(14, 0, 14, 8); info.FontSize = 12; info.TextWrapping = TextWrapping.Wrap;
        info.Text = "Tape le nom du jeu (ou colle l'adresse de sa fiche : Steam, RAWG, IGDB…) puis Entrée. Double-clique sur le bon résultat pour reprendre sa description, ses genres, sa date et sa jaquette.";
        info.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        list.Margin = new Thickness(14, 0, 14, 14); list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        list.SetResourceReference(BackgroundProperty, "CardBrush");
        list.MouseDoubleClick += (_, _) => Choose();

        var dock = new DockPanel();
        var head = new StackPanel(); head.Children.Add(top); head.Children.Add(info);
        DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
        var choose = new Button { Content = "Utiliser ce résultat", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(14, 0, 14, 14), HorizontalAlignment = HorizontalAlignment.Left };
        choose.SetResourceReference(StyleProperty, "AccentButton");
        choose.Click += (_, _) => Choose();
        DockPanel.SetDock(choose, Dock.Bottom); dock.Children.Add(choose);
        dock.Children.Add(list);
        Content = dock;
        Loaded += (_, _) => { query.Focus(); query.SelectAll(); _ = Go(); };
    }

    string SiteKey() => site.SelectedIndex switch { 1 => "igdb", 2 => "steam", 3 => "rawg", _ => "all" };

    async Task Go()
    {
        var q = query.Text.Trim(); if (q.Length == 0) return;
        info.Text = "Recherche en cours…"; list.Items.Clear();
        try
        {
            hits = q.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? await MetaSources.FromUrlAsync(main.Igdb.Http, q, main.Cfg.IgdbId, main.Cfg.IgdbSecret, main.Cfg.RawgKey, main.LogAdd)
                : await MetaSources.SearchAsync(main.Igdb.Http, q, main.Cfg.IgdbId, main.Cfg.IgdbSecret, main.LogAdd, SiteKey(), main.Cfg.RawgKey);
            foreach (var h in hits)
            {
                var g = new Grid { Margin = new Thickness(4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var img = new Image { Width = 44, Height = 60, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
                if (!string.IsNullOrEmpty(h.Image))
                    try { var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(h.Image); bi.DecodePixelWidth = 90; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); img.Source = bi; } catch { }
                g.Children.Add(img);
                var t = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
                t.Children.Add(new TextBlock { Text = h.Title + (string.IsNullOrEmpty(h.Year) ? "" : "  (" + h.Year + ")"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                var sub = new TextBlock { Text = h.Source + (string.IsNullOrEmpty(h.PlatformsText) ? "" : " · " + h.PlatformsText), FontSize = 11, TextWrapping = TextWrapping.Wrap };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                t.Children.Add(sub);
                Grid.SetColumn(t, 1); g.Children.Add(t);
                list.Items.Add(g);
            }
            if (!string.IsNullOrEmpty(MetaSources.RawgError) && SiteKey() is "rawg" or "all" && (hits.Count == 0 || SiteKey() == "rawg")) info.Text = "⚠ " + MetaSources.RawgError;
            else if (hits.Count == 0) info.Text = "Aucun résultat pour « " + q + " ». Essaie un nom plus court" + (string.IsNullOrWhiteSpace(main.Cfg.IgdbId) ? " (ou ajoute une clé IGDB dans Paramètres pour plus de résultats)." : ".");
            else { info.Text = hits.Count + " résultat(s). Double-clique sur le bon."; list.SelectedIndex = 0; }
        }
        catch (Exception ex) { info.Text = "Erreur : " + ex.Message; }
    }

    void Choose()
    {
        int i = list.SelectedIndex;
        if (i < 0 || i >= hits.Count) return;
        Picked = hits[i]; DialogResult = true;
    }
}
