using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Présentation unique des plateformes et émulateurs : même boîte pour tous les logos (taille identique, centrés), même tuile sur le bureau, même pastille dans le Big Picture.</summary>
static class PlatformTile
{
    /// <summary>Nom du logo de la console (et non celui de l'émulateur) pour un nom de collection, d'onglet ou d'émulateur.</summary>
    public static string ConsoleLogoName(string name)
    {
        var n = (name ?? "").ToLowerInvariant();
        bool R(string rx) => Regex.IsMatch(n, rx);
        if (R(@"gamecube|game cube")) return "GameCube";
        if (R(@"snes9x|^snes$|super nintendo|super famicom")) return "Super Nintendo";
        if (R(@"^rmg$|\brmg\b|^n64$|nintendo 64")) return "Nintendo 64";
        if (R(@"^dolphin$|^wii$")) return "Wii";
        if (R(@"duckstation")) return "PS1";
        if (R(@"pcsx2")) return "PS2";
        if (R(@"rpcs3")) return "PS3";
        return name;
    }

    /// <summary>Émulateur qui fait tourner la console, ou null (jeux PC, consoles sans émulateur).</summary>
    public static string EmulatorOf(string name)
    {
        var n = (name ?? "").ToLowerInvariant();
        bool R(string rx) => Regex.IsMatch(n, rx);
        if (R(@"gamecube|game cube|^wii$|dolphin")) return "Dolphin";
        if (R(@"snes|super nintendo|super famicom|\bn64\b|nintendo 64|\brmg\b|mega drive|genesis|master system|saturn|dreamcast|\bnes\b|neo[ -]?geo|pc engine|turbografx")) return "RetroArch";
        if (R(@"^ps ?1$|playstation ?1$|^playstation$|duckstation")) return "DuckStation";
        if (R(@"^ps ?2$|playstation ?2|pcsx2")) return "PCSX2";
        if (R(@"^ps ?3$|playstation ?3|rpcs3")) return "RPCS3";
        return null;
    }

    /// <summary>Logo dans une boîte de taille fixe : le logo est réduit ou agrandi pour tenir dedans, toujours centré, sans marge.</summary>
    public static FrameworkElement LogoBox(string logoName, double w, double h, Brush fill)
    {
        FrameworkElement el = null;
        try { el = PlatformIcons.Create(ConsoleLogoName(logoName), h, fill); } catch { }
        var box = new Grid { Width = w, Height = h };
        if (el != null)
        {
            el.Margin = new Thickness(0); el.HorizontalAlignment = HorizontalAlignment.Center; el.VerticalAlignment = VerticalAlignment.Center;
            box.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, MaxWidth = w, MaxHeight = h, Child = el });
        }
        return box;
    }

    /// <summary>Tuile de plateforme : logo en haut, nom de la console et nombre de jeux dessous ; pas d'infobulle.</summary>
    public static Border Make(string logoName, string label, int count, bool on, Func<string, Brush> res, double width = 116)
    {
        var text = res("TextBrush"); var muted = res("MutedBrush");
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        col.Children.Add(LogoBox(logoName, width - 28, 32, text));
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };          // le nom se coupe avec « … », le nombre reste toujours visible
        var nameTb = new TextBlock { Text = label, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(30, width - 20 - 8 * (count.ToString().Length + 1)), Foreground = on ? Brushes.White : muted, Margin = new Thickness(0, 0, 6, 0) };
        var countTb = new TextBlock { Text = count.ToString(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = on ? Brushes.White : text };
        line.Children.Add(nameTb); line.Children.Add(countTb);
        col.Children.Add(line);
        var tile = new Border
        {
            Width = width, CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 9, 6, 8), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Child = col,
            Background = on ? res("AccentBrush") : res("CardBrush"), BorderThickness = new Thickness(1.5), BorderBrush = on ? res("AccentBrush") : Brushes.Transparent,
        };
        tile.MouseEnter += (s1, e1) => { if (!on) tile.BorderBrush = res("AccentBrush"); };
        tile.MouseLeave += (s2, e2) => { if (!on) tile.BorderBrush = Brushes.Transparent; };
        return tile;
    }
}
