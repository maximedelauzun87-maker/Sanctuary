using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Choix d'une jaquette parmi celles de SteamGridDB (recherche par nom de jeu).</summary>
public class SgdbPickerWindow : Window
{
    readonly MainWindow main;
    readonly TextBox query = new();
    readonly TextBlock info = new();
    readonly WrapPanel grid = new();
    int token;
    public string Picked { get; private set; }

    public SgdbPickerWindow(Window owner, MainWindow main, string gameName)
    {
        this.main = main;
        Owner = owner; Title = "Jaquettes SteamGridDB";
        Width = 1000; Height = 760; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        query.Text = gameName; query.Padding = new Thickness(6, 5, 6, 5); query.Margin = new Thickness(0, 0, 8, 0);
        query.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = SearchAsync(); };
        var go = new Button { Content = "🔎  Chercher", Padding = new Thickness(14, 5, 14, 5) };
        go.Click += (_, _) => _ = SearchAsync();
        info.Margin = new Thickness(12, 0, 12, 8); info.FontSize = 12; info.TextWrapping = TextWrapping.Wrap;
        info.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var top = new DockPanel { Margin = new Thickness(12, 12, 12, 6) };
        DockPanel.SetDock(go, Dock.Right);
        top.Children.Add(go); top.Children.Add(query);
        var head = new StackPanel();
        head.Children.Add(top); head.Children.Add(info);

        grid.Margin = new Thickness(8);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(head);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = root;
        Loaded += (_, _) => _ = SearchAsync();
    }

    async Task SearchAsync()
    {
        int my = ++token;
        grid.Children.Clear();
        info.Text = "Recherche sur SteamGridDB…";
        try
        {
            var list = await main.Covers.SgdbCandidatesAsync(query.Text.Trim());
            if (my != token) return;
            if (list.Count == 0) { info.Text = "Aucune jaquette trouvée. Essayez un autre nom (en anglais de préférence) ou videz le nom pour élargir la recherche."; return; }
            info.Text = $"{list.Count} jaquette(s) : cliquez sur celle que vous voulez.";
            foreach (var (url, thumb, game) in list)
            {
                var img = new Image { Width = 170, Height = 255, Stretch = Stretch.UniformToFill };
                var card = new Border
                {
                    Margin = new Thickness(6), Cursor = Cursors.Hand, ToolTip = game, CornerRadius = new CornerRadius(6),
                    ClipToBounds = true, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = img,
                };
                card.MouseEnter += (_, _) => card.BorderBrush = (Brush)FindResource("AccentBrush");
                card.MouseLeave += (_, _) => card.BorderBrush = Brushes.Transparent;
                var u = url;
                card.MouseLeftButtonUp += (_, _) => { Picked = u; DialogResult = true; };
                grid.Children.Add(card);
                _ = LoadThumbAsync(img, thumb, my);
            }
        }
        catch (Exception ex) { if (my == token) info.Text = "✖ " + ex.Message; }
    }

    async Task LoadThumbAsync(Image img, string url, int my)
    {
        try
        {
            var bs = await main.Covers.ThumbAsync(url, 340);
            if (bs != null && my == token) img.Source = bs;
        }
        catch { }
    }
}
