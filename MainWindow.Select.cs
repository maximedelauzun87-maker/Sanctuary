using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Jeux cochés dans la bibliothèque (Ctrl + clic sur une jaquette).</summary>
    List<Game> SelectedGames() => bibGames.Where(x => x.Selected).ToList();

    void ClearSelection()
    {
        foreach (var x in bibGames.Where(x => x.Selected).ToList()) x.Selected = false;
        SetStatus("Sélection annulée.");
    }

    void ToggleSelect(Game g)
    {
        g.Selected = !g.Selected;
        int n = SelectedGames().Count;
        SetStatus(n == 0 ? "Sélection vide." : n + " jeu(x) sélectionné(s) · clic droit sur l'un d'eux pour les fusionner ou les traiter ensemble.");
    }

    int KeepScore(Game g)
    {
        int s = 0;
        try { s = (g.Id > 0 && !(g.Slug ?? "").StartsWith("loc-") ? 4 : 0) + (g.Status != "owned" ? 3 : 0) + (g.MyRating > 0 ? 2 : 0) + (PlayMinutesTotal(g) >= 1 ? 2 : 0) + ((g.Genres?.Count ?? 0) > 0 ? 1 : 0); } catch { }
        return s;
    }

    /// <summary>Fusionne les jeux cochés en un seul : une petite fenêtre demande lequel garder (le plus complet est proposé).</summary>
    void MergeSelected()
    {
        var sel = SelectedGames();
        if (sel.Count < 2) { SetStatus("Coche au moins 2 jeux (Ctrl + clic)."); return; }
        var best = sel.OrderByDescending(KeepScore).ThenBy(x => x.Name.Length).First();
        var win = new Window { Owner = this, Title = "Fusionner les jeux sélectionnés", Width = 560, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        win.SetResourceReference(Window.BackgroundProperty, "BgBrush"); win.SetResourceReference(Window.ForegroundProperty, "TextBrush");
        var sp = new StackPanel { Margin = new Thickness(22) };
        sp.Children.Add(new TextBlock { Text = "Quelle fiche garder ?", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        sp.Children.Add(new TextBlock { Text = "Les autres sont fusionnées dedans (plateformes, statut, note, temps de jeu) puis retirées de la bibliothèque et des collections.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 12) });
        var radios = new List<(RadioButton R, Game G)>();
        foreach (var g in sel.OrderBy(x => x.Name))
        {
            var rb = new RadioButton { GroupName = "keep", IsChecked = g == best, Margin = new Thickness(0, 4, 0, 4),
                Content = new TextBlock { Text = g.Name + "  ·  " + string.Join(", ", (g.Platforms ?? new()).Take(3)) + (string.IsNullOrEmpty(g.Status) ? "" : "  ·  " + Statuts.Label(g.Status)), TextTrimming = TextTrimming.CharacterEllipsis } };
            rb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            radios.Add((rb, g)); sp.Children.Add(rb);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "Fusionner", Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(8, 0, 0, 0) }; ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var no = new Button { Content = "Annuler", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => win.DialogResult = true; no.Click += (_, _) => win.DialogResult = false;
        row.Children.Add(no); row.Children.Add(ok); sp.Children.Add(row);
        win.Content = sp;
        if (win.ShowDialog() != true) return;
        var keep = radios.First(x => x.R.IsChecked == true).G;
        int n = 0;
        foreach (var o in sel.Where(x => x.Id != keep.Id)) { MergeDuplicate(keep, o); n++; }
        SetStatus("✔ " + n + " fiche(s) fusionnée(s) dans « " + keep.Name + " ».");
    }
}
