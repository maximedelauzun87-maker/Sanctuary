using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Installer, choisir ou supprimer un thème Batocera pour le Big Picture émulation.</summary>
public class ThemeWindow : Window
{
    readonly MainWindow main;
    readonly ListBox list = new() { MinHeight = 120, MaxHeight = 200, Margin = new Thickness(0, 6, 0, 6) };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = Brushes.Gainsboro };
    readonly TextBlock report = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Foreground = Brushes.Silver };
    readonly ComboBox catalog = new() { Margin = new Thickness(0, 4, 0, 6) };
    readonly TextBox url = new() { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(4) };
    const string NoTheme = "(aucun : style Sanctuary)";

    public ThemeWindow(MainWindow m)
    {
        main = m; Owner = m; Title = "Thèmes Batocera"; Width = 560; SizeToContent = SizeToContent.Height; MaxHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = new SolidColorBrush(Color.FromRgb(20, 22, 32)); Foreground = Brushes.White;
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = "🎨  Thèmes Batocera (Big Picture émulation)", FontSize = 18, FontWeight = FontWeights.Bold });
        sp.Children.Add(new TextBlock { Text = "Un thème installé habille le Big Picture émulation : logos des consoles et éléments fixes de sa mise en page (fonds, images, textes, cadres ; PNG, JPG et SVG). Les carrousels, listes, vidéos et animations du thème ne sont pas repris : la liste de jeux reste celle de Sanctuary.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Silver, Margin = new Thickness(0, 6, 0, 8) });

        sp.Children.Add(new TextBlock { Text = "Thèmes installés (clique pour l'utiliser)", FontWeight = FontWeights.SemiBold });
        sp.Children.Add(list);
        var row1 = new WrapPanel();
        row1.Children.Add(Btn("Utiliser", Use_Click)); row1.Children.Add(Btn("🗑 Supprimer", Remove_Click)); row1.Children.Add(Btn("📂 Ouvrir le dossier", (s, e) => { try { Directory.CreateDirectory(ThemeStore.Dir); Process.Start(new ProcessStartInfo(ThemeStore.Dir) { UseShellExecute = true }); } catch { } }));
        sp.Children.Add(row1);

        sp.Children.Add(new TextBlock { Text = "Installer un thème", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) });
        foreach (var c in ThemeStore.Catalog) catalog.Items.Add(c.Label);
        catalog.SelectedIndex = 0;
        sp.Children.Add(catalog);
        var row2 = new WrapPanel(); row2.Children.Add(Btn("⬇ Installer ce thème", async (s, e) => { var c = ThemeStore.Catalog[Math.Max(0, catalog.SelectedIndex)]; await Install(c.Owner, c.Repo); })); sp.Children.Add(row2);
        sp.Children.Add(new TextBlock { Text = "ou l'adresse GitHub d'un autre thème (https://github.com/proprio/depot)", Foreground = Brushes.Silver, Margin = new Thickness(0, 8, 0, 2), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(url);
        var row3 = new WrapPanel();
        row3.Children.Add(Btn("⬇ Installer depuis GitHub", async (s, e) => { var p = ThemeStore.ParseRepo(url.Text); if (p == null) { status.Text = "Adresse GitHub non reconnue."; return; } await Install(p.Value.Owner, p.Value.Repo); }));
        row3.Children.Add(Btn("📦 Importer un .zip…", async (s, e) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Thème (zip)", Filter = "Thème (*.zip)|*.zip" };
            if (dlg.ShowDialog(this) != true) return;
            status.Text = "Installation…";
            try { var n = await ThemeStore.InstallZipAsync(dlg.FileName); status.Text = "Thème « " + n + " » installé."; Fill(n); } catch (Exception ex) { status.Text = "Échec : " + ex.Message; }
        }));
        sp.Children.Add(row3);
        sp.Children.Add(status); sp.Children.Add(report);
        Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Fill(null);
        list.SelectionChanged += (_, _) => Report();
    }

    static Button Btn(string text, RoutedEventHandler h) { var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) }; b.Click += h; return b; }

    void Fill(string select)
    {
        var items = new List<string> { NoTheme }; items.AddRange(ThemeStore.Installed());
        list.ItemsSource = items;
        var act = select ?? (string.IsNullOrEmpty(main.Cfg.BatoTheme) ? NoTheme : main.Cfg.BatoTheme);
        list.SelectedItem = items.Contains(act) ? act : NoTheme;
    }

    /// <summary>Quelles consoles ont un logo / un fond dans le thème sélectionné.</summary>
    void Report()
    {
        var sel = list.SelectedItem as string;
        if (string.IsNullOrEmpty(sel) || sel == NoTheme) { report.Text = ""; return; }
        var tabs = new[] { "SNES", "N64", "GameCube", "Wii", "PS1", "PS2", "PS3", "Master System", "Mega Drive", "Saturn", "Dreamcast" };
        Task.Run(() => tabs.Select(t => { var k = ThemeStore.KeyOfTab(t); return t.PadRight(14) + (ThemeStore.Asset(sel, k, "logo") != null ? "logo ✔  " : "logo —  ") + (ThemeStore.Asset(sel, k, "bg") != null ? "fond ✔  " : "fond —  ") + "mise en page : " + ThemeEngine.View(sel, k).Count + " élément(s)"; }).ToList())
            .ContinueWith(r => Dispatcher.BeginInvoke(new Action(() => { if (list.SelectedItem as string == sel) report.Text = string.Join("\n", r.Result); })), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    void Use_Click(object s, RoutedEventArgs e)
    {
        var sel = list.SelectedItem as string; if (sel == null) return;
        main.Cfg.BatoTheme = sel == NoTheme ? "" : sel; main.Cfg.Save();
        status.Text = sel == NoTheme ? "Style Sanctuary d'origine." : "Thème « " + sel + " » actif : il s'applique à la prochaine ouverture du Big Picture.";
    }

    void Remove_Click(object s, RoutedEventArgs e)
    {
        var sel = list.SelectedItem as string; if (sel == null || sel == NoTheme) return;
        if (MessageBox.Show(this, "Supprimer le thème « " + sel + " » ?", "Thèmes", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { ThemeStore.Remove(sel); if (main.Cfg.BatoTheme == sel) { main.Cfg.BatoTheme = ""; main.Cfg.Save(); } status.Text = "Thème supprimé."; Fill(null); } catch (Exception ex) { status.Text = "Échec : " + ex.Message; }
    }

    async Task Install(string owner, string repo)
    {
        try
        {
            var n = await ThemeStore.InstallGitHubAsync(owner, repo, t => Dispatcher.BeginInvoke(new Action(() => status.Text = t)));
            status.Text = "Thème « " + n + " » installé. Clique dessus puis « Utiliser »."; Fill(n);
        }
        catch (Exception ex) { status.Text = "Échec : " + ex.Message; }
    }
}
