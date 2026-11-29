using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Affiche la page « achievements » Exophase d'un jeu dans une fenêtre de Sanctuary (navigateur intégré, en français).</summary>
public class ExophaseViewWindow : Window
{
    readonly WebView2 wv = new();
    readonly List<string> urls;
    readonly string gameName;
    int idx;

    public ExophaseViewWindow(Window owner, AchGame g, List<string> urls)
    {
        this.urls = urls; gameName = g.Name;
        Owner = owner;
        Title = "Succès — " + g.Name;
        Width = 1100; Height = 800;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;      // plein écran
        Background = new SolidColorBrush(Color.FromRgb(0x1b, 0x28, 0x38));
        var bar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x20, 0x2d)), LastChildFill = true };
        var close = new Button { Content = "✕", Width = 40, Height = 34, FontSize = 16, Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(new TextBlock { Text = "🏆 " + g.Name + " — " + g.Detail, Foreground = new SolidColorBrush(Color.FromRgb(0xc7, 0xd5, 0xe0)), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(wv, 1);
        var neon = Color.FromRgb(0x00, 0xf0, 0xff);
        var glow = new System.Windows.Media.Effects.DropShadowEffect { Color = neon, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.9 };
        var title = new TextBlock { Text = "CHARGEMENT DES SUCCÈS", FontFamily = new FontFamily("Bahnschrift, Consolas, Segoe UI"), FontSize = 30, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(neon), Effect = glow, HorizontalAlignment = HorizontalAlignment.Center };
        var trophy = new TextBlock { Text = "🏆", FontSize = 64, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0xff, 0xc8, 0x00), BlurRadius = 30, ShadowDepth = 0, Opacity = 1 } };
        var game = new TextBlock { Text = g.Name.ToUpperInvariant(), FontFamily = new FontFamily("Bahnschrift, Consolas, Segoe UI"), FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(0xb3, 0x6b, 0xff)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 18) };
        var bar2 = new ProgressBar { IsIndeterminate = true, Width = 360, Height = 6, Foreground = new SolidColorBrush(neon), Background = new SolidColorBrush(Color.FromRgb(0x1f, 0x2a, 0x44)), BorderThickness = new Thickness(0), Effect = glow };
        var pulse = new System.Windows.Media.Animation.DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        title.BeginAnimation(OpacityProperty, pulse);
        var wait = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        wait.Children.Add(trophy); wait.Children.Add(title); wait.Children.Add(game); wait.Children.Add(bar2);
        var waitBg = new Grid { Background = new LinearGradientBrush(Color.FromRgb(0x0b, 0x0f, 0x1e), Color.FromRgb(0x1a, 0x0b, 0x2e), 45) };
        waitBg.Children.Add(wait);
        Grid.SetRow(waitBg, 1);
        wv.Visibility = Visibility.Hidden;      // la page n'est montrée qu'une fois nettoyée
        grid.Children.Add(bar); grid.Children.Add(waitBg); grid.Children.Add(wv);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Loaded += async (_, _) => await InitAsync();
    }

    // retire la barre du site, le bandeau du jeu et la barre de statistiques (XP…) : ne garde que la liste des succès
    internal const string Clean = @"(()=>{
const st=document.getElementById('rg-clean')||(document.head||document.documentElement).appendChild(Object.assign(document.createElement('style'),{id:'rg-clean'}));
st.textContent='header,nav,footer,.navbar,[class*=navbar],[class*=topbar],[id*=header],[id*=navbar]{display:none!important}body{padding-top:0!important;margin-top:0!important}';
const a=document.querySelector('a[href*=""/achievement/""]'); if(!a||!document.body) return;
const rx=/\bXP\b|gamerscore|\bniveau\b|\blevel\b|\brang\b|\brank\b|compl[ée]tion|completion|\bpoints?\b|trophées|\bplayers?\b|joueurs/i;
let n=a; for(let i=0;i<12&&n&&n!==document.body;i++){ let s=n.previousElementSibling; while(s){ if(s.id!=='rg-clean'&&!s.querySelector('h1')&&s.tagName!=='SCRIPT'&&s.tagName!=='STYLE'&&!s.querySelector('a[href*=""/achievement/""]')&&rx.test(s.innerText||'')) s.style.setProperty('display','none','important'); s=s.previousElementSibling; } n=n.parentElement; }
document.querySelectorAll('*').forEach(e=>{const k=getComputedStyle(e); if((k.position==='fixed'||k.position==='sticky')&&!e.contains(a)&&e.getBoundingClientRect().height<200&&e.getBoundingClientRect().top<150) e.style.setProperty('display','none','important');});
})()";

    async Task InitAsync()
    {
        try
        {
            var folder = Path.Combine(Paths.Data, "webview");
            Directory.CreateDirectory(folder);
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            // pages demandées en français
            wv.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            wv.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            wv.CoreWebView2.WebResourceRequested += (_, e) => e.Request.Headers.SetHeader("Accept-Language", "fr-FR,fr;q=0.9");
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            wv.CoreWebView2.NavigationCompleted += async (_, e) =>
            {
                // page introuvable → on essaie l'adresse suivante
                var t = await wv.CoreWebView2.ExecuteScriptAsync("document.title");
                if ((t.Contains("404") || t.Contains("Not Found", StringComparison.OrdinalIgnoreCase)) && idx + 1 < urls.Count)
                    wv.CoreWebView2.Navigate(urls[++idx]);
            };
            // appliqué dès la création de la page (toutes les 80 ms pendant 15 s) : la barre Exophase n'apparaît jamais
            await wv.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "(()=>{const t0=Date.now();const iv=setInterval(()=>{try{" + Clean + "}catch(e){} if(Date.now()-t0>15000)clearInterval(iv);},80);" +
                "const s=document.createElement('style');s.textContent='header,nav,footer,.navbar,[class*=navbar],[class*=topbar],[id*=header],[id*=navbar]{display:none!important}';(document.head||document.documentElement).appendChild(s);})()");
            // affichage dès que le contenu est nettoyé (sans attendre la fin du chargement complet), au plus tard après 2,5 s
            wv.CoreWebView2.DOMContentLoaded += async (_, _) =>
            {
                try { await wv.CoreWebView2.ExecuteScriptAsync(Clean); } catch { }
                await Task.Delay(3500);
                wv.Visibility = Visibility.Visible;
            };
            _ = Task.Delay(6000).ContinueWith(_ => Dispatcher.BeginInvoke(() => wv.Visibility = Visibility.Visible));
            wv.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                for (int i = 0; i < 6 && IsLoaded; i++) { await Task.Delay(i == 0 ? 500 : 1500); try { await wv.CoreWebView2.ExecuteScriptAsync(Clean.Replace("__GAME__", System.Text.Json.JsonSerializer.Serialize(gameName))); } catch { } }
            };
            wv.CoreWebView2.Navigate(urls[0]);
        }
        catch (Exception ex) { MessageBox.Show(this, "Affichage impossible : " + ex.Message, "Sanctuary"); Close(); }
    }
}
