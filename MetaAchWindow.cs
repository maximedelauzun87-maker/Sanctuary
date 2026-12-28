using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Lit le profil public meta-achievements.org (jeux Meta Quest : succès débloqués / total) dans une fenêtre WebView2, discrète ou visible (connexion au site la première fois).</summary>
public class MetaAchWindow : Window
{
    readonly WebView2 wv = new();
    readonly TextBlock info = new() { Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(14, 10, 14, 10), TextWrapping = TextWrapping.Wrap };
    readonly MainWindow main; readonly string url; readonly bool silent;
    readonly TaskCompletionSource<List<AchGame>> tcs = new();
    bool done;
    public Task<List<AchGame>> Result => tcs.Task;

    public MetaAchWindow(MainWindow main, string url, bool silent)
    {
        this.main = main; this.url = url; this.silent = silent;
        Title = "Meta Quest — succès (meta-achievements.org)";
        Width = 1100; Height = 780;
        if (silent) { ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -32000; Top = -32000; ShowActivated = false; }
        else { Owner = main; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        Background = new SolidColorBrush(Color.FromRgb(0x0e, 0x13, 0x20));
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        info.Text = "Connecte-toi à meta-achievements.org si la page le demande : tes jeux Meta Quest et leurs succès sont lus automatiquement.";
        Grid.SetRow(info, 0); grid.Children.Add(info);
        Grid.SetRow(wv, 1); grid.Children.Add(wv);
        Content = grid;
        Loaded += async (_, _) => await InitAsync();
        Closed += (_, _) => { if (!tcs.Task.IsCompleted) tcs.TrySetResult(null); };
    }

    /// <summary>Texte de la page : une carte par jeu (« 8 / Total / 1 / Unlocked / 7 / Locked »), le nom du jeu au-dessus.</summary>
    public static List<AchGame> Parse(string text)
    {
        var res = new List<AchGame>();
        var lines = (text ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        var skip = new Regex(@"^[^\p{L}\p{N}]*$|^[^\p{L}\p{N}]*(Game Page.*|Meta Store.*|Quest|Rift|Go|Gear VR|Quest\s?\d.*)$|[↗→]", RegexOptions.IgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 5 < lines.Count; i++)
        {
            if (!int.TryParse(lines[i], out var total) || !lines[i + 1].Equals("Total", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(lines[i + 2], out var unl) || !lines[i + 3].Equals("Unlocked", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(lines[i + 4], out _) || !lines[i + 5].Equals("Locked", StringComparison.OrdinalIgnoreCase)) continue;
            string name = null, plat = null;
            for (int j = i - 1; j >= Math.Max(0, i - 8); j--)
            {
                var l = lines[j];
                if (Regex.IsMatch(l, @"^[^\p{L}\p{N}]*Quest\s?\d", RegexOptions.IgnoreCase)) { plat ??= Regex.Match(l, @"Quest\s?\d\S*", RegexOptions.IgnoreCase).Value; continue; }
                if (skip.IsMatch(l)) continue;
                name = l; break;
            }
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) continue;
            double last = 0;
            for (int k = i + 6; k < Math.Min(lines.Count, i + 14); k++)
            {
                var m = Regex.Match(lines[k], @"Last unlock:?\s*(.+)$", RegexOptions.IgnoreCase);
                if (m.Success && DateTime.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.GetCultureInfo("en-US"), System.Globalization.DateTimeStyles.AssumeLocal, out var dt)) { last = new DateTimeOffset(dt).ToUnixTimeSeconds(); break; }
            }
            res.Add(new AchGame { Source = "meta", Name = name, Earned = unl, Total = total, Detail = "Meta Quest 3" + (plat != null ? " · " + plat : ""), Last = last });
        }
        return res;
    }

    async Task InitAsync()
    {
        try
        {
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            wv.CoreWebView2.Navigate(url);
            int tries = 0, max = silent ? 12 : 60;          // 3 s par essai : 36 s en discret, 3 minutes en visible (le temps de se connecter)
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            tick.Tick += async (_, _) =>
            {
                if (done) { tick.Stop(); return; }
                try
                {
                    var raw = await wv.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
                    var text = System.Text.Json.JsonSerializer.Deserialize<string>(raw) ?? "";
                    var list = Parse(text);
                    if (list.Count > 0)
                    {
                        done = true; tick.Stop();
                        try { if (!File.Exists(Path.Combine(Paths.Data, "meta_page.txt"))) File.WriteAllText(Path.Combine(Paths.Data, "meta_page.txt"), text); } catch { }
                        info.Text = $"✔ {list.Count} jeu(x) Meta Quest lus. Fermeture…";
                        tcs.TrySetResult(list);
                        await Task.Delay(800); Close();
                        return;
                    }
                    if (++tries >= max)
                    {
                        done = true; tick.Stop();
                        try { File.WriteAllText(Path.Combine(Paths.Data, "meta_page.txt"), wv.CoreWebView2.Source + "\n\n" + text); } catch { }
                        main.LogAdd("Meta Quest : aucun jeu reconnu sur " + wv.CoreWebView2.Source + " (page enregistrée dans meta_page.txt).");
                        tcs.TrySetResult(null); Close();
                    }
                }
                catch { }
            };
            tick.Start();
        }
        catch (Exception ex) { main.LogAdd("Meta Quest (succès) : " + ex.Message); tcs.TrySetResult(null); Close(); }
    }
}
