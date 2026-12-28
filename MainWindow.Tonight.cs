using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Carte « Que jouer ce soir ? » (page Statistiques) : tire au sort un jeu « Pas joué » selon la durée voulue et le nombre de joueurs.</summary>
    FrameworkElement BuildTonightCard(List<Game> games)
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = "🎲  Que jouer ce soir ?", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush") });
        box.Children.Add(new TextBlock { Text = "Tire au sort un jeu que tu n'as pas encore joué.", FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 2, 0, 10) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var cbTime = new ComboBox { Width = 170, Margin = new Thickness(0, 0, 10, 0), ItemsSource = new[] { "Durée : peu importe", "Moins de 3 h", "Moins de 10 h", "Moins de 20 h" }, SelectedIndex = 0 };
        var cbPl = new ComboBox { Width = 150, Margin = new Thickness(0, 0, 10, 0), ItemsSource = new[] { "Seul", "À 2", "À 3", "À 4" }, SelectedIndex = 0 };
        var btn = new Button { Content = "🎲  Tirer au sort", Padding = new Thickness(16, 6, 16, 6) };
        try { btn.Style = (Style)FindResource("AccentButton"); } catch { }
        row.Children.Add(cbTime); row.Children.Add(cbPl); row.Children.Add(btn);
        box.Children.Add(row);
        var title = new TextBlock { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap };
        var sub = new TextBlock { FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        var open = new Button { Content = "Ouvrir la fiche", Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        box.Children.Add(title); box.Children.Add(sub); box.Children.Add(open);
        Game picked = null;
        open.Click += (_, _) => { if (picked != null) OpenDetail(picked); };
        var rnd = new Random();
        btn.Click += async (_, _) =>
        {
            btn.IsEnabled = false; open.Visibility = Visibility.Collapsed; picked = null;
            try
            {
                int players = cbPl.SelectedIndex == 0 ? 1 : cbPl.SelectedIndex + 1;
                double maxH = cbTime.SelectedIndex switch { 1 => 3, 2 => 10, 3 => 20, _ => 0 };
                var pool = games.Where(g => g.Status == "owned" && !g.Hidden && (players <= 1 || g.PlayersMax >= players)).OrderBy(_ => rnd.Next()).ToList();
                if (pool.Count == 0) { title.Text = "Aucun jeu trouvé"; sub.Text = players > 1 ? "Aucun jeu « Pas joué » ne se joue à " + players + " (ou le nombre de joueurs n'est pas encore connu : ouvre le filtre « À plusieurs » du Big Picture pour le chercher)." : "Aucun jeu « Pas joué »."; return; }
                title.Text = "…"; sub.Text = maxH > 0 ? "Je cherche un jeu assez court…" : "";
                string dur = "";
                foreach (var g in pool.Take(maxH > 0 ? 15 : 1))
                {
                    int sec = 0;
                    (int Fast, int Normal, int Full)? r = null;
                    try { if (Igdb.HasIgdb && g.Id > 0) r = await Igdb.TimeToBeatAsync(g.Id); } catch { }
                    if (r != null && r.Value.Fast > 1440000) r = null;
                    if (r == null) { try { r = await HltbClient.LookupAsync(g.Name); } catch { } }
                    sec = r == null ? 0 : (r.Value.Normal > 0 ? r.Value.Normal : r.Value.Fast > 0 ? r.Value.Fast : r.Value.Full);
                    if (maxH > 0 && (sec <= 0 || sec > maxH * 3600)) continue;
                    picked = g;
                    dur = sec <= 0 ? "" : sec < 3600 ? Math.Max(1, sec / 60) + " min" : (Math.Round(sec / 3600.0 * 2) / 2).ToString("0.#") + " h";
                    break;
                }
                if (picked == null) { title.Text = "Aucun jeu assez court trouvé"; sub.Text = "Essaie une durée plus longue, ou tire de nouveau."; return; }
                title.Text = picked.Name;
                var bits = new List<string>();
                if (dur.Length > 0) bits.Add("🏁 " + dur);
                if (picked.Genres.Count > 0) bits.Add(string.Join(", ", picked.Genres.Take(2).Select(Fr.Genre)));
                if (picked.PlayersMax > 0) bits.Add(picked.PlayersMax == 1 ? "👤 1 joueur" : "👥 1-" + picked.PlayersMax + " joueurs");
                sub.Text = string.Join("  ·  ", bits);
                open.Visibility = Visibility.Visible;
            }
            catch { title.Text = "Impossible de tirer un jeu pour le moment"; }
            finally { btn.IsEnabled = true; }
        };
        return new Border { CornerRadius = new CornerRadius(12), Background = Res("CardBrush"), Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 14, 0, 0), Child = box };
    }
}
