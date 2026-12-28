using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public partial class BigPictureWindow
{
    Grid capsPop, capsView; Border capsGridBox; WrapPanel capsWrap; Image capsBig; TextBlock capsInfo, capsTitle;
    bool capsOn, capsViewOn, capsDelAsk; int capIx, capCols = 4;
    readonly List<(Border Tile, FileInfo File)> capItems = new();

    /// <summary>Captures d'écran dans le style de Big Picture : grille de vignettes (◀▶▲▼), A plein écran, ◀▶ parcourir, X supprimer (2 fois), B retour.</summary>
    void ToggleCapturesPanel()
    {
        if (capsOn) { CloseCapturesPanel(); return; }
        if (capsPop == null)
        {
            capsTitle = new TextBlock { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 10) };
            capsWrap = new WrapPanel();
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = capsWrap };
            var hint = new TextBlock { Text = "◀ ▶ ▲ ▼ choisir    A : agrandir    B : fermer", FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            var dock = new DockPanel(); DockPanel.SetDock(capsTitle, Dock.Top); DockPanel.SetDock(hint, Dock.Bottom);
            dock.Children.Add(capsTitle); dock.Children.Add(hint); dock.Children.Add(sv);
            capsGridBox = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(22, 16, 22, 14), Margin = new Thickness(64, 100, 64, 36), Background = new SolidColorBrush(Color.FromArgb(0xF2, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), BorderThickness = new Thickness(1), Child = dock };
            capsBig = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(50, 40, 50, 70) };
            capsInfo = new TextBlock { Foreground = Brushes.White, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22) };
            capsView = new Grid { Background = new SolidColorBrush(Color.FromArgb(0xF6, 0, 0, 0)), Visibility = Visibility.Collapsed };
            capsView.Children.Add(capsBig); capsView.Children.Add(capsInfo);
            capsPop = new Grid { Visibility = Visibility.Collapsed };
            capsPop.Children.Add(capsGridBox); capsPop.Children.Add(capsView);
            Panel.SetZIndex(capsPop, 80);
            fRootGrid.Children.Add(capsPop);
        }
        FillCaptures();
        double w = Math.Max(600, fRootGrid.ActualWidth - 128 - 44 - 20); capCols = Math.Max(1, (int)(w / 262));
        capsPop.Visibility = Visibility.Visible; capsView.Visibility = Visibility.Collapsed; capsViewOn = false; capsOn = true; capIx = 0; CapsFocus();
        BigSound.Move();
    }

    void CloseCapturesPanel() { capsOn = false; capsViewOn = false; capsDelAsk = false; if (capsPop != null) capsPop.Visibility = Visibility.Collapsed; BigSound.Move(); }

    void FillCaptures()
    {
        capsWrap.Children.Clear(); capItems.Clear();
        var dir = Path.Combine(Paths.Data, "Captures");
        List<FileInfo> files;
        try { files = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTime).Take(300).ToList() : new List<FileInfo>(); } catch { files = new List<FileInfo>(); }
        capsTitle.Text = "📸  Captures d'écran" + (files.Count > 0 ? "   ·   " + files.Count : "");
        if (files.Count == 0)
        {
            capsWrap.Children.Add(new TextBlock { Text = "Aucune capture pour l'instant.\nPendant un jeu, ouvre l'overlay (bouton Xbox / NVIDIA) puis choisis « Capture d'écran ».", FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), Margin = new Thickness(4, 10, 0, 0) });
            return;
        }
        foreach (var f in files)
        {
            var img = new Image { Stretch = Stretch.UniformToFill };
            var cap = new TextBlock { Text = GameOfCapture(f), FontSize = 12, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 4, 8, 4) };
            var capBar = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Bottom, Child = cap };
            var g = new Grid(); g.Children.Add(img); g.Children.Add(capBar);
            var tile = new Border { Width = 250, Height = 141, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Background = Brushes.Black, ClipToBounds = true, Child = g, Cursor = Cursors.Hand };
            string path = f.FullName; int k = capItems.Count;
            tile.MouseLeftButtonUp += (_, _) => { capIx = k; CapsShow(k); };
            Dispatcher.BeginInvoke(new Action(() => { try { img.Source = LoadCap(path, 400); } catch { } }), System.Windows.Threading.DispatcherPriority.Background);
            capsWrap.Children.Add(tile); capItems.Add((tile, f));
        }
    }

    static string GameOfCapture(FileInfo f) { var m = Regex.Match(Path.GetFileNameWithoutExtension(f.Name), @"^(.*)_\d{8}_\d{6}$"); return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : f.LastWriteTime.ToString("dd/MM/yyyy HH:mm"); }

    static BitmapImage LoadCap(string path, int width)
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width > 0) bi.DecodePixelWidth = width;
        bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
        return bi;
    }

    void CapsFocus()
    {
        for (int i = 0; i < capItems.Count; i++)
        {
            bool on = i == capIx;
            capItems[i].Tile.BorderBrush = on ? FocusBrush : Brushes.Transparent;
            if (on && !capsViewOn) capItems[i].Tile.BringIntoView();
        }
    }

    void CapsMove(int dx, int dy)
    {
        if (capItems.Count == 0) return;
        if (capsViewOn) { if (dx != 0) CapsShow(Math.Clamp(capIx + dx, 0, capItems.Count - 1)); return; }
        int t = capIx + dx + dy * capCols;
        if (t < 0 || t >= capItems.Count) { if (dy > 0) t = capItems.Count - 1; else return; }
        capIx = t; BigSound.Move(); CapsFocus();
    }

    void CapsShow(int i)
    {
        if (i < 0 || i >= capItems.Count) return;
        capIx = i; capsDelAsk = false;
        try { capsBig.Source = LoadCap(capItems[i].File.FullName, 0); } catch { capsBig.Source = null; }
        capsInfo.Text = capItems[i].File.Name + "     ◀ ▶ parcourir     X : supprimer     B : retour";
        capsView.Visibility = Visibility.Visible; capsViewOn = true; CapsFocus(); BigSound.Move();
    }

    void CapsActivate() { if (capItems.Count == 0) { CloseCapturesPanel(); return; } if (!capsViewOn) CapsShow(capIx); }

    void CapsBack() { if (capsViewOn) { capsViewOn = false; capsDelAsk = false; capsView.Visibility = Visibility.Collapsed; CapsFocus(); BigSound.Move(); } else CloseCapturesPanel(); }

    void CapsDelete()
    {
        if (!capsViewOn || capIx < 0 || capIx >= capItems.Count) return;
        if (!capsDelAsk) { capsDelAsk = true; capsInfo.Text = "Supprimer cette capture ?     X : confirmer     B : annuler"; return; }
        try { capItems[capIx].File.Delete(); } catch { }
        capsViewOn = false; capsDelAsk = false; capsView.Visibility = Visibility.Collapsed;
        int keep = capIx; FillCaptures(); capIx = Math.Clamp(keep, 0, Math.Max(0, capItems.Count - 1)); CapsFocus();
    }
}
