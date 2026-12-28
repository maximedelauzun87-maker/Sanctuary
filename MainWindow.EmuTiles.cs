using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres Émulation : une vignette par console (PS3, dossier des ROM, PS1, PS2, PSP, SNES, N64, Wii) ; un clic ouvre ses réglages, un second clic les referme.</summary>
public partial class MainWindow
{
    string emuSel;
    readonly Dictionary<string, Border> emuTileBoxes = new();

    void EmuTiles_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not StackPanel host || host.Children.Count > 0) return;
        WrapPanel wp = null; string curBrand = null;
        var tiles = new List<(string Key, string Name, string Plat)> { ("ps3", "PS3", "PS3") };
        foreach (var d in Emulators.All.Where(x => EmuEnabled.Contains(x.Key))) tiles.Add((d.Key, d.Collection == "Wii" ? "Wii / GameCube" : d.Collection, d.Collection));
        var recent = new[] { "wiiu", "wii", "n64", "snes", "nes", "ps3", "ps2", "ps1", "dc", "saturn", "md", "sms", "pce", "neo", "arcade" };     // par marque (Nintendo, Sony, puis Sega), du plus récent au plus ancien
        tiles = tiles.OrderBy(t => { var i = Array.IndexOf(recent, t.Key); return i < 0 ? 99 : i; }).ToList();
        foreach (var (key, name, plat) in tiles)
        {
            var k = key;
            FrameworkElement icon;
            try { icon = plat.Length == 0 ? new TextBlock { Text = "📁", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center } : PlatformIcons.Create(plat, 34, (Brush)FindResource("TextBrush")); }
            catch { icon = new TextBlock { Text = "🎮", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center }; }
            icon.Margin = new Thickness(0); icon.HorizontalAlignment = HorizontalAlignment.Center;
            var label = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush"), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var emuName = key switch { "wii" => "Dolphin", "wiiu" => "Cemu", "n64" or "snes" or "md" or "sms" or "saturn" or "dc" or "nes" or "neo" or "pce" => "RetroArch", "ps3" => "RPCS3", "ps2" => "PCSX2", "ps1" => "DuckStation", "arcade" => "TeknoParrot", _ => "" };
            panel.Children.Add(icon); panel.Children.Add(label);
            if (emuName.Length > 0) panel.Children.Add(new TextBlock { Text = emuName, FontSize = 10.5, Foreground = (Brush)FindResource("MutedBrush"), TextAlignment = TextAlignment.Center });
            var brandName = key is "wii" or "wiiu" or "n64" or "snes" or "nes" ? "Nintendo" : key is "md" or "sms" or "saturn" or "dc" ? "Sega" : key == "pce" ? "NEC" : key == "neo" ? "SNK" : key == "arcade" ? "Arcade" : "Sony";
            if (brandName != curBrand)
            {
                curBrand = brandName;
                host.Children.Add(new TextBlock { Text = brandName.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(2, host.Children.Count == 0 ? 0 : 8, 0, 6) });
                wp = new WrapPanel();
                host.Children.Add(wp);
            }
            var tile = new Border
            {
                Width = 132, Height = 92, Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(12), Padding = new Thickness(8),
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = panel,
            };
            tile.MouseEnter += (_, _) => { if (emuSel != k) tile.BorderBrush = (Brush)FindResource("MutedBrush"); };
            tile.MouseLeave += (_, _) => { if (emuSel != k) tile.BorderBrush = (Brush)FindResource("LineBrush"); };
            tile.MouseLeftButtonUp += (_, _) => SelectEmu(emuSel == k ? null : k);
            emuTileBoxes[k] = tile;
            wp.Children.Add(tile);
        }
    }

    /// <summary>Logo choisi par toi : un fichier PNG, JPG ou ICO nommé comme la console (n64.png, dc.png, saturn.png, md.png, sms.png…) dans le dossier « logos » des données de Sanctuary.</summary>
    static System.Windows.Media.Imaging.BitmapImage CustomLogoFor(string key)
    {
        try
        {
            var dir = System.IO.Path.Combine(Paths.Data, "logos");
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".ico" })
            {
                var f = System.IO.Path.Combine(dir, key + ext);
                if (!System.IO.File.Exists(f)) continue;
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.UriSource = new Uri(f); bi.EndInit(); bi.Freeze();
                return bi;
            }
        }
        catch { }
        return null;
    }

    void OpenLogos_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = System.IO.Path.Combine(Paths.Data, "logos");
            System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex) { LogAdd("Dossier des logos : " + ex.Message); }
    }

    void SelectEmu(string key)
    {
        emuSel = key;
        LE_ps3.Visibility = key == "ps3" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var child in EmuPanel.Children.OfType<FrameworkElement>()) child.Visibility = child.Tag as string == key ? Visibility.Visible : Visibility.Collapsed;
        foreach (var kv in emuTileBoxes) kv.Value.BorderBrush = kv.Key == key ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineBrush");
    }
}
