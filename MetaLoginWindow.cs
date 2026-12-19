using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Connexion à ton compte Meta : la page de tes achats numériques (meta.com) s'ouvre ; tu te connectes toi-même (la session est mémorisée), puis tes jeux sont lus et rangés dans la collection « Meta Quest 3 ». Aucun mot de passe ne passe par Sanctuary.</summary>
public class MetaLoginWindow : Window
{
    public const string OrdersUrl = "https://www.meta.com/my/orders/?order_type=digital_products&timeFilter=ALL_TIME";
    const string ScrollAndMore = @"(()=>{window.scrollTo(0,document.body.scrollHeight);for(const b of document.querySelectorAll('button,a,[role=button]')){const x=(b.innerText||'').trim();if(/^(voir plus|afficher plus|charger plus|load more|see more|show more)$/i.test(x)){b.click();}}return document.body.scrollHeight;})()";

    readonly WebView2 wv = new();
    readonly TextBlock info = new() { Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(14, 10, 14, 10), TextWrapping = TextWrapping.Wrap };
    readonly MainWindow main;
    bool done;

    public MetaLoginWindow(MainWindow main, bool silent = false)
    {
        this.main = main; if (!silent) { Owner = main; Topmost = true; }
        if (silent) { ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -32000; Top = -32000; ShowActivated = false; }
        Title = "Meta Quest — connexion à ton compte Meta";
        Width = 1100; Height = 780; if (!silent) WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (silent) Loaded += async (_, _) => { await Task.Delay(60000); if (!done) Close(); };          // lecture discrète : si Meta demande de se connecter, on abandonne
        Background = new SolidColorBrush(Color.FromRgb(0x0e, 0x13, 0x20));
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        info.Text = "Connecte-toi à ton compte Meta (la connexion se fait sur le site de Meta, Sanctuary ne voit pas ton mot de passe). Tes achats numériques sont ensuite lus tout seuls.";
        Grid.SetRow(info, 0); grid.Children.Add(info);
        Grid.SetRow(wv, 1); grid.Children.Add(wv);
        Content = grid;
        Loaded += async (_, _) => await InitAsync();
    }

    /// <summary>Rend durables les cookies de session Meta pour ne plus avoir à se reconnecter.</summary>
    async Task KeepSessionAsync()
    {
        try
        {
            var cm = wv.CoreWebView2?.CookieManager; if (cm == null) return;
            foreach (var c in await cm.GetCookiesAsync(null))
            {
                if (!(c.Domain.Contains("meta.com", StringComparison.OrdinalIgnoreCase) || c.Domain.Contains("facebook.com", StringComparison.OrdinalIgnoreCase) || c.Domain.Contains("oculus.com", StringComparison.OrdinalIgnoreCase)) || !c.IsSession) continue;
                c.Expires = DateTime.UtcNow.AddDays(60); cm.AddOrUpdateCookie(c);
            }
        }
        catch { }
    }

    async Task InitAsync()
    {
        try
        {
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            wv.CoreWebView2.Navigate(OrdersUrl);
            int tries = 0, lastLen = -1, stable = 0;
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            tick.Tick += async (_, _) =>
            {
                if (done) { tick.Stop(); return; }
                _ = KeepSessionAsync();
                try
                {
                    var src = wv.CoreWebView2.Source ?? "";
                    if (!src.Contains("/my/orders", StringComparison.OrdinalIgnoreCase)) { info.Text = "Connecte-toi à ton compte Meta, la lecture démarre ensuite toute seule."; return; }
                    info.Text = "Lecture de tes achats Meta…";
                    try { await wv.CoreWebView2.ExecuteScriptAsync(ScrollAndMore); } catch { }
                    var raw = await wv.CoreWebView2.ExecuteScriptAsync("document.body.innerText");
                    var text = System.Text.Json.JsonSerializer.Deserialize<string>(raw) ?? "";
                    var names = MainWindow.QuestParseNames(text);
                    tries++;
                    if (names.Count == 0)
                    {
                        if (tries == 8)
                        {
                            main.LogAdd("Meta : aucun achat reconnu sur " + src);
                            try { File.WriteAllText(Path.Combine(Paths.Data, "meta_page.txt"), text.Length > 20000 ? text.Substring(0, 20000) : text); } catch { }
                            info.Text = "Aucun jeu reconnu sur cette page. Si tu as des achats numériques, envoie le fichier meta_page.txt (dossier %APPDATA%\\Sanctuary) pour que je règle la lecture.";
                        }
                        return;
                    }
                    // la liste ne grandit plus pendant deux lectures de suite : tout est chargé
                    if (text.Length == lastLen) stable++; else { stable = 0; lastLen = text.Length; }
                    if (stable < 2 && tries < 12) return;
                    done = true; tick.Stop();
                    info.Text = $"{names.Count} jeux trouvés, recherche des fiches…";
                    var (total, added) = await main.QuestAddNamesAsync(names, "Meta (compte)");
                    try { File.WriteAllText(Path.Combine(Paths.Data, "quest_meta.ok"), DateTime.Now.ToString("s")); } catch { }
                    info.Text = $"✔ {total} jeux dans « Meta Quest 3 » ({added} nouveau(x) dans la bibliothèque). Fermeture…";
                    await Task.Delay(1800); Close();
                }
                catch { }
            };
            tick.Start();
            Closed += (_, _) => tick.Stop();
        }
        catch (Exception ex) { info.Text = "Impossible d'ouvrir la page : " + ex.Message; }
    }
}

public partial class MainWindow
{
    /// <summary>Lecture discrète de ton compte Meta au démarrage : seulement si tu t'es déjà connecté une fois, au plus une fois par jour.</summary>
    internal async Task QuestMetaAutoAsync()
    {
        try
        {
            var mark = Path.Combine(Paths.Data, "quest_meta.ok");
            if (!File.Exists(mark) || (DateTime.Now - File.GetLastWriteTime(mark)).TotalHours < 24) return;
            File.SetLastWriteTime(mark, DateTime.Now.AddHours(-23));          // un échec (déconnecté) ne relance pas la lecture à chaque démarrage
            var w = new MetaLoginWindow(this, true); w.Show();
            await Task.CompletedTask;
        }
        catch { }
    }

    void QuestMetaLogin_Click(object sender, RoutedEventArgs e)
    {
        try { var w = new MetaLoginWindow(this); w.Show(); }
        catch (Exception ex) { QuestSay("✖ " + ex.Message); }
    }
}
