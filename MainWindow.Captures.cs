using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public partial class MainWindow
{
    CapturesWindow capsWin;
    /// <summary>Ouvre les captures par-dessus le Big Picture (qui est au premier plan) : la fenêtre passe devant.</summary>
    internal void OpenCapturesOnTop()
    {
        Captures_Click(null, null);
        try { if (capsWin != null) { capsWin.Topmost = true; capsWin.Activate(); } } catch { }
    }

    void Captures_Click(object sender, RoutedEventArgs e)
    {
        if (capsWin != null) { try { capsWin.Activate(); return; } catch { } }
        capsWin = new CapturesWindow { Owner = this };
        capsWin.Closed += (_, _) => capsWin = null;
        capsWin.Show();
    }
}

/// <summary>Visionneuse des captures d'écran prises depuis l'overlay (dossier Captures), classées par jeu.</summary>
public class CapturesWindow : Window
{
    static string Dir => Path.Combine(Paths.Data, "Captures");
    readonly StackPanel list = new();
    readonly Grid root = new();
    readonly Image big = new() { Stretch = Stretch.Uniform, Margin = new Thickness(30) };
    readonly Grid viewer = new() { Background = new SolidColorBrush(Color.FromArgb(0xF0, 0, 0, 0)), Visibility = Visibility.Collapsed };
    readonly TextBlock bigInfo = new() { Foreground = Brushes.White, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) };
    List<FileInfo> files = new(); int cur = -1;

    public CapturesWindow()
    {
        Title = "Sanctuary : Captures"; Width = 1200; Height = 780; MinWidth = 700; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x14, 0x1E)); Foreground = Brushes.White; FontFamily = new FontFamily("Segoe UI");
        var bar = new DockPanel { Margin = new Thickness(16, 12, 16, 8) };
        var open = new Button { Content = "📂  Ouvrir le dossier", Padding = new Thickness(12, 6, 12, 6), Cursor = Cursors.Hand };
        open.Click += (_, _) => { try { Directory.CreateDirectory(Dir); Process.Start(new ProcessStartInfo(Dir) { UseShellExecute = true }); } catch { } };
        var refresh = new Button { Content = "⟳  Actualiser", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand };
        refresh.Click += (_, _) => Build();
        DockPanel.SetDock(open, Dock.Right); DockPanel.SetDock(refresh, Dock.Right);
        bar.Children.Add(open); bar.Children.Add(refresh);
        bar.Children.Add(new TextBlock { Text = "📸  Captures d'écran", FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16, 0, 16, 16) };
        var main = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); main.Children.Add(bar); main.Children.Add(scroll);
        viewer.Children.Add(big); viewer.Children.Add(bigInfo);
        viewer.MouseLeftButtonUp += (_, _) => viewer.Visibility = Visibility.Collapsed;
        root.Children.Add(main); root.Children.Add(viewer);
        Content = root;
        PreviewKeyDown += OnKey;
        Build();
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (viewer.Visibility != Visibility.Visible) { if (e.Key == Key.Escape) Close(); return; }
        if (e.Key == Key.Escape) viewer.Visibility = Visibility.Collapsed;
        else if (e.Key == Key.Right && cur < files.Count - 1) Show(cur + 1);
        else if (e.Key == Key.Left && cur > 0) Show(cur - 1);
        else if (e.Key == Key.Delete && cur >= 0)
        {
            var f = files[cur];
            if (MessageBox.Show(this, "Supprimer cette capture ?\n" + f.Name, "Sanctuary", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { f.Delete(); } catch { }
            viewer.Visibility = Visibility.Collapsed; Build();
        }
        e.Handled = true;
    }

    static BitmapImage Load(string path, int width)
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width > 0) bi.DecodePixelWidth = width;
        bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
        return bi;
    }

    void Show(int i)
    {
        if (i < 0 || i >= files.Count) return;
        cur = i;
        try { big.Source = Load(files[i].FullName, 0); } catch { big.Source = null; }
        bigInfo.Text = files[i].Name + "   ·   ← → : parcourir   ·   Suppr : supprimer   ·   Échap : fermer";
        viewer.Visibility = Visibility.Visible;
    }

    void Build()
    {
        list.Children.Clear();
        try { files = Directory.Exists(Dir) ? new DirectoryInfo(Dir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTime).Take(400).ToList() : new List<FileInfo>(); }
        catch { files = new List<FileInfo>(); }
        if (files.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "Aucune capture pour l'instant.\nPendant un jeu, ouvre l'overlay (bouton NVIDIA / Xbox) puis choisis « Capture d'écran ».", FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), Margin = new Thickness(0, 30, 0, 0) });
            return;
        }
        string GameOf(FileInfo f) { var m = Regex.Match(Path.GetFileNameWithoutExtension(f.Name), @"^(.*)_\d{8}_\d{6}$"); return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Autres"; }
        foreach (var grp in files.Select((f, i) => (f, i)).GroupBy(x => GameOf(x.f)).OrderByDescending(gp => gp.Max(x => x.f.LastWriteTime)))
        {
            list.Children.Add(new TextBlock { Text = grp.Key + "   (" + grp.Count() + ")", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xF0, 0xFF)), Margin = new Thickness(0, 14, 0, 8) });
            var wrap = new WrapPanel();
            foreach (var (f, idx) in grp)
            {
                var img = new Image { Stretch = Stretch.UniformToFill };
                var tile = new Border { Width = 280, Height = 158, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Brushes.Black, Cursor = Cursors.Hand, ToolTip = f.LastWriteTime.ToString("dd/MM/yyyy HH:mm"), Child = img };
                int k = idx; string path = f.FullName;
                tile.MouseLeftButtonUp += (_, _) => Show(k);
                Dispatcher.BeginInvoke(new Action(() => { try { img.Source = Load(path, 420); } catch { } }), System.Windows.Threading.DispatcherPriority.Background);
                wrap.Children.Add(tile);
            }
            list.Children.Add(wrap);
        }
    }
}
