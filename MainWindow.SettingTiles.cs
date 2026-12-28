using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres Clés et services, Succès et trophées : une vignette par service ; un clic ouvre ses réglages, un second clic les referme.</summary>
public partial class MainWindow
{
    static readonly (string Key, string Name, string Plat, string Emoji)[] KeyTileDefs =
    {
        ("igdb", "IGDB / RAWG", "", "🗄"), ("sgdb", "SteamGridDB", "", "🖼"), ("trad", "Traduction", "", "🌐"),
    };
    static readonly (string Key, string Name, string Plat, string Emoji)[] AchTileDefs =
    {
        ("xbox", "Xbox", "Xbox", "🎮"), ("exo", "Exophase", "", "📊"), ("ra", "RetroAchievements", "", "🏆"), ("meta", "Meta Achievements", "Meta Quest 3", "🥽"),
    };
    string keySel, achSel;
    readonly Dictionary<string, Border> keyTileBoxes = new();
    readonly Dictionary<string, Border> achTileBoxes = new();

    void KeyTiles_Loaded(object sender, RoutedEventArgs e) => BuildSettingTiles(sender as WrapPanel, KeyTileDefs, keyTileBoxes, k => SelectSetting(k, KeyTileDefs, keyTileBoxes, ref keySel), () => keySel);
    void AchTiles_Loaded(object sender, RoutedEventArgs e) => BuildSettingTiles(sender as WrapPanel, AchTileDefs, achTileBoxes, k => SelectSetting(k, AchTileDefs, achTileBoxes, ref achSel), () => achSel);

    void BuildSettingTiles(WrapPanel wp, (string Key, string Name, string Plat, string Emoji)[] defs, Dictionary<string, Border> boxes, Action<string> select, Func<string> current)
    {
        if (wp == null || wp.Children.Count > 0) return;
        foreach (var (key, name, plat, emoji) in defs)
        {
            var k = key;
            FrameworkElement icon;
            try { icon = plat.Length == 0 ? new TextBlock { Text = emoji, FontSize = 26 } : PlatformIcons.Create(plat, 34, (Brush)FindResource("TextBrush")); }
            catch { icon = new TextBlock { Text = emoji, FontSize = 26 }; }
            icon.Margin = new Thickness(0); icon.HorizontalAlignment = HorizontalAlignment.Center;
            var label = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush"), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(icon); panel.Children.Add(label);
            var tile = new Border
            {
                Width = 132, Height = 92, Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(12), Padding = new Thickness(8),
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = panel,
            };
            tile.MouseEnter += (_, _) => { if (current() != k) tile.BorderBrush = (Brush)FindResource("MutedBrush"); };
            tile.MouseLeave += (_, _) => { if (current() != k) tile.BorderBrush = (Brush)FindResource("LineBrush"); };
            tile.MouseLeftButtonUp += (_, _) => select(current() == k ? null : k);
            boxes[k] = tile;
            wp.Children.Add(tile);
        }
    }

    void SelectSetting(string key, (string Key, string Name, string Plat, string Emoji)[] defs, Dictionary<string, Border> boxes, ref string sel)
    {
        sel = key;
        foreach (var d in defs)
            if (FindName("LK_" + d.Key) is FrameworkElement fe) fe.Visibility = d.Key == key ? Visibility.Visible : Visibility.Collapsed;
        foreach (var kv in boxes) kv.Value.BorderBrush = kv.Key == key ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineBrush");
    }
}
