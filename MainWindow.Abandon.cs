using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Section Abandonware : recherche de vieux jeux sur les grands catalogues (My Abandonware, Abandonware France, Abandonware Games, Old Games Download), dans le navigateur intégré. Rien n'est téléchargé sans ton clic.</summary>
public partial class MainWindow
{
    Button abanPauseBtn; Action abanPause, abanResume, abanStop; bool abanPaused;
    WebView2 abanWeb; TextBox abanBox; ProgressBar abanBar; TextBlock abanBarText; Border abanBarBox; bool abanInit; int abanSite;
    readonly List<Border> abanChips = new();
    static readonly (string Name, string Home, string Search)[] AbanSites =
    {
        ("My Abandonware", "https://www.myabandonware.com/", "https://www.myabandonware.com/search/q/{dash}"),
        ("Abandonware France", "https://www.abandonware-france.org/", "https://www.abandonware-france.org/ltf_abandon/ltf_listes_jeux.php?keywords={q}"),
        ("Abandonware Games", "https://abandonwaregames.net/", "https://abandonwaregames.net/search.php?q={plus}"),
        ("Old Games Download", "https://oldgamesdownload.com/", "https://oldgamesdownload.com/?s={q}"),
    };

    void OpenAbandonPage()
    {
        if (abanInit) return; abanInit = true;
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 14, 8) };
        for (int i = 0; i < AbanSites.Length; i++)
        {
            int ix = i;
            var chip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = AbanSites[i].Name, FontWeight = FontWeights.SemiBold, FontSize = 12 } };
            chip.MouseLeftButtonUp += (_, _) => { abanSite = ix; PaintAban(); AbanGo(); };
            abanChips.Add(chip); top.Children.Add(chip);
        }
        abanBox = new TextBox { Width = 300, Margin = new Thickness(14, 0, 6, 0), Padding = new Thickness(6, 4, 6, 4), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Nom du jeu à chercher sur le site choisi" };
        abanBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) AbanGo(); };
        var go = new Button { Content = "🔎  Chercher", Padding = new Thickness(14, 5, 14, 5) };
        go.Click += (_, _) => AbanGo();
        var back = new Button { Content = "◀", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(14, 0, 0, 0), ToolTip = "Page précédente" };
        back.Click += (_, _) => { try { if (abanWeb.CanGoBack) abanWeb.GoBack(); } catch { } };
        top.Children.Add(abanBox); top.Children.Add(go); top.Children.Add(back);

        abanWeb = new WebView2();
        var grid = PageAban;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // barre de progression des téléchargements (en bas de la section)
        abanBar = new ProgressBar { Height = 10, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 6, 0, 0), Foreground = Res("AccentBrush"), Background = Res("CardBrush"), BorderThickness = new Thickness(0) };
        abanBarText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        abanPauseBtn = new Button { Content = "⏸  Pause", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
        abanPauseBtn.Click += (_, _) => AbanTogglePause();
        var stopBtn = new Button { Content = "⏹  Arrêter", Padding = new Thickness(12, 3, 12, 3) };
        stopBtn.Click += (_, _) => abanStop?.Invoke();
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; btns.Children.Add(abanPauseBtn); btns.Children.Add(stopBtn);
        var head = new DockPanel(); DockPanel.SetDock(btns, Dock.Right); head.Children.Add(btns); head.Children.Add(abanBarText);
        var barPanel = new StackPanel(); barPanel.Children.Add(head); barPanel.Children.Add(abanBar);
        abanBarBox = new Border { Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x14, 0x18, 0x24)), Padding = new Thickness(16, 10, 16, 12), Visibility = Visibility.Collapsed, Child = barPanel };
        Grid.SetRow(abanBarBox, 2); grid.Children.Add(abanBarBox);
        Grid.SetRow(top, 0); grid.Children.Add(top);
        Grid.SetRow(abanWeb, 1); grid.Children.Add(abanWeb);
        PaintAban();
        StartAbanWatch();
        _ = AbanInitAsync();
    }

    void AbanTogglePause()
    {
        if (abanPaused) { abanPaused = false; abanPauseBtn.Content = "⏸  Pause"; abanResume?.Invoke(); }
        else { abanPaused = true; abanPauseBtn.Content = "▶  Reprendre"; abanPause?.Invoke(); }
    }

    void PaintAban()
    {
        for (int i = 0; i < abanChips.Count; i++)
        {
            bool on = i == abanSite;
            abanChips[i].Background = on ? Res("AccentBrush") : Res("CardBrush");
            ((TextBlock)abanChips[i].Child).Foreground = on ? Brushes.White : Res("MutedBrush");
        }
    }

    async Task AbanInitAsync()
    {
        try
        {
            var env = await WebEnv.GetAsync();
            await abanWeb.EnsureCoreWebView2Async(env);
            abanWeb.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; if (!AbanTryDownload(e.Uri)) abanWeb.CoreWebView2.Navigate(e.Uri); };
            abanWeb.CoreWebView2.NavigationStarting += (_, e) => { if (AbanTryDownload(e.Uri)) e.Cancel = true; };          // lien direct vers un fichier : Sanctuary le télécharge lui-même (pas de gestionnaire de téléchargement externe)
            abanWeb.CoreWebView2.DownloadStarting += AbanDownloadStarting;          // un jeu téléchargé arrive tout seul dans la bibliothèque
            AbanGo();
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
    }

    void AbanGo()
    {
        try
        {
            if (abanWeb?.CoreWebView2 == null) return;
            var q = (abanBox.Text ?? "").Trim(); var s = AbanSites[abanSite];
            string url = q.Length == 0 ? s.Home : s.Search
                .Replace("{dash}", Uri.EscapeDataString(q.ToLowerInvariant().Replace(' ', '-')))
                .Replace("{plus}", Uri.EscapeDataString(q).Replace("%20", "+"))
                .Replace("{q}", Uri.EscapeDataString(q));
            abanWeb.CoreWebView2.Navigate(url);
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
    }
}
