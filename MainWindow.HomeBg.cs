using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Fond d'écran de la page d'accueil : par défaut les images de tes jeux (changement en fondu), ou une image de ton choix, ou aucun.</summary>
public partial class MainWindow
{
    readonly Image homeBgA = new() { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
    readonly Image homeBgB = new() { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
    readonly DispatcherTimer homeBgTimer = new() { Interval = TimeSpan.FromSeconds(25) };
    bool homeBgFront; int homeBgLast = -1;
    readonly Random homeBgRnd = new();

    /// <summary>Ajoute au Grid de l'accueil les images de fond, un voile sombre (pour garder l'heure et les jaquettes lisibles) et le petit bouton 🖼.</summary>
    void BuildHomeBg()
    {
        var veil = new Border { IsHitTestVisible = false, Background = new LinearGradientBrush(new GradientStopCollection {
            new(Color.FromArgb(0x99, 8, 11, 20), 0), new(Color.FromArgb(0x66, 8, 11, 20), 0.3), new(Color.FromArgb(0xC8, 8, 11, 20), 0.58), new(Color.FromArgb(0xF2, 8, 11, 20), 0.82), new(Color.FromArgb(0xF8, 8, 11, 20), 1) }, 90) };          // plus sombre vers le bas : les jaquettes ressortent et la jointure du fond se fond
        foreach (var el in new UIElement[] { homeBgA, homeBgB, veil }) Grid.SetRowSpan(el, 2);
        PageHome.Children.Insert(0, veil); PageHome.Children.Insert(0, homeBgB); PageHome.Children.Insert(0, homeBgA);

        var menu = new ContextMenu();
        void Item(string text, Action act) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => act(); menu.Items.Add(mi); }
        Item("🎮  Images de mes jeux (automatique)", () => { cfg.HomeWallpaper = ""; cfg.Save(); ApplyHomeWallpaper(true); });
        Item("🌐  Fonds gaming en ligne (Wallhaven)", () => { cfg.HomeWallpaper = "web"; cfg.Save(); ApplyHomeWallpaper(true); });
        Item("🔗  Parcourir wallhaven.cc dans le navigateur", () => OpenUrl("https://wallhaven.cc/search?q=gaming&categories=100&purity=100&atleast=1920x1080&sorting=toplist"));
        Item("🖼  Choisir une image…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Fond d'écran de l'accueil", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (dlg.ShowDialog(this) == true) { cfg.HomeWallpaper = dlg.FileName; cfg.Save(); ApplyHomeWallpaper(true); }
        });
        Item("🚫  Aucun fond d'écran", () => { cfg.HomeWallpaper = "none"; cfg.Save(); ApplyHomeWallpaper(true); });
        var btn = new Button { Content = "🖼", ToolTip = "Fond d'écran de l'accueil", Width = 40, Height = 34, Margin = new Thickness(16, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.7, Cursor = System.Windows.Input.Cursors.Hand, ContextMenu = menu };
        btn.Click += (_, _) => { menu.PlacementTarget = btn; menu.IsOpen = true; };
        PageHome.Children.Add(btn);

        homeBgTimer.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized && PageHome.Visibility == Visibility.Visible) ApplyHomeWallpaper(false); };          // le fond ne change que si l'accueil est affiché
        homeBgTimer.Start();
    }

    void ApplyHomeWallpaper(bool force)
    {
        try
        {
            var mode = cfg.HomeWallpaper ?? "";
            if (mode == "none") { homeBgA.Opacity = 0; homeBgB.Opacity = 0; return; }
            ImageSource next = null;
            if (mode == "web")
            {
                if (page != "home" && !force) return;
                _ = Task.Run(async () =>
                {
                    var img = await WallhavenAsync();
                    if (img != null) await Dispatcher.InvokeAsync(() => SwapHomeBg(img));
                });
                return;
            }
            if (mode != "" && System.IO.File.Exists(mode))
            {
                if (!force && (homeBgA.Opacity > 0 || homeBgB.Opacity > 0)) return;      // image fixe : déjà posée
                var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(mode); bi.DecodePixelWidth = 1920; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze(); next = bi;
            }
            else
            {
                if (page != "home") return;      // pas de changement quand l'accueil n'est pas affiché
                List<Game> pool; lock (lib.Lock) pool = lib.Games.Values.Where(g => !g.Hidden && g.Status != "toplay").ToList();
                var ready = pool.Where(g => g.Landscape != null).ToList();
                if (ready.Count < 6) foreach (var g in pool.Where(g => g.Landscape == null && g.Cover == null).OrderBy(_ => homeBgRnd.Next()).Take(8)) StartCover(g, CancellationToken.None);      // charge quelques images pour les prochains passages
                if (ready.Count == 0) { homeBgTimer.Interval = TimeSpan.FromSeconds(4); return; }
                homeBgTimer.Interval = TimeSpan.FromSeconds(25);
                int i; do i = homeBgRnd.Next(ready.Count); while (ready.Count > 1 && i == homeBgLast); homeBgLast = i;
                next = ready[i].Landscape;
            }
            if (next == null) return;
            SwapHomeBg(next);
        }
        catch { }
    }

    void SwapHomeBg(ImageSource next)
    {
        var show = homeBgFront ? homeBgA : homeBgB; var hide = homeBgFront ? homeBgB : homeBgA; homeBgFront = !homeBgFront;
        show.Source = next;
        bool boot = false; try { boot = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds < 12; } catch { }
        if (boot || (hide.Opacity == 0 && show.Opacity == 0))      // premiers fonds du démarrage : posés d'un coup, sans fondu (plus d'accueil transparent)
        {
            hide.BeginAnimation(UIElement.OpacityProperty, null); show.BeginAnimation(UIElement.OpacityProperty, null);
            hide.Opacity = 0; show.Opacity = 1; return;
        }      // premier fond : posé d'un coup, sans fondu (plus d'accueil transparent au démarrage)
        show.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.4)));
        hide.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(hide.Opacity, 0, TimeSpan.FromSeconds(1.4)));
    }

    /// <summary>Fond gaming de wallhaven.cc (images sûres uniquement, 16:9, au moins Full HD) : de préférence un fond du nom d'un de tes jeux, sinon « gaming ». Gardé en cache sur le disque.</summary>
    async Task<ImageSource> WallhavenAsync()
    {
        try
        {
            string q = "gaming";
            List<string> names; lock (lib.Lock) names = lib.Games.Values.Where(g => !g.Hidden).Select(g => g.Name).ToList();
            if (names.Count > 0 && homeBgRnd.Next(3) != 0) q = names[homeBgRnd.Next(names.Count)];
            var url = "https://wallhaven.cc/api/v1/search?q=" + Uri.EscapeDataString(q) + "&categories=100&purity=100&atleast=1920x1080&ratios=16x9&sorting=relevance";
            var js = System.Text.Json.Nodes.JsonNode.Parse(await freeHttp.GetStringAsync(url));
            var arr = js?["data"] as System.Text.Json.Nodes.JsonArray;
            if (arr == null || arr.Count == 0 && q != "gaming")
            {
                js = System.Text.Json.Nodes.JsonNode.Parse(await freeHttp.GetStringAsync("https://wallhaven.cc/api/v1/search?q=gaming&categories=100&purity=100&atleast=1920x1080&ratios=16x9&sorting=toplist"));
                arr = js?["data"] as System.Text.Json.Nodes.JsonArray;
            }
            if (arr == null || arr.Count == 0) return null;
            var pick = arr[homeBgRnd.Next(Math.Min(arr.Count, 12))];
            var path = pick?["path"]?.ToString(); var id = pick?["id"]?.ToString();
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(id)) return null;
            var dir = System.IO.Path.Combine(Paths.Data, "wallpapers"); System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, id + System.IO.Path.GetExtension(path));
            if (!System.IO.File.Exists(file)) System.IO.File.WriteAllBytes(file, await freeHttp.GetByteArrayAsync(path));
            // on garde au plus 40 fonds sur le disque
            try { var old = new System.IO.DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastWriteTime).Skip(40); foreach (var f in old) f.Delete(); } catch { }
            return await Dispatcher.InvokeAsync(() =>
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(file); bi.DecodePixelWidth = 1920; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze(); return (ImageSource)bi;
            });
        }
        catch { return null; }
    }
}
