using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Recherche d'images (Bing) dans un navigateur intégré : un clic sur une image renvoie son adresse.</summary>
public class ImageSearchWindow : Window
{
    readonly WebView2 wv = new();
    readonly TextBox query = new();
    readonly TextBlock info = new();
    public string Picked { get; private set; }

    public ImageSearchWindow(Window owner, string gameName)
    {
        Owner = owner; Title = "Trouver une jaquette";
        Width = 1100; Height = 760; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        query.Text = gameName + " jaquette cover";
        query.Padding = new Thickness(6, 5, 6, 5); query.Margin = new Thickness(0, 0, 8, 0);
        query.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        var go = new Button { Content = "🔎  Chercher", Padding = new Thickness(14, 5, 14, 5) };
        go.Click += (_, _) => Go();
        info.Text = "Cliquez sur l'image voulue : elle sera utilisée comme jaquette.";
        info.Margin = new Thickness(0, 6, 0, 0); info.FontSize = 12;
        info.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var top = new DockPanel { Margin = new Thickness(12, 12, 12, 6) };
        DockPanel.SetDock(go, Dock.Right);
        top.Children.Add(go);
        top.Children.Add(query);
        var head = new StackPanel();
        head.Children.Add(top);
        head.Children.Add(new Border { Margin = new Thickness(12, 0, 12, 8), Child = info });

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(head);
        Grid.SetRow(wv, 1);
        grid.Children.Add(wv);
        Content = grid;
        Loaded += async (_, _) => await InitAsync();
    }

    string Url() => "https://www.bing.com/images/search?q=" + Uri.EscapeDataString(query.Text)
                    + "&qft=+filterui:aspect-tall&form=IRFLTR&first=1";

    void Go() { if (wv.CoreWebView2 != null) wv.CoreWebView2.Navigate(Url()); }

    async Task InitAsync()
    {
        try
        {
            var folder = Path.Combine(Paths.Data, "webview");
            Directory.CreateDirectory(folder);
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            // un clic sur un résultat Bing renvoie l'adresse de l'image d'origine (attribut « m » → murl)
            await wv.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
document.addEventListener('click', function (e) {
  var a = e.target.closest ? e.target.closest('a.iusc') : null;
  if (!a) return;
  try {
    var m = JSON.parse(a.getAttribute('m'));
    if (m && m.murl) { e.preventDefault(); e.stopPropagation(); window.chrome.webview.postMessage(m.murl); }
  } catch (x) {}
}, true);");
            wv.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                var url = e.TryGetWebMessageAsString();
                if (!string.IsNullOrEmpty(url) && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    Picked = url;
                    DialogResult = true;
                }
            };
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            wv.CoreWebView2.Navigate(Url());
        }
        catch (WebView2RuntimeNotFoundException)
        {
            info.Text = "WebView2 est absent de Windows : installez « Microsoft Edge WebView2 Runtime ».";
        }
        catch (Exception ex) { info.Text = "Erreur : " + ex.Message; }
    }
}
