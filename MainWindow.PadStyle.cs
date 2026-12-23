using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

public partial class MainWindow
{
    Border padStyleCard;

    /// <summary>Carte « Disposition des boutons de la manette » des Paramètres : choisit les lettres affichées en bas de Big Picture (Automatique, Xbox, PlayStation, Nintendo / 8BitDo). Écrit manette_style.txt.</summary>
    void EnsurePadStyleCard()
    {
        try
        {
            if (padStyleCard != null || PadStyleHost == null) return;
            var f = Path.Combine(Paths.Data, "manette_style.txt");
            string cur = "auto";
            try { if (File.Exists(f)) { var t = File.ReadAllText(f).Trim().ToLowerInvariant(); if (t is "xbox" or "sony" or "nintendo") cur = t; } } catch { }
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = "🎮  Boutons affichés en bas de Big Picture", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
            box.Children.Add(new TextBlock { Text = "Les lettres de ta manette ne sont pas toujours les mêmes que celles d'une manette Xbox. Pour une 8BitDo SN30 Pro (en mode X-input) ou une manette Nintendo, choisis « Nintendo » : le bouton du bas s'appelle B.", TextWrapping = TextWrapping.Wrap, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 4, 0, 10) });
            var combo = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            var items = new[] { ("auto", "Automatique (d'après le nom)"), ("xbox", "Xbox (A B X Y)"), ("sony", "PlayStation (✕ ○ □ △)"), ("nintendo", "Nintendo / 8BitDo (B en bas, A à droite)") };
            foreach (var (k, n) in items) combo.Items.Add(new ComboBoxItem { Content = n, Tag = k });
            combo.SelectedIndex = Array.FindIndex(items, x => x.Item1 == cur);
            combo.SelectionChanged += (_, _) =>
            {
                try
                {
                    var k = (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
                    Directory.CreateDirectory(Paths.Data);
                    if (k == "auto") { if (File.Exists(f)) File.Delete(f); } else File.WriteAllText(f, k);
                    SetStatus("🎮 Boutons de Big Picture : " + (k == "auto" ? "automatique" : k) + " (visible à la prochaine ouverture de Big Picture)");
                }
                catch (Exception ex) { SetStatus("✖ " + ex.Message); }
            };
            box.Children.Add(combo);
            padStyleCard = new Border { CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Child = box };
            PadStyleHost.Children.Add(padStyleCard);
        }
        catch { }
    }
}
