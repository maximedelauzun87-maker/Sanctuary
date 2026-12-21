using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Petit navigateur intégré à Sanctuary (WebView2) : ouvre une adresse dans une fenêtre avec précédent, suivant, accueil et fermer.</summary>
public class WebPageWindow : Window
{
    readonly WebView2 wv = new();
    readonly string home;

    public WebPageWindow(Window owner, string title, string url)
    {
        home = url; Owner = owner; Title = title;
        Width = 1250; Height = 850; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0x20, 0x2d));
        var bar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x20, 0x2d)), Height = 38 };
        Button B(string t, Action a)
        {
            var b = new Button { Content = t, Width = 42, Margin = new Thickness(2, 3, 0, 3), FontSize = 15, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(0x2a, 0x3a, 0x50)), BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
            b.Click += (_, _) => a();
            return b;
        }
        var back = B("◀", () => { if (wv.CanGoBack) wv.GoBack(); });
        var fwd = B("▶", () => { if (wv.CanGoForward) wv.GoForward(); });
        var hm = B("⌂", () => { if (wv.CoreWebView2 != null) wv.CoreWebView2.Navigate(home); });
        var close = B("✕", () => Close());
        DockPanel.SetDock(back, Dock.Left); DockPanel.SetDock(fwd, Dock.Left); DockPanel.SetDock(hm, Dock.Left); DockPanel.SetDock(close, Dock.Right);
        var lbl = new TextBlock { Text = title, Foreground = new SolidColorBrush(Color.FromRgb(0xc7, 0xd5, 0xe0)), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(back); bar.Children.Add(fwd); bar.Children.Add(hm); bar.Children.Add(close); bar.Children.Add(lbl);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(wv, 1);
        grid.Children.Add(bar); grid.Children.Add(wv);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Loaded += async (_, _) =>
        {
            try
            {
                var env = await WebEnv.GetAsync();
                await wv.EnsureCoreWebView2Async(env);
                wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
                wv.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Navigateur intégré indisponible (WebView2) : " + ex.Message + "\nOuverture dans le navigateur.", "Sanctuary");
                MainWindow.OpenUrl(url); Close();
            }
        };
    }
}
