using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres : un launcher par vignette ; un clic ouvre ses réglages (Steam, Epic, GOG…), un second clic les referme.</summary>
public partial class MainWindow
{
    static readonly (string Key, string Name, string Plat)[] LaunchTiles =
    {
        ("steam", "Steam", "Steam"), ("epic", "Epic Games", "Epic"), ("amazon", "Amazon Games", "Amazon"), ("gog", "GOG", "GOG"),
        ("ea", "EA App", "EA"), ("ubisoft", "Ubisoft Connect", "Ubisoft"), ("indiegala", "IndieGala", "IndieGala"), ("stove", "STOVE", "Stove"),
        ("rockstar", "Rockstar Games", "Rockstar"), ("recomp", "Recompilation", "Recompilation"), ("xbox", "Xbox PC", "Xbox"),
    };
    string launchSel;
    readonly Dictionary<string, Border> launchTileBoxes = new();

    void LauncherTiles_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not WrapPanel wp || wp.Children.Count > 0) return;
        foreach (var (key, name, plat) in LaunchTiles)
        {
            var k = key;
            FrameworkElement icon;
            try { icon = PlatformIcons.Create(plat, 34, (Brush)FindResource("TextBrush")); } catch { icon = new TextBlock { Text = "🚀", FontSize = 26 }; }
            icon.Margin = new Thickness(0); icon.HorizontalAlignment = HorizontalAlignment.Center;
            var label = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush"), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(icon); panel.Children.Add(label);
            var tile = new Border
            {
                Width = 132, Height = 92, Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(12), Padding = new Thickness(8),
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = panel,
            };
            tile.MouseEnter += (_, _) => { if (launchSel != k) tile.BorderBrush = (Brush)FindResource("MutedBrush"); };
            tile.MouseLeave += (_, _) => { if (launchSel != k) tile.BorderBrush = (Brush)FindResource("LineBrush"); };
            tile.MouseLeftButtonUp += (_, _) => SelectLauncher(launchSel == k ? null : k);
            launchTileBoxes[k] = tile;
            wp.Children.Add(tile);
        }
    }

    void SelectLauncher(string key)
    {
        launchSel = key;
        foreach (var (k, _, _) in LaunchTiles)
        {
            if (FindName("LP_" + k) is UIElement p) p.Visibility = k == key ? Visibility.Visible : Visibility.Collapsed;
            if (launchTileBoxes.TryGetValue(k, out var box)) box.BorderBrush = k == key ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineBrush");
        }
    }
}
