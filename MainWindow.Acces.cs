using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres : accès rapide aux dossiers de sauvegardes de jeux PC et de captures d'écran (ouvre l'Explorateur, ne copie rien).</summary>
public partial class MainWindow
{
    StackPanel accesCard;

    void OpenFolderSafe(string dir)
    {
        try
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); return; }
            SetStatus("Dossier introuvable sur ce PC : " + dir);
        }
        catch (Exception ex) { SetStatus("Impossible d'ouvrir le dossier : " + ex.Message); }
    }

    void EnsureAccesCard()
    {
        try
        {
            if (accesCard != null || BackupPanel == null) return;
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(new TextBlock { Text = "Sauvegardes de jeux et captures d'écran", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 4) });
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text = "Ouvre directement les dossiers où tes jeux PC rangent leurs sauvegardes et où sont enregistrées tes captures d'écran." }; try { hint.Style = (Style)FindResource("Hint"); } catch { }
            box.Children.Add(hint);
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), vids = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            string steam = ""; try { steam = SteamLocal.SteamPath(); } catch { }
            var row = new WrapPanel();
            void Btn(string text, Func<string> dir)
            {
                var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
                b.Click += (_, _) => OpenFolderSafe(dir());
                row.Children.Add(b);
            }
            Btn("📁 Sauvegardes (Documents\\My Games)", () => Path.Combine(docs, "My Games"));
            Btn("📁 Sauvegardes (Saved Games)", () => Path.Combine(home, "Saved Games"));
            Btn("📁 Sauvegardes Steam (userdata)", () => steam.Length > 0 ? Path.Combine(steam, "userdata") : "");
            Btn("🖼 Captures Sanctuary", () => Path.Combine(Paths.Data, "Captures"));
            Btn("🖼 Captures Windows (barre de jeu)", () => Path.Combine(vids, "Captures"));
            Btn("🖼 Captures Steam", () => steam.Length > 0 ? Path.Combine(steam, "userdata") : "");
            box.Children.Add(row);
            accesCard = box; BackupPanel.Children.Add(box);
        }
        catch { }
    }
}
