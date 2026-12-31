using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Page d'accueil au démarrage : horloge, derniers succès débloqués, jeux joués et ajoutés récemment.</summary>
public partial class MainWindow
{
    readonly TextBlock homeClock = new(), homeDate = new(), homeResumeTxt = new();
    Border homeResume; Game homeResumeGame; StackPanel homeRecentSec, homePlayedSec; int homeTab;
    readonly StackPanel homeAch = new() { Width = 400, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 40, 0) };
    readonly List<ScrollViewer> homeSvs = new();
    readonly StackPanel[] homeRows = { new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }, new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left } };
    readonly DispatcherTimer homeTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly List<Border> homeFrames = new();
    static readonly Brush HomeMuted = new SolidColorBrush(Color.FromRgb(190, 196, 212));

    void InitHome()
    {
        PageHome.Background = new RadialGradientBrush(new GradientStopCollection {
            new(Color.FromRgb(150, 158, 178), 0), new(Color.FromRgb(58, 66, 88), 0.32), new(Color.FromRgb(22, 27, 40), 0.65), new(Color.FromRgb(10, 13, 20), 1) })
            { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.75, RadiusY = 0.85 };
        PageHome.Children.Clear();
        BuildHomeBg();
        PageHome.RowDefinitions.Clear();
        PageHome.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        PageHome.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var ck = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 60, 0, 0) };
        // style « gaming » : police technique (Bahnschrift), heure en dégradé blanc → violet avec halo néon, date en capitales
        var gameFont = new FontFamily("Bahnschrift, Segoe UI");
        homeClock.FontFamily = gameFont; homeClock.FontSize = 124; homeClock.FontWeight = FontWeights.SemiBold; homeClock.HorizontalAlignment = HorizontalAlignment.Center;
        homeClock.Foreground = new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(90, 225, 255), 0), new(Color.FromRgb(170, 140, 255), 0.5), new(Color.FromRgb(255, 120, 200), 1) }, 0);          // néon : cyan → violet → rose
        homeClock.Effect = new DropShadowEffect { Color = Color.FromRgb(110, 150, 255), BlurRadius = 34, ShadowDepth = 0, Opacity = 0.7 };
        homeDate.FontFamily = gameFont; homeDate.FontSize = 17; homeDate.FontWeight = FontWeights.SemiBold; homeDate.Foreground = new SolidColorBrush(Color.FromRgb(150, 230, 255)); homeDate.HorizontalAlignment = HorizontalAlignment.Center; homeDate.Margin = new Thickness(0, -8, 0, 0);
        ck.Children.Add(homeClock); ck.Children.Add(homeDate);
        homeResumeTxt.FontFamily = gameFont; homeResumeTxt.FontSize = 17; homeResumeTxt.FontWeight = FontWeights.SemiBold; homeResumeTxt.Foreground = Brushes.White; homeResumeTxt.TextTrimming = TextTrimming.CharacterEllipsis; homeResumeTxt.MaxWidth = 520;
        homeResume = new Border { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(24), Padding = new Thickness(26, 10, 26, 11), Margin = new Thickness(0, 24, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand,
            Background = new LinearGradientBrush(Color.FromRgb(36, 150, 220), Color.FromRgb(124, 92, 255), 0), BorderBrush = new SolidColorBrush(Color.FromRgb(120, 225, 255)), BorderThickness = new Thickness(1.5),
            Effect = new DropShadowEffect { Color = Color.FromRgb(70, 170, 255), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.8 }, Child = homeResumeTxt };
        homeResume.MouseLeftButtonUp += (_, _) => { var g = homeResumeGame; if (g == null) return; try { if (!LaunchGame(g)) OpenDetail(g); } catch { OpenDetail(g); } };
        ck.Children.Add(homeResume);
        // deux onglets côte à côte : « Joués récemment » et « Ajouts récents » (une seule rangée de jaquettes, défilement horizontal)
        var tabsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        var tabBorders = new List<Border>();
        void PaintTabs()
        {
            for (int ti = 0; ti < tabBorders.Count; ti++)
                { tabBorders[ti].Background = ti == homeTab ? new LinearGradientBrush(Color.FromRgb(36, 150, 220), Color.FromRgb(124, 92, 255), 0) : new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)); tabBorders[ti].Effect = ti == homeTab ? new DropShadowEffect { Color = Color.FromRgb(70, 170, 255), BlurRadius = 16, ShadowDepth = 0, Opacity = 0.7 } : null; }
            if (homePlayedSec != null) homePlayedSec.Visibility = homeTab == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (homeRecentSec != null) homeRecentSec.Visibility = homeTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var (tabIdx, tabLabel) in new[] { (0, "🎮  Joués récemment"), (1, "🆕  Ajouts récents") })
        {
            var tabNo = tabIdx;
            var tb = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 7, 18, 8), Margin = new Thickness(6, 0, 6, 0), Cursor = Cursors.Hand,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = tabLabel.ToUpperInvariant(), FontFamily = gameFont, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
            tb.MouseLeftButtonUp += (_, _) => { homeTab = tabNo; PaintTabs(); };
            tabBorders.Add(tb); tabsRow.Children.Add(tb);
        }
        ck.Children.Add(tabsRow);
        PageHome.Children.Add(ck);
        ApplyHomeWallpaper(true);


        var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 30) };
        Grid.SetRow(rows, 1); PageHome.Children.Add(rows);
        string[] labels = { "Joués récemment", "Ajoutés récemment" };          // deux rangées : ce que je joue, et ce que j'ai ajouté en dernier
        for (int r = 0; r < 2; r++)
        {
            // une section = le titre à la verticale sur le côté gauche, puis la rangée de jaquettes
            var sec = new StackPanel { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };          // titre au-dessus de la rangée, l'ensemble centré
            var ttl = new TextBlock { Text = labels[r].ToUpperInvariant(), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = HomeMuted, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 2), Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8, Color = Colors.Black } };
            sec.Children.Add(ttl);
            if (r == 0) homePlayedSec = sec; else homeRecentSec = sec;
            sec.Visibility = r == homeTab ? Visibility.Visible : Visibility.Collapsed;          // un seul onglet visible à la fois
            ttl.Visibility = Visibility.Collapsed;          // le titre est déjà sur l'onglet
            var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = homeRows[r], Padding = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
            homeSvs.Add(sv);
            sv.PreviewMouseWheel += (_, e) => { sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta); e.Handled = true; };
            homeRows[r].HorizontalAlignment = HorizontalAlignment.Left;
            sec.Children.Add(sv);
            rows.Children.Add(sec);
        }
        PaintTabs();
        PageHome.SizeChanged += (_, _) => { ApplyHomeSize(); foreach (var v in homeSvs) v.MaxWidth = Math.Max(200, PageHome.ActualWidth - 56); };
        homeTimer.Tick += (_, _) => UpdateHomeClock();
        homeTimer.Start();
        UpdateHomeClock();
    }

    /// <summary>Adapte la taille des jaquettes à la hauteur disponible pour qu'elles ne soient jamais coupées en bas.</summary>
    void ApplyHomeSize()
    {
        double h = Math.Clamp(PageHome.ActualHeight - 470, 100, 270);
        foreach (var f in homeFrames) { f.Height = h; f.Width = h * 2 / 3; }
    }

    void UpdateHomeClock()
    {
        homeClock.Text = DateTime.Now.ToString("HH:mm");
        homeDate.Text = DateTime.Now.ToString("dddd d MMMM yyyy", new System.Globalization.CultureInfo("fr-FR")).ToUpperInvariant();
    }


    bool homeExoWarned;
    System.Windows.Threading.DispatcherTimer priceTimer;
    internal void OpenHomePage()
    {
        _ = CheckPriceAlertsAsync();
        if (priceTimer == null)
        {
            // Sanctuary reste ouvert (zone de notification) : on revérifie les prix bas de la liste de souhaits toutes les 3 h (la vérification elle-même n'a lieu que toutes les 12 h)
            priceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(3) };
            priceTimer.Tick += (s1, e1) => { var t = CheckPriceAlertsAsync(); };
            priceTimer.Start();
        }
        UpdateHomeClock();
        ApplyHomeWallpaper(true);
        List<Game> all; lock (lib.Lock) all = lib.Games.Values.Where(g => g.Status != "toplay" && !g.Hidden).ToList();
        var last = new Dictionary<string, double>(); int exoDated = 0;
        foreach (var a in achStore.AllGames)
            if (a.Last > 0)
            {
                var k = NormName(a.Name); if (!last.TryGetValue(k, out var v) || a.Last > v) last[k] = a.Last;
                var k2 = "~" + AchLoose(a.Name); if (!last.TryGetValue(k2, out var v2) || a.Last > v2) last[k2] = a.Last;          // même jeu écrit un peu autrement (™, édition, sous-titre)
                if (a.Source == "exo") exoDated++;
            }
        try { foreach (var xk in XboxLastDates()) { var kx = NormName(xk.Key); if (!last.TryGetValue(kx, out var xv) || xk.Value > xv) last[kx] = xk.Value; var kx2 = "~" + AchLoose(xk.Key); if (!last.TryGetValue(kx2, out var xv2) || xk.Value > xv2) last[kx2] = xk.Value; } } catch { }          // dernières parties lues chez Xbox (consoles Xbox réelles)
        _ = RefreshXboxLastAsync();
        // jeux RPCS3 (PS3) qui ne sont que dans la collection ou la liste RPCS3 : ils comptent aussi dans « Joués récemment »
        var haveIds = all.Select(g => g.Id).ToHashSet(); var emuPool = new List<Game>();
        try
        {
            foreach (var ec in colStore.Collections.Where(k => IsEmuName(k.Name) && EmuColActive(k)))
                foreach (var eg in ec.Games) if (haveIds.Add(eg.Id)) emuPool.Add(eg);
            foreach (var pg in Ps3Games()) if (haveIds.Add(pg.Id)) emuPool.Add(pg);
            foreach (var pe in ps3Cache.Entries.Where(x => x.Game == null)) { var lg = Ps3GameOfEntry(pe); if (lg != null && haveIds.Add(lg.Id)) emuPool.Add(lg); }
        }
        catch { }
        if (exoDated == 0 && !homeExoWarned) { homeExoWarned = true; LogAdd("Accueil : aucun jeu Exophase n'a de date de dernière partie (Exophase ne la fournit pas, ou la liste n'est pas encore lue)."); }
        var lastRun = cfg.LastPlayed ?? new();
        double LastOf(Game g) { double a = last.TryGetValue(NormName(g.Name), out var v) ? v : (last.TryGetValue("~" + AchLoose(g.Name), out var v3) ? v3 : 0.0); double b = lastRun.TryGetValue(g.Id.ToString(), out var w) ? w : 0.0; return Math.Max(a, b); }
        double HomeStamp(Game g) { double t0 = LastOf(g); if (t0 > 0) return t0; try { return g.Status == "playing" && !IsPc(g) && EmuEntryOf(g) == null ? 1.0 : 0.0; } catch { return 0.0; } }          // console réelle « En cours » sans date : après les jeux datés
        var played = all.Concat(emuPool).Where(g => !Ps3Ignored(g.Name)).Select(g => (G: g, T: HomeStamp(g))).Where(x => x.T > 0).OrderByDescending(x => x.T).ToList();
        var libIds = all.Select(x => x.Id).ToHashSet();
        string DupKey(Game dg) { string cs = null; try { cs = EmuConsoleOf(dg); } catch { } return NormName(Emulators.CleanName(dg.Name)) + "|" + (cs == null ? "" : "e"); }          // même ROM = même jeu, même s'il existe deux fiches
        played = played.Take(80).GroupBy(x => DupKey(x.G)).Select(gp => { var libOne = gp.FirstOrDefault(x => libIds.Contains(x.G.Id)); return (G: libOne.G ?? gp.First().G, T: gp.Max(x => x.T)); }).OrderByDescending(x => x.T).Take(10).ToList();          // un seul exemplaire par jeu dans « Joués récemment »
        if (played.Count == 0) played = all.Where(g => g.Status == "playing").Take(10).Select(g => (g, g.Added)).ToList();
        foreach (var pg0 in played) { try { ApplyLibStatus(pg0.G); } catch { } }          // seulement les 10 jeux affichés (avant : les 2 400 jeux de la bibliothèque, plusieurs secondes de blocage)
        FillHomeRow(0, played, played.Select(x => x.G).ToList());
        try
        {
            var recent = all.Where(g => g.Added > 1e9 && !Ps3Ignored(g.Name)).OrderByDescending(g => g.Added).GroupBy(g => NormName(g.Name)).Select(gp => gp.First()).Take(10).ToList();
            foreach (var rg in recent) { try { ApplyLibStatus(rg); } catch { } }
            FillHomeRow(1, recent.Select(g => (g, g.Added)).ToList(), recent);
        }
        catch { }
        ApplyHomeSize();
        try
        {
            homeResumeGame = played.Count > 0 ? played[0].G : null;
            if (homeResumeGame == null) homeResume.Visibility = Visibility.Collapsed;
            else
            {
                string rpt = null; try { rpt = PlayTimeText(homeResumeGame); } catch { }
                homeResumeTxt.Text = "▶  Reprendre · " + homeResumeGame.Name + (string.IsNullOrWhiteSpace(rpt) ? "" : "   ⏱ " + rpt);
                homeResume.Visibility = Visibility.Visible;
            }
        }
        catch { }
    }

    List<Game> homeRel; DateTime homeRelAt = DateTime.MinValue; bool homeRelBusy;
    sealed class HomeRelCache { public DateTime At { get; set; } public List<Game> Games { get; set; } }
    static string HomeRelFile => System.IO.Path.Combine(Paths.Data, "home_releases.json");
    /// <summary>Troisième rangée de l'accueil : les jeux qui sortent dans les 7 prochains jours (IGDB, les plus attendus d'abord).</summary>
    async Task LoadHomeReleasesAsync()
    {
        try
        {
            // affichage immédiat : la liste de la veille / du dernier lancement est relue sur le disque pendant que IGDB se met à jour
            if (homeRel == null)
            {
                var disk = Json.Read<HomeRelCache>(HomeRelFile);
                if (disk?.Games != null && disk.Games.Count > 0 && (DateTime.Now - disk.At).TotalDays < 3) { homeRel = disk.Games; homeRelAt = disk.At; if (page == "home") { FillHomeRow(1, homeRel.Select(g => (g, 0.0)), homeRel); ApplyHomeSize(); } }
            }
            if (homeRel != null && (DateTime.Now - homeRelAt).TotalHours < 3 && homeRelAt.Date == DateTime.Today) { FillHomeRow(1, homeRel.Select(g => (g, 0.0)), homeRel); ApplyHomeSize(); return; }
            if (homeRelBusy || !igdb.HasIgdb) return; homeRelBusy = true;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var list = await igdb.ReleasesAsync(DateTime.Today.ToString("yyyy-MM-dd", inv), DateTime.Today.AddDays(7).ToString("yyyy-MM-dd", inv), null);
            homeRel = list.Where(g => !string.IsNullOrWhiteSpace(g.Name)).Take(14).OrderBy(g => g.Released ?? "").ToList(); homeRelAt = DateTime.Now;
            try { Json.Write(HomeRelFile, new HomeRelCache { At = homeRelAt, Games = homeRel }); } catch { }
            if (page == "home") { FillHomeRow(1, homeRel.Select(g => (g, 0.0)), homeRel); ApplyHomeSize(); }
        }
        catch (Exception ex) { LogAdd("Accueil : sorties de la semaine : " + ex.Message); }
        finally { homeRelBusy = false; }
    }

    /// <summary>Pastille d'un jeu de « Ajouts récents » : « aujourd'hui », « hier » ou la date d'ajout.</summary>
    static string AddedBadge(double added)
    {
        var d = DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(added, Fr.Now)).LocalDateTime.Date;
        int days = (DateTime.Today - d).Days;
        if (days <= 0) return "aujourd'hui";
        if (days == 1) return "hier";
        return d.ToString(d.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", new System.Globalization.CultureInfo("fr-FR"));
    }

    void FillHomeRow(int r, IEnumerable<(Game G, double T)> items, List<Game> list)
    {
        homeRows[r].Children.Clear();
        homeFrames.RemoveAll(f => !homeRows.Where((_, i) => i != r).Any(sp => sp.Children.OfType<StackPanel>().Any(c => c.Children.Contains(f))));
        foreach (var (g, t) in items)
        {
            StartCover(g, CancellationToken.None);
            var img = new Image { Stretch = Stretch.UniformToFill, Source = g.Cover, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var wideBg = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed, Effect = new BlurEffect { Radius = 14 } };
            var wideShade = new System.Windows.Shapes.Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), Visibility = Visibility.Collapsed };
            void FitCover(System.Windows.Media.Imaging.BitmapSource s)
            {
                img.Source = s;
                bool wide = s != null && s.PixelHeight > 0 && (double)s.PixelWidth / s.PixelHeight > 0.8;
                img.Stretch = wide ? Stretch.Uniform : Stretch.UniformToFill;
                wideBg.Source = wide ? s : null;
                wideBg.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
                wideShade.Visibility = wideBg.Visibility;
            }
            FitCover(g.Cover);
            var gg = g;
            gg.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Game.Cover)) Dispatcher.BeginInvoke(() => FitCover(gg.Cover)); };
            var cap = new Border { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(4, 14, 4, 4),
                Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xE0, 0, 0, 0), 90),
                Child = new TextBlock { Text = g.Name + (r == 1 && g.Added > 1e9 ? "\nAjouté le " + DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(g.Added, Fr.Now)).LocalDateTime.ToString("d MMM yyyy", new System.Globalization.CultureInfo("fr-FR")) : ""), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxHeight = 46, TextTrimming = TextTrimming.CharacterEllipsis } };
            var frame = new Border { Width = 180, Height = 270, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(52, 58, 74)),
                Background = new SolidColorBrush(Color.FromRgb(30, 34, 46)), ClipToBounds = true, RenderTransformOrigin = new Point(0.5, 0.5), Cursor = Cursors.Hand,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 2, Opacity = 0.45 } };
            var gr = new Grid();
            // sans jaquette : le nom du jeu reste lisible derrière l'image
            gr.Children.Add(new TextBlock { Text = g.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HomeMuted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8), TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 100 });
            gr.Children.Add(wideBg);
            gr.Children.Add(wideShade);
            gr.Children.Add(img);
            // logos des plateformes (Steam, Epic, PlayStation 3…) sur la jaquette
            try { ApplyPlats(g); } catch { }
            var logos = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7, 0, 0, 7), IsHitTestVisible = false };
            var logoBox = logos;
            void FillLogos()
            {
                logos.Children.Clear();
                // comme dans la bibliothèque : une pastille ronde sombre par plateforme, en bas à gauche de la jaquette
                foreach (var pk in (gg.PlatKeys ?? new()).Take(4))
                    logos.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xBB, 0, 0, 0)), Height = 24, MinWidth = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(7, 0, 1, 0), Margin = new Thickness(0, 0, 4, 0),
                        Child = PlatformIcons.Create(pk, 14, Brushes.White) });
                logoBox.Visibility = logos.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            FillLogos();
            gg.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Game.PlatKeys)) Dispatcher.BeginInvoke(new Action(FillLogos)); };
            gr.Children.Add(logoBox);
            Border hoverBox = null;
            if (r == 0)          // au survol : nom, temps de jeu et bouton Reprendre
            {
                string hpt = null; try { hpt = PlayTimeText(gg); } catch { }
                var hinfo = new StackPanel();
                hinfo.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxHeight = 56, TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrWhiteSpace(hpt)) hinfo.Children.Add(new TextBlock { Text = "⏱ " + hpt, FontSize = 12, Foreground = HomeMuted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
                var hpill = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 6), Background = new SolidColorBrush(Color.FromRgb(124, 92, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = "▶  Reprendre", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White } };
                hpill.MouseLeftButtonUp += (_, e) => { e.Handled = true; try { if (!LaunchGame(gg)) OpenDetail(gg); } catch { } };
                hinfo.Children.Add(hpill);
                hoverBox = new Border { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(8, 34, 8, 36), Visibility = Visibility.Collapsed,
                    Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xF0, 0, 0, 0), 90), Child = hinfo };
                gr.Children.Add(hoverBox);
            }
            if (r == 1 && g.Added > 1e9)
                gr.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 7, 0), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3),
                    Background = new SolidColorBrush(Color.FromArgb(0xDD, 0x6d, 0x4a, 0xff)), IsHitTestVisible = false,
                    Child = new TextBlock { Text = AddedBadge(g.Added), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White } });      // date de sortie
            gr.SizeChanged += (_, e) => gr.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 11, 11);   // coins arrondis qui découpent l'image
            frame.Child = gr;
            if (hoverBox != null) { var hb = hoverBox; frame.MouseEnter += (_, _) => hb.Visibility = Visibility.Visible; frame.MouseLeave += (_, _) => hb.Visibility = Visibility.Collapsed; }
            frame.MouseEnter += (_, _) => { frame.BorderBrush = new SolidColorBrush(Color.FromRgb(150, 130, 255)); frame.RenderTransform = new ScaleTransform(1.06, 1.06); frame.Effect = new DropShadowEffect { Color = Color.FromRgb(124, 92, 255), BlurRadius = 22, ShadowDepth = 0, Opacity = 0.8 }; Panel.SetZIndex(frame, 5); };
            frame.MouseLeave += (_, _) => { frame.BorderBrush = new SolidColorBrush(Color.FromRgb(52, 58, 74)); frame.RenderTransform = Transform.Identity; frame.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 2, Opacity = 0.45 }; Panel.SetZIndex(frame, 0); };
            frame.MouseLeftButtonUp += (_, _) => OpenDetail(gg, list);
            var cell = new StackPanel { Margin = new Thickness(7, 0, 7, 0) };
            cell.Children.Add(frame);
            homeRows[r].Children.Add(cell); homeFrames.Add(frame);
        }
    }

}
