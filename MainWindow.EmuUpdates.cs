using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

public partial class MainWindow
{
    static readonly (string Key, string Name, string Repo)[] EmuUpdateDefs =
    {
        ("ps1", "DuckStation (PS1)", "stenzek/duckstation"), ("ps2", "PCSX2 (PS2)", "PCSX2/pcsx2"), ("psp", "PPSSPP (PSP)", "hrydgard/ppsspp"),
        ("wiiu", "Cemu (Wii U)", "cemu-project/Cemu"), ("ps3", "RPCS3 (PS3)", "RPCS3/rpcs3-binaries-win"),
    };

    Border emuUpdCard; StackPanel emuUpdRows; Button emuUpdBtn;

    /// <summary>Carte « Mises à jour des émulateurs » des Paramètres (créée une fois). Rien ne se lance tout seul : la vérification se fait au clic.</summary>
    void EnsureEmuUpdateCard()
    {
        try
        {
            if (emuUpdCard != null || EmuUpdHost == null) return;
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = "🔄  Mises à jour des émulateurs", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
            box.Children.Add(new TextBlock { Text = "Compare la date de ton émulateur à la dernière version publiée sur sa page officielle (GitHub). Dolphin et RetroArch n'ont pas de page de ce type : à vérifier sur leur site.", FontSize = 12, Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10), MaxWidth = 700 });
            emuUpdBtn = new Button { Content = "Vérifier maintenant", Padding = new Thickness(16, 6, 16, 6), HorizontalAlignment = HorizontalAlignment.Left };
            try { emuUpdBtn.Style = (Style)FindResource("AccentButton"); } catch { }
            emuUpdBtn.Click += async (_, _) => await CheckEmuUpdatesAsync();
            box.Children.Add(emuUpdBtn);
            emuUpdRows = new StackPanel { Margin = new Thickness(0, 10, 0, 6) };
            box.Children.Add(emuUpdRows);
            emuUpdCard = new Border { CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Child = box };
            EmuUpdHost.Children.Add(emuUpdCard);
        }
        catch { }
    }

    async Task CheckEmuUpdatesAsync()
    {
        emuUpdBtn.IsEnabled = false; emuUpdRows.Children.Clear();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            foreach (var (key, name, repo) in EmuUpdateDefs)
            {
                string exe = null;
                try { exe = key == "ps3" ? Rpcs3Library.ExePath(cfg.Rpcs3Path) : EmuExeFor(key); } catch { }
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
                row.Children.Add(new TextBlock { Text = name, Width = 190, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
                var st = new TextBlock { Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                row.Children.Add(st);
                emuUpdRows.Children.Add(row);
                if (exe == null || !File.Exists(exe)) { st.Text = "non installé (ou non trouvé)"; continue; }
                try
                {
                    var js = JsonNode.Parse(await http.GetStringAsync("https://api.github.com/repos/" + repo + "/releases/latest"));
                    var tag = js?["tag_name"]?.GetValue<string>() ?? "?";
                    var pub = DateTime.TryParse(js?["published_at"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
                    var url = js?["html_url"]?.GetValue<string>();
                    var mine = File.GetLastWriteTimeUtc(exe);
                    bool newer = pub > mine.AddDays(2);
                    st.Text = (newer ? "mise à jour disponible : " : "à jour (dernière : ") + tag + " du " + pub.ToLocalTime().ToString("dd/MM/yyyy") + (newer ? "" : ")");
                    st.Foreground = newer ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)) : Res("MutedBrush");
                    if (newer && !string.IsNullOrEmpty(url))
                    {
                        var b = new Button { Content = "Ouvrir la page", Padding = new Thickness(10, 2, 10, 2) };
                        b.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } };
                        row.Children.Add(b);
                    }
                }
                catch { st.Text = "vérification impossible (connexion ou limite GitHub)"; }
            }
        }
        catch { }
        finally { emuUpdBtn.IsEnabled = true; }
    }
}
