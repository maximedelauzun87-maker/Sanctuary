using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RAWGame;

public partial class MainWindow : Window
{
    static readonly (string Label, string Value)[] GenresList =
    {
        ("Tous les genres", null), ("Action", "action"), ("Aventure", "adventure"),
        ("RPG", "role-playing-games-rpg"), ("Stratégie", "strategy"), ("Tir", "shooter"),
        ("Indépendant", "indie"), ("Plateforme", "platformer"), ("Course", "racing"),
        ("Sport", "sports"), ("Simulation", "simulation"), ("Puzzle", "puzzle"),
        ("Combat", "fighting"), ("Arcade", "arcade"), ("Famille", "family"),
    };

    static readonly (string Label, string Value)[] PlatList =
    {
        ("Toutes plateformes", null), ("PC", "4"), ("PlayStation 5", "187"), ("PlayStation 4", "18"),
        ("Xbox Series X/S", "186"), ("Xbox One", "1"), ("Nintendo Switch", "7"), ("macOS", "5"),
        ("Linux", "6"), ("iOS", "3"), ("Android", "21"),
    };

    static readonly (string Label, string Value)[] SortList =
    {
        ("Populaires", "-added"), ("Mieux notés", "-rating"), ("Plus récents", "-released"), ("Nom (A-Z)", "name"),
    };

    static readonly string[] LibSortList =
    {
        "Nom (A → Z)", "Nom (Z → A)",
        "🏆 Classement : ma note (meilleure d'abord)", "🏆 Classement : note (meilleure d'abord)",
        "Ma note (moins bonne d'abord)",
        "Ajout récent", "Ajout ancien",
        "Sortie récente", "Sortie ancienne",
        "Statut",
    };
    static readonly string[] TopLabels = { "Tous", "Top 10", "Top 25", "Top 50", "Top 100" };
    static readonly int[] TopSteps = { 0, 10, 25, 50, 100 };
    static readonly double[] RawgSteps = { 0, 3.0, 3.5, 4.0, 4.5 };

    readonly Config cfg = Config.Load();
    readonly Library lib = Library.Load();
    readonly IgdbClient igdb;
    readonly CoverService covers;
    readonly ExophaseClient exo;
    readonly Rpcs3Client rpcs3;
    readonly List<string> logs = new();
    readonly ObservableCollection<Game> decGames = new();
    readonly ObservableCollection<Game> bibGames = new();
    readonly Dictionary<string, Button> navButtons = new();
    readonly Dictionary<string, Border> libChips = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(450) };

    CancellationTokenSource decCts = new();
    CancellationTokenSource bibCts = new();
    string page = "dec";
    string libFilter = "col";
    readonly Dictionary<string, HashSet<int>> colIdsCache = new();
    bool ready, syncing, decLoading, decMore;
    int decPage = 1, decToken;
    DetailWindow detail;
    readonly Translator translator;
    readonly Dictionary<string, string> genreMap = new();   // libellé français -> nom IGDB
    bool suppress;

    internal IgdbClient Igdb => igdb;
    internal Translator Translator => translator;
    internal ExophaseClient ExoClient => exo;
    AchSources achSources;
    /// <summary>Liste détaillée des succès d'un jeu (Steam, RetroAchievements ou RPCS3 selon sa plateforme).</summary>
    internal AchSources Sources => achSources ??= new AchSources(cfg, igdb, rpcs3, exo, LogAdd, ResolveAchAsync) { EpicHook = EpicAchievementsAsync };
    readonly Dictionary<string, (DateTime At, List<AchItem> Items)> achMem = new();
    /// <summary>Liste des succès d'un jeu, gardée en mémoire 10 minutes : rouvrir une fiche ne relit plus RetroAchievements / Exophase / Xbox à chaque fois (les trophées RPCS3, eux, sont toujours relus).</summary>
    internal async Task<List<AchItem>> LoadAchItemsAsync(AchGame g)
    {
        var k = g.Source + "|" + g.Name + "|" + g.Detail;
        if (g.Source != "rpcs3") lock (achMem) { if (achMem.TryGetValue(k, out var c) && DateTime.Now - c.At < TimeSpan.FromMinutes(10)) return c.Items; }
        var r = await Sources.GetAsync(g);
        if (g.Source != "rpcs3" && r != null && r.Count > 0) lock (achMem) achMem[k] = (DateTime.Now, r);
        return r;
    }
    internal void ForgetAchCache() { lock (achMem) achMem.Clear(); }

    /// <summary>Jeu émulé (PS1, PS2, PSP, SNES) : fiche RetroAchievements à chercher même si le jeu n'est pas encore dans ton compte RA ; null sinon (ou sans clé RA).</summary>
    /// <summary>Jeu de la collection « Xbox PC » absent d'Exophase : succès lus directement chez Xbox (OpenXBL), par son nom.</summary>
    internal AchGame XboxPcAchGame(Game g)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.XblKey) || g == null) return null;
            var gn = NormName(g.Name); if (gn.Length < 3) return null;
            bool inCol = colStore.Collections.Any(c => PlatformIcons.KeyOf(c.Name) == "xbox" && c.Name.IndexOf("PC", StringComparison.OrdinalIgnoreCase) >= 0 && c.Games.Any(x => x.Id == g.Id || NormName(x.Name) == gn));
            if (inCol) return new AchGame { Source = "xbox", Name = g.Name, Detail = "Xbox PC" };
            var xp = (g.Platforms ?? new()).Concat(g.PlatKeys ?? new()).Select(p => p ?? "").Where(p => PlatformIcons.KeyOf(p) == "xbox").ToList();          // jeu de console Xbox (One, Series, 360) absent d'Exophase : succès lus chez Xbox
            if (xp.Count > 0) return new AchGame { Source = "xbox", Name = g.Name, Detail = xp.Any(p => p.Contains("360")) ? "Xbox 360" : "Xbox" };
            return null;
        }
        catch { return null; }
    }

    internal AchGame RaEmuGame(Game g)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.RaUser) || string.IsNullOrWhiteSpace(cfg.RaKey)) return null;
            var ee = EmuEntryOf(g); if (ee == null) return null;
            var label = ee.Console switch { "ps2" => "PlayStation 2", "ps1" => "PlayStation", "psp" => "PlayStation Portable", "snes" => "Super Nintendo", "n64" => "Nintendo 64", "md" => "Mega Drive", "sms" => "Master System", "saturn" => "Saturn", "dc" => "Dreamcast", "wii" => "Wii", "nes" => "NES", "pce" => "PC Engine", _ => null };
            return label == null ? null : new AchGame { Source = "ra", Name = string.IsNullOrWhiteSpace(ee.Title) ? g.Name : ee.Title, Detail = "RetroAchievements · " + label };
        }
        catch { return null; }
    }
    internal string AchNote => achSources?.Note;
    internal Config Cfg => cfg;
    internal ExophaseClient Exo => exo;
    internal CoverService Covers => covers;
    internal AchStore AchData => achStore;

    public MainWindow()
    {
        InitializeComponent();
        Game.PlayTimeHook = g => PlayTimeText(g);          // le temps de jeu s'affiche sous chaque jeu de la bibliothèque
        LiveTimeChanged += lid => Dispatcher.BeginInvoke(new Action(() =>          // temps de jeu mis à jour : le temps sous la jaquette suit tout de suite (même valeur que la fiche)
        {
            try
            {
                foreach (var bg in bibGames.Where(x => x.Id == lid).ToList()) bg.RefreshSubtitle();
                lock (lib.Lock) { if (lib.Games.TryGetValue(lid.ToString(), out var lg)) lg.RefreshSubtitle(); }
            }
            catch { }
        }));

        igdb = new IgdbClient(cfg) { Log = LogAdd, NameOf = rid => { lock (lib.Lock) return lib.Games.Values.FirstOrDefault(lg => lg.Id == rid)?.Name; } };
        covers = new CoverService(igdb, cfg, LogAdd);
        exo = new ExophaseClient(cfg, LogAdd);
        rpcs3 = new Rpcs3Client(cfg, LogAdd);
        translator = new Translator(igdb, cfg, LogAdd);

        Fill(GenreBox, GenresList.Select(x => x.Label));
        Fill(PlatBox, PlatList.Select(x => x.Label));
        Fill(SortBox, SortList.Select(x => x.Label));
        Fill(LibSortBox, LibSortList);
        Fill(ColSortBox, ColSortList);
        Fill(FPlat, new[] { "Toutes plateformes" });
        Fill(FRankBy, new[] { "Aucun", "Selon ma note", "Selon la note publique" });
        Fill(FTop, TopLabels);
        Fill(FMine, new[] { "Toutes", "★ 1 et +", "★ 2 et +", "★ 3 et +", "★ 4 et +", "★ 5" });
        Fill(FRawg, new[] { "Toutes", "3,0 et +", "3,5 et +", "4,0 et +", "4,5 et +" });
        BuildSavedChips();
        DecItems.ItemsSource = decGames;
        BibItems.ItemsSource = bibGames;
        bibGames.CollectionChanged += (_, _) => { if (bibGames.Count > 0 && BibEmpty.Visibility == Visibility.Visible) BibEmpty.Visibility = Visibility.Collapsed; };          // le message « Aucun jeu ne correspond. » ne reste jamais sous des jaquettes affichées
        SyncLibZoom();

        Game.IsEmulated = g => Ps3EntryOf(g) != null || EmuEntryOf(g) != null;
        navButtons["dec"] = NavDec; navButtons["bib"] = NavBib;
        navButtons["home"] = NavHome; navButtons["sta"] = NavSta; navButtons["par"] = NavPar;
        navButtons["ps3"] = NavPs3; navButtons["ach"] = NavAch; navButtons["friends"] = NavFriends; navButtons["col"] = NavCol; navButtons["cal"] = NavCal; navButtons["free"] = NavFree;         InitDownloads();
        // agrandir / restaurer / redimensionner : redessin forcé et différé (évite l'affichage noir)
        var redrawT = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        redrawT.Tick += (_, _) =>
        {
            redrawT.Stop();
            try
            {
                UpdateLayout(); InvalidateVisual();
                if (Content is UIElement ce)
                {
                    ce.InvalidateMeasure(); ce.InvalidateArrange(); ce.InvalidateVisual(); ce.UpdateLayout();
                    var o = ce.Opacity; ce.Opacity = 0.999; ce.Dispatcher.BeginInvoke(new Action(() => ce.Opacity = o), System.Windows.Threading.DispatcherPriority.Render);      // force une nouvelle composition
                }
            }
            catch { }
        };
        void Redraw() { redrawT.Stop(); redrawT.Start(); }
        StateChanged += (_, _) => { Redraw(); };
        SizeChanged += (_, _) => Redraw();
        InitPages();
        InitHome();
        InitSharePad();
        InitAch();
        BuildLibChips();
        BuildGroupChips();
        BuildLetterBar();

        ApiKeyBox.Text = cfg.ApiKey;
        if (!string.IsNullOrEmpty(cfg.NilePath)) NileLabel.Text = cfg.NilePath;
        if (!string.IsNullOrEmpty(cfg.LegendaryPath)) LegendaryLabel.Text = cfg.LegendaryPath;
        if (!string.IsNullOrEmpty(cfg.GogdlPath)) GogLabel.Text = cfg.GogdlPath;
        InitGogComet();
        RefreshMusicSettings();
        SgdbBox.Text = cfg.SgdbKey;
        IgdbIdBox.Text = cfg.IgdbId; IgdbSecretBox.Text = cfg.IgdbSecret; IgdbFirstCheck.IsChecked = cfg.IgdbFirst;
        // identifiants IGDB : enregistrés dès qu'on quitte le champ (plus besoin du bouton)
        void SaveIgdb() { cfg.IgdbId = IgdbIdBox.Text.Trim(); cfg.IgdbSecret = IgdbSecretBox.Text.Trim(); cfg.IgdbFirst = IgdbFirstCheck.IsChecked == true; cfg.Save(); }
        XblKeyBox.LostFocus += (_, _) => { cfg.XblKey = XblKeyBox.Text.Trim(); cfg.Save(); };
        IgdbIdBox.LostFocus += (_, _) => SaveIgdb(); IgdbSecretBox.LostFocus += (_, _) => SaveIgdb();
        IgdbFirstCheck.Click += (_, _) => SaveIgdb();
        RawgKeyBox.Text = cfg.RawgKey; RawgKeyBox.LostFocus += (_, _) => { cfg.RawgKey = RawgKeyBox.Text.Trim(); cfg.Save(); };
        DeeplBox.Text = cfg.DeeplKey;
        SgdbFirstCheck.IsChecked = cfg.SgdbFirst;
        ExoBox.Text = cfg.ExophaseUser;
        Rpcs3Box.Text = cfg.Rpcs3Path; Rpcs3IsoBox.Text = cfg.Rpcs3IsoPath; RomBox.Text = cfg.RomRoot; BuildEmuPanel(); BuildPadRegs();
        XblKeyBox.Text = cfg.XblKey; SteamKeyBox.Text = cfg.SteamKey; SteamUserBox.Text = cfg.SteamUser; RaUserBox.Text = cfg.RaUser; RaKeyBox.Text = cfg.RaKey;
        DecHideOwned.IsChecked = cfg.HideOwned;
        TranslateCheck.IsChecked = cfg.Translate;
        InitInstallRoot(); cfg.PadCombo = 5; if (cfg.PadMask == 0) cfg.PadMask = 0x2020; PadComboBox.SelectedIndex = 5; PadRecordPs3Info.Text = "Pendant RPCS3 : " + PadMaskName(cfg.Ps3PadMask != 0 ? cfg.Ps3PadMask : 0x380) + "."; PadRecordInfo.Text = "Combinaison actuelle : " + PadMaskName(cfg.PadMask) + "."; MediaModeBox.SelectedIndex = cfg.MediaFull ? 1 : 0; cfg.RunInBackground = true; cfg.AutoStartWindows = true; RunBgCheck.IsChecked = true; AutoStartCheck.IsChecked = true;
        if (!cfg.AutoStartInit) { cfg.AutoStartInit = true; cfg.AutoStartWindows = true; cfg.Save(); }      // activé par défaut une première fois (décochable dans Paramètres)
        ApplyAutoStart(cfg.AutoStartWindows); AutoStartCheck.IsChecked = cfg.AutoStartWindows;
        InitTray(); InitParNav();
        MailBox.Text = cfg.User;
        cfg.Token = ""; cfg.AutoSync = false; cfg.Save();        // mode local : plus de synchronisation avec IGDB
        AutoSyncCheck.IsChecked = false;
        RefreshState();

        debounce.Tick += (_, _) => { debounce.Stop(); DecSearch(); };
        Closing += (_, _) => { lib.Save(); cfg.Save(); };
        Loaded += MainWindow_Loaded;
        ready = true;
        // plein écran sans petite fenêtre : la fenêtre naît à la taille de l'écran mais HORS de l'écran ; elle ne vient à l'écran, d'un seul coup, qu'une fois l'accueil dessiné
        try
        {
            WindowStartupLocation = WindowStartupLocation.Manual; MinWidth = 0; MinHeight = 0;
            Left = -32000; Top = -32000; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            fullscreen = true; filled = true; MaxBtn.Content = "❐"; cfg.Fullscreen = true;
        }
        catch { }
        StartRpcs3Watch(); SyncPs3Keys(); WiimotePad.Busy = () => GameRunningNow; WiimotePad.Start(); StartEmuCursorWatch();
        Dispatcher.BeginInvoke(new Action(() => { Ds4Refresh(); Ds4AutoLaunch(); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    static void Fill(ComboBox box, IEnumerable<string> items)
    {
        box.ItemsSource = items.ToList();
        box.SelectedIndex = 0;
    }

    // ------------------------------------------------------------------ plein écran
    bool fullscreen;
    internal static bool Veil;      // fenêtre gardée hors de l'écran tant que le cadre de démarrage est affiché
    /// <summary>Apparition de l'accueil : fondu + léger zoom arrière, pendant que le cadre de démarrage s'efface.</summary>
    internal void AnimateIn()
    {
        try
        {
            if (Content is not Grid g) return;
            var st = new System.Windows.Media.ScaleTransform(1.06, 1.06);
            g.RenderTransformOrigin = new Point(0.5, 0.5); g.RenderTransform = st; g.Opacity = 0;
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease };
            fade.Completed += (_, _) => { g.BeginAnimation(OpacityProperty, null); g.Opacity = 1; g.RenderTransform = null; };
            g.BeginAnimation(OpacityProperty, fade);
            var zoom = new System.Windows.Media.Animation.DoubleAnimation(1.06, 1, TimeSpan.FromMilliseconds(800)) { EasingFunction = ease };
            st.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoom); st.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoom);
        }
        catch { }
    }
    internal void Reveal() { Veil = false; try { if (fullscreen) FillScreen(true); Activate(); } catch { } }


    /// <summary>
    /// Agrandir = la fenêtre prend tout l'écran (ou la zone de travail) en REDIMENSIONNANT la fenêtre elle-même, sans passer par
    /// WindowState.Maximized : sur certains PC la fenêtre « maximisée » restait affichée en petit avec un fond noir autour.
    /// </summary>
    bool filled;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    /// <summary>Plein écran directement sur la fenêtre Windows (pixels réels de l'écran) : plus de petite fenêtre qui grandit ensuite, quel que soit le zoom d'affichage.</summary>
    void FillScreenNative()
    {
        try
        {
            if (!fullscreen) return;
            var h = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            var b = (Left < -20000 ? System.Windows.Forms.Screen.PrimaryScreen : System.Windows.Forms.Screen.FromHandle(h)).Bounds;
            SetWindowPos(h, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, 0x0004 | 0x0010);      // sans changer l'ordre, sans activer, sans afficher
        }
        catch { }
    }

    void FillScreen(bool coverTaskbar)
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            var scr = System.Windows.Forms.Screen.FromHandle(h);
            var r = coverTaskbar ? scr.Bounds : scr.WorkingArea;
            var d = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            MinWidth = 0; MinHeight = 0;
            Left = r.Left / d.DpiScaleX; Top = r.Top / d.DpiScaleY;
            Width = r.Width / d.DpiScaleX; Height = r.Height / d.DpiScaleY;
            filled = true;
            MaxBtn.Content = "❐";
        }
        catch { WindowState = WindowState.Maximized; filled = true; MaxBtn.Content = "❐"; }
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    /// <summary>Agrandir : plein écran ; Restaurer : fenêtre redimensionnable et déplaçable (glisser la barre du haut).</summary>
    void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (filled || WindowState == WindowState.Maximized)
        {
            filled = false;
            if (fullscreen) { fullscreen = false; WindowStyle = WindowStyle.SingleBorderWindow; cfg.Fullscreen = false; cfg.Save(); }      // on quitte le vrai plein écran
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Normal;
            MinWidth = 960; MinHeight = 620;
            Width = Math.Min(1300, SystemParameters.WorkArea.Width - 80); Height = Math.Min(820, SystemParameters.WorkArea.Height - 80);
            Left = (SystemParameters.WorkArea.Width - Width) / 2; Top = (SystemParameters.WorkArea.Height - Height) / 2;
            MaxBtn.Content = "▢";
        }
        else SetFullscreen(true);       // agrandir = vrai plein écran : sans cadre ni barre de titre, par-dessus la barre des tâches
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (WindowState == WindowState.Normal && !filled && e.GetPosition(this).Y < 56) { try { DragMove(); } catch { } }
    }

    void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        if (on)
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            FillScreen(true);                          // couvre aussi la barre des tâches
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            FillScreen(false);                         // reste agrandi, avec la barre de titre
        }
        cfg.Fullscreen = on;
        cfg.Save();
    }

    /// <summary>Enregistre (ou rétablit si null) les métadonnées éditées d'un jeu, les applique partout et rouvre sa fiche.</summary>
    /// <summary>Description en français d'un jeu (Steam en français puis Wikipédia) ; null si introuvable.</summary>
    readonly Dictionary<int, string> frDescMem = new();
    internal async Task<string> FrenchDescription(Game g)          // description française gardée en mémoire : plus de nouvelle recherche à chaque ouverture de la fiche
    {
        lock (frDescMem) { if (frDescMem.TryGetValue(g.Id, out var c)) return c; }
        var t = await MetaSources.FrenchDescAsync(Igdb.Http, g.Name, g.SteamApp);
        if (!string.IsNullOrWhiteSpace(t)) lock (frDescMem) frDescMem[g.Id] = t;
        return t;
    }

    readonly Dictionary<int, string> emuKept = new();          // jeux dont la ROM reste liée malgré une modification des métadonnées (chemin de la ROM)

    internal void SaveMeta(Game g, MetaEdit m, List<Game> navList, bool reopen = true)
    {
        string oldImage = g.Image;
        string oldCustom = MetaOverrides.Get(g.Id)?.Image;
        var romBefore = EmuEntryOf(g);          // la ROM reconnue avant la modification : elle ne doit pas se perdre (changement de jaquette…)
        MetaOverrides.Set(g.Id, m);
        void Fix(Game x)
        {
            if (m != null) MetaOverrides.Apply(x);
        }
        Fix(g);
        lock (lib.Lock) { if (lib.Games.TryGetValue(g.Id.ToString(), out var le)) { Fix(le); if (m == null) { /* retour aux données IGDB à la prochaine synchro */ } } }
        foreach (var c in colStore.Collections) foreach (var cg in c.Games.Where(x => x.Id == g.Id)) Fix(cg);
        ApplyLaunch(g);                                    // la cible choisie à la main rend le jeu « jouable »
        try
        {
            lock (emuOfCache) emuOfCache.Clear();
            if (romBefore != null && EmuEntryOf(g) == null)
            {
                LogAdd($"Fiche « {g.Name} » : la ROM {romBefore.Console.ToUpperInvariant()} « {System.IO.Path.GetFileName(romBefore.Path)} » n'est plus reconnue après l'enregistrement (plateformes : {string.Join(", ", g.Platforms ?? new List<string>())}) : liaison gardée.");
                emuKept[g.Id] = romBefore.Path; lock (emuOfCache) emuOfCache.Clear(); ApplyLaunch(g);
            }
        }
        catch { }
        lib.Save(); colStore.Save();
        if (g.Image != oldImage || (m?.Image ?? "") != (oldCustom ?? "") || m == null)
        {
            foreach (var suffix in new[] { "", ".land", ".lite", ".nopt" })
                try { System.IO.File.Delete(System.IO.Path.Combine(Paths.Cache, $"{g.Id}{suffix}.jpg")); } catch { }
            // toutes les copies du jeu (bibliothèque, collections, listes affichées) repartent de zéro, sinon l'ancienne jaquette reste en mémoire
            var copies = new List<Game> { g };
            lock (lib.Lock) { if (lib.Games.TryGetValue(g.Id.ToString(), out var le2)) copies.Add(le2); }
            foreach (var c in colStore.Collections) copies.AddRange(c.Games.Where(x => x.Id == g.Id));
            copies.AddRange(bibGames.Concat(colGames).Concat(decGames).Concat(calGames).Where(x => x.Id == g.Id));
            foreach (var x in copies.Distinct()) { x.Cover = null; x.Landscape = null; x.CoverChecked = false; if (m != null) MetaOverrides.Apply(x); }
            try { bigWin?.CoverChanged(g.Id); } catch { }          // le Big Picture change lui aussi de jaquette
        }
        RefreshLibrary();
        SetStatus(m == null
            ? $"« {g.Name} » : modifications retirées (les données IGDB reviennent à la prochaine lecture)."
            : $"« {g.Name} » : métadonnées enregistrées.");
        if (reopen) OpenDetail(g, navList);
    }

    void Quit_Click(object sender, RoutedEventArgs e) { if (cfg.RunInBackground) HideToTray(); else ExitApp(); }


    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Échap ne quitte plus le plein écran (on se retrouvait en fenêtre sans le vouloir) ; F11 bascule
        if (e.Key == Key.F11) { SetFullscreen(!fullscreen); e.Handled = true; }
    }

    async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Activated += MainWindow_Activated;
        try { ShowPage("home"); } catch { }      // l'accueil s'affiche tout de suite, en plein écran ; le nettoyage et le chargement viennent ensuite
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        if (!StartHidden) { if (StartCard.Active) StartCard.After = () => FillScreenNative(); else FillScreenNative(); }      // la fenêtre, déjà à la taille de l'écran, vient à l'écran d'un seul coup (après le petit cadre de démarrage)
        PurgeJunk();
        try { if (colStore.Collections.RemoveAll(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase)) > 0) { colStore.Updated = Fr.Now; colStore.Save(); } } catch { }          // la collection Abandonware n'existe plus (les jeux restent dans la bibliothèque)
        if (!cfg.DescIgdbMigrated) { try { MetaOverrides.ClearAutoDescriptions(); } catch { } cfg.DescIgdbMigrated = true; cfg.Save(); }
        DedupeLibrary();
        // sans identifiants IGDB : on part des launchers installés pour remplir la bibliothèque
        bool noKey = !igdb.HasIgdb;
        bool empty; lock (lib.Lock) empty = lib.Games.Count == 0;
        if (noKey || empty) await ImportFromLaunchers(true);
        OvRecoverPaused();          // jeu resté gelé par un overlay interrompu
        _ = Task.Delay(4000).ContinueWith(_ => Dispatcher.Invoke(() => { if (cfg.PadIsolation) _ = StartPadIsolationAsync(); else if (PadIsolation.HiddenConfigured) _ = PadIsolation.DisableAsync(); }));          // isolation de la manette : relancée au démarrage si elle est activée ; sinon, si la manette était restée cachée, elle est réaffichée
        FindLegendary(); FindNile(); FindGogdl(); _ = Task.Delay(9000).ContinueWith(_ => RefreshSteamPlayAsync()); _ = Task.Delay(50000).ContinueWith(_ => RockAutoScanAsync()); StartLiveTime(); _ = Task.Delay(15000).ContinueWith(_ => BackfillModesAsync()); _ = Task.Delay(20000).ContinueWith(_ => SyncUbiAsync(true)); _ = IndieAutoLoopAsync(); _ = Task.Delay(25000).ContinueWith(_ => XboxPcCheckAsync()); _ = Task.Delay(35000).ContinueWith(_ => Dispatcher.InvokeAsync(() => SyncStoveAsync(false))); _ = Task.Delay(4000).ContinueWith(_ => EmuScanAsync()); _ = Task.Delay(7000).ContinueWith(_ => ImportConsoleListsAsync()); _ = Task.Delay(30000).ContinueWith(_ => Dispatcher.InvokeAsync(StartContactWatch)); _ = Task.Delay(20000).ContinueWith(async _ => { PurgeSubscriptionCollections(); await XboxOwnedAutoAsync(); }); _ = Task.Delay(8000).ContinueWith(_ => FillRatingsAsync()); _ = Task.Delay(45000).ContinueWith(_ => BackfillDevelopersAsync()); if (ps3Cache.Entries.Count == 0) Dispatcher.BeginInvoke(new Action(() => _ = EnsurePs3ScanAsync()), System.Windows.Threading.DispatcherPriority.ApplicationIdle); _ = Task.Run(async () => { try { await MergeIsoEntriesAsync(); await Dispatcher.InvokeAsync(SyncRpcs3Collection); } catch { } });
        _ = Task.Delay(3000).ContinueWith(_ => StartupIsoScanAsync());
        _ = Task.Delay(30000).ContinueWith(_ => Dispatcher.InvokeAsync(async () => { try { await ImportFromLaunchers(true, "Xbox"); } catch (Exception ex) { LogAdd("Xbox (import installés) : " + ex.Message); } }));          // jeux Xbox installés : toujours ajoutés à la bibliothèque et à « Xbox PC »
        _ = Task.Delay(70000).ContinueWith(_ => Dispatcher.InvokeAsync(async () => { try { await BackfillVrSteamAsync(); await BackfillVrAsync(); } catch { } }));          // repère les jeux de réalité virtuelle
        _ = MetaAchStartupAsync();
        StartStallWatch();          // note dans le Journal les blocages de l'interface
        StartXboxAppAuto();          // lecture quotidienne de « Mes jeux » de l'app Xbox (PC inactif)
        _ = Task.Delay(4000).ContinueWith(_ => Dispatcher.Invoke(StartEmuWatch));      // jeux PS1 / PS2… déposés dans les dossiers de ROM : classés tout seuls
        _ = Task.Delay(9000).ContinueWith(async _ => { await RecompScanAsync(); });      // jeux PS3 (ISO / dossiers) : détectés dès le démarrage
        _ = AutoSyncGames(noKey || empty).ContinueWith(_ => Dispatcher.InvokeAsync(DedupeLibrary));      // launchers + Steam + Exophase : ajout et rangement automatiques, puis retrait des doublons
        if (noKey)
        {
            ShowPage("home");
            SetStatus("Mode local : tes jeux viennent de tes launchers. Les identifiants IGDB (Paramètres) ajoutent recherche, calendrier et fiches détaillées.");
            StartAchAuto();
            return;
        }
        ShowPage("home");
        if (PcOnlyLibrary()) { PlatBox.SelectedIndex = 1; CalPlat.SelectedIndex = 1; }     // bibliothèque 100 % PC : uniquement des jeux PC
        DecSearch();
        StartAchAuto();
        // synchro IGDB automatique toutes les 15 minutes (si activée dans Paramètres)
        syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        syncTimer.Tick += async (_, _) =>
        {
            if (cfg.AutoSync && !string.IsNullOrEmpty(cfg.Token) && !syncing) await DoSync();
        };
        syncTimer.Start();
        if (!string.IsNullOrEmpty(cfg.Token) && cfg.AutoSync)
            await DoSync();
    }

    // ------------------------------------------------------------------ utilitaires
    Brush Res(string key) => (Brush)FindResource(key);

    static Brush FromHex(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    internal void SetStatusText(string msg) => SetStatus(msg);

    void SetStatus(string msg) => StatusText.Text = msg;

    internal void LogAdd(string msg)
    {
        lock (logs)
        {
            logs.Add($"{DateTime.Now:HH:mm:ss} {msg}");
            if (logs.Count > 500) logs.RemoveRange(0, logs.Count - 500);
        }
    }

    void RefreshState()
    {
        StateText.Text = string.IsNullOrEmpty(cfg.Token)
            ? "Non connecté"
            : "Connecté : " + (string.IsNullOrEmpty(cfg.Pseudo) ? cfg.User : cfg.Pseudo);
        SyncInfo.Text = igdb.HasIgdb ? "Métadonnées : IGDB" : "IGDB non configuré (Paramètres)";
    }

    // jeux Steam installés (nom normalisé → appid), relus au plus toutes les 5 minutes
    Dictionary<string, int> steamInstalled = new();
    Dictionary<string, string> epicInstalled = new();
    List<(string Key, LaunchOption Opt)> otherInstalled = new();
    bool installedBusy;
    DateTime steamInstalledAt = DateTime.MinValue;

    /// <summary>Relit en arrière-plan les jeux installés (Steam, Epic, Ubisoft, EA, GOG, Amazon, Xbox), puis met à jour les jaquettes affichées.</summary>
    Task<(Dictionary<int, string> Steam, Dictionary<string, string> Epic, List<LaunchOption> Other)> scanTask;
    DateTime scanAt = DateTime.MinValue;

    /// <summary>Lecture des launchers faite une seule fois (Steam, Epic et les autres en parallèle), partagée par tout le démarrage pendant 45 s.</summary>
    internal Task<(Dictionary<int, string> Steam, Dictionary<string, string> Epic, List<LaunchOption> Other)> ScanLaunchers(bool force = false)
    {
        if (!force && scanTask != null && (DateTime.Now - scanAt).TotalSeconds < 45) return scanTask;
        scanAt = DateTime.Now;
        return scanTask = Task.Run(async () =>
        {
            var st = Task.Run(() => { try { return SteamLocal.Installed(LogAdd); } catch (Exception ex) { LogAdd("Steam : " + ex.Message); return new Dictionary<int, string>(); } });
            var ep = Task.Run(() => { try { return EpicLocal.Installed(LogAdd); } catch (Exception ex) { LogAdd("Epic : " + ex.Message); return new Dictionary<string, string>(); } });
            var ot = Task.Run(() => { try { return LauncherLocal.Installed(LogAdd); } catch (Exception ex) { LogAdd("Launchers : " + ex.Message); return new List<LaunchOption>(); } });
            return (await st, await ep, await ot);
        });
    }

    DateTime lastActivate = DateTime.MinValue;
    /// <summary>Au retour dans Sanctuary (après avoir installé un jeu dans un launcher) : nouvelle lecture des jeux installés.</summary>
    void MainWindow_Activated(object sender, EventArgs e)
    {
        if (!ready || (DateTime.Now - lastActivate).TotalSeconds < 90) return;
        lastActivate = DateTime.Now;
        _ = Task.Run(async () => { await ScanLaunchers(true); Dispatcher.Invoke(RefreshInstalled); });
    }

    internal async void RefreshInstalled()
    {
        if (installedBusy) return;
        installedBusy = true;
        try
        {
            var sc = await ScanLaunchers();
            var steam = sc.Steam.GroupBy(kv => NormName(kv.Value)).ToDictionary(x => x.Key, x => x.First().Key);
            var epic = sc.Epic.GroupBy(kv => NormName(kv.Key)).ToDictionary(x => x.Key, x => x.First().Value);
            var other = sc.Other.SelectMany(o => new[] { o.Name }.Concat(o.Aliases ?? new List<string>()).Select(nm => (NormName(nm), o))).Where(x => x.Item1.Length > 0).ToList();
            steamInstalled = steam; epicInstalled = epic; otherInstalled = other; steamInstalledAt = DateTime.Now;
            List<Game> libGames; lock (lib.Lock) libGames = lib.Games.Values.ToList();
            var todo = libGames.Concat(decGames).Concat(colGames).Concat(calGames).Concat(bibGames).Distinct().ToList();          // copie : la liste peut changer pendant les pauses
            int done = 0;
            foreach (var g in todo)
            {
                ApplyLaunch(g);
                if (++done % 40 == 0) await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);          // rend la main à l'interface régulièrement : plus de blocage en ouvrant un jeu
            }
        }
        catch (Exception ex) { LogAdd("Jeux installés : " + ex.Message); }
        finally { installedBusy = false; }
    }

    Dictionary<int, List<string>> platKeyMap;
    Dictionary<string, List<string>> platNameMap;          // même jeu sous un autre numéro (fiche locale / fiche IGDB) : reconnu par son nom
    string lastPlatDiag;
    internal void ApplyPlats(Game g)
    {
        if (platKeyMap == null)
        {
            platKeyMap = new(); platNameMap = new();
            foreach (var c in colStore.Collections)
            {
                if (PlatformIcons.KeyOf(c.Name) == "pad") continue;
                bool wiiCol = PlatformIcons.KeyOf(c.Name) == "wii";
                foreach (var x in c.Games)
                {
                    if (wiiCol && IsGcGame(x)) continue;          // un jeu GameCube n'a pas la pastille Wii
                    if (!platKeyMap.TryGetValue(x.Id, out var l)) platKeyMap[x.Id] = l = new();
                    if (!l.Any(n => PlatformIcons.KeyOf(n) == PlatformIcons.KeyOf(c.Name))) l.Add(c.Name);
                    var nk = NormName(x.Name);
                    if (nk.Length > 2 && FamilyOf(c.Name) != "Recompilation") { if (!platNameMap.TryGetValue(nk, out var ln)) platNameMap[nk] = ln = new(); if (!ln.Any(n => PlatformIcons.KeyOf(n) == PlatformIcons.KeyOf(c.Name))) ln.Add(c.Name); }
                }
            }
        }
        var list = platKeyMap.TryGetValue(g.Id, out var v) ? v : (platNameMap != null && platNameMap.TryGetValue(NormName(g.Name), out var vn) ? vn : new List<string>());
        if (IsGcGame(g)) list = list.Where(n => PlatformIcons.KeyOf(n) != "wii").ToList();          // jamais Wii + GameCube sur la même jaquette
        // fiche reconnue par le nom : seulement la console de SA ROM (GoldenEye N64 ne prend pas la pastille Wii du GoldenEye Wii)
        try
        {
            var ee0 = EmuEntryOf(g);
            if (ee0 != null) { var k0 = ee0.Console == "wii" && IsGameCubeFile(ee0.Path) ? "gc" : ee0.Console; list = list.Where(n => FamilyOf(n) != "Émulation" || PlatformIcons.KeyOf(n) == k0 || (EmuManual().TryGetValue("add:" + EmuColKey(n), out var ma0) && ma0.Contains(g.Id))).ToList(); }
        }
        catch { }
        // jeu d'émulation reconnu par son nom (fiche IGDB d'un autre numéro que celle de la collection) : logo de sa console quand même
        try
        {
            var ee = EmuEntryOf(g);
            string eeKey = ee == null ? null : (ee.Console == "wii" && IsGameCubeFile(ee.Path) ? "gc" : ee.Console);          // Dolphin : un jeu GameCube a la pastille GameCube, pas Wii
            if (ee != null && !list.Any(n => PlatformIcons.KeyOf(n) == eeKey) && !EmuManualRemoved(eeKey, g.Id))
            {
                var cn = colStore.Collections.FirstOrDefault(k => PlatformIcons.KeyOf(k.Name) == eeKey)?.Name;
                if (cn != null) { list = list.ToList(); list.Add(cn); }
            }
        }
        catch { }
        if (list.Any(n => n.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase)) && XboxCloudOk(g)) { list = list.ToList(); list.Add("Xbox Cloud"); }          // petit nuage : jouable avec Xbox Cloud Gaming
        // jeu Xbox PC installé (détecté par le launcher) : logo Xbox PC en bas à gauche de la jaquette
        if ((g.ExtraLaunch?.Any(o => o.Store == "Xbox") ?? false) && !list.Any(n => n.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase)))
        { list = list.ToList(); list.Add("Xbox PC"); }
        if (!g.PlatKeys.SequenceEqual(list)) g.PlatKeys = list;
    }

    internal void ApplyLaunch(Game g)
    {
        ApplyPlats(g);
        if ((DateTime.Now - steamInstalledAt).TotalMinutes > 5) { steamInstalledAt = DateTime.Now; RefreshInstalled(); }
        var n = NormName(g.Name);
        var nAnd = n.Replace("and", "");          // « & » / « and » : Conker: Live & Reloaded = Live and Reloaded
        bool Match(string k) => k == n || AchSources.ContainsSameGame(n, k) || AchSources.ContainsSameGame(k, n) || (nAnd.Length >= 6 && k.Replace("and", "") == nAnd);
        int id = steamInstalled.TryGetValue(n, out var a) ? a : 0;
        if (id == 0) foreach (var kv in steamInstalled) if (Match(kv.Key)) { id = kv.Value; break; }
        g.SteamLaunchId = id;
        string uri = epicInstalled.TryGetValue(n, out var eu) ? eu : null;
        if (uri == null) foreach (var kv in epicInstalled) if (Match(kv.Key)) { uri = kv.Value; break; }
        g.EpicLaunchUri = uri;
        var extra = otherInstalled.Where(o => Match(o.Key)).Select(o => o.Opt).Distinct().ToList();
        var mine = MetaOverrides.Get(g.Id)?.Target;          // cible choisie à la main dans « Éditer les métadonnées »
        if (!string.IsNullOrWhiteSpace(mine) && EmuEntryOf(g) != null) mine = null;          // jeu lancé par un émulateur (PCSX2, Dolphin…) : pas de bouton « CE PC » en plus
        if (!string.IsNullOrWhiteSpace(mine))
        {
            var t = mine.Trim().Trim('"');
            var low = t.ToLowerInvariant();
            var rpcsExe = Rpcs3Library.ExePath(cfg.Rpcs3Path);
            // cible PS3 (EBOOT.BIN, dossier PS3_GAME / jeu, .iso, .pkg) : lancée par RPCS3
            bool ps3 = rpcsExe != null && (low.EndsWith("eboot.bin") || low.Contains("ps3_game") || low.EndsWith(".iso") || low.EndsWith(".pkg") || low.EndsWith(".self")
                || (System.IO.Directory.Exists(t) && (System.IO.Directory.Exists(System.IO.Path.Combine(t, "PS3_GAME")) || System.IO.File.Exists(System.IO.Path.Combine(t, "USRDIR", "EBOOT.BIN")))));
            if (ps3) extra.Insert(0, new LaunchOption { Store = "RPCS3", Name = g.Name, Target = rpcsExe, WorkDir = System.IO.Path.GetDirectoryName(rpcsExe), Args = $"--no-gui \"{t}\"" });
            else extra.Insert(0, PersoOption(g.Name, mine.Trim()));
        }
        if (extra.Any(x => x.Store == "Perso") && (g.SteamLaunchId > 0 || g.EpicLaunchUri != null || Ps3EntryOf(g) != null || extra.Any(x => x.Store != "Perso")))
            extra.RemoveAll(x => x.Store == "Perso" && PersoStore(g, x.Target) == "CE PC");          // pas de bouton générique « CE PC » quand le jeu a déjà un autre moyen de se lancer
        g.ExtraLaunch = extra;
        if (extra.Any(o => o.Store == "Xbox")) ApplyPlats(g);
    }

    void CardPlay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not Game g) return;
        LaunchGame(g);
    }

    /// <summary>Lance le jeu par son application (Steam, Epic, Ubisoft…) ou par RPCS3 ; false si rien ne permet de le lancer.</summary>
    /// <summary>Lance un jeu Steam en réalité virtuelle (SteamVR). Renvoie false s'il n'est pas installé via Steam.</summary>
    internal bool LaunchVr(Game g)
    {
        if (g == null || g.SteamLaunchId <= 0) return false;
        LaunchSteamQuiet(g.SteamLaunchId, true);
        SetStatus($"▶ Lancement de « {g.Name} » en VR via Steam…");
        MarkPlayed(g);
        return true;
    }

    internal bool LaunchGame(Game g)
    {
        bool ok = LaunchGameCore(g);
        if (ok) MarkPlayed(g);
        return ok;
    }

    /// <summary>Jeu lancé ou nouveaux succès détectés : il passe automatiquement dans « En cours » (sauf s'il est déjà terminé).</summary>
    internal void MarkPlayingAuto(Game g, bool any = false)
    {
        try
        {
            bool changed = false;
            lock (lib.Lock)
            {
                if (any && !lib.Games.ContainsKey(g.Id.ToString()) && !lib.Tombstones.Contains(g.Id)) { var ne = g.CloneForLibrary(); ne.Status = "owned"; if (ne.Added <= 0) ne.Added = Fr.Now; ne.Dirty = true; lib.Games[g.Id.ToString()] = ne; }          // jeu lancé mais pas encore dans la bibliothèque : ajouté
            }
            lock (lib.Lock)
                if (lib.Games.TryGetValue(g.Id.ToString(), out var e) && e.Status != "playing" && e.Status != "dropped" && e.Status != "beat" && (any || string.IsNullOrEmpty(e.Status) || e.Status == "owned" || e.Status == "played"))
                { e.Status = "playing"; e.Dirty = true; changed = true; }
            if (changed) { g.Status = "playing"; lib.Save(); }
        }
        catch { }
    }

    bool launchFromBp; string launchPage; DetailWindow launchDetail;
    /// <summary>Retient d'où le jeu est lancé (Big Picture, page de la fenêtre principale, fiche du jeu ouverte) pour y revenir quand on quitte le jeu depuis l'overlay.</summary>
    void RememberLaunchUi()
    {
        try
        {
            launchFromBp = bigWin != null; launchPage = page;
            launchDetail = Application.Current.Windows.OfType<DetailWindow>().FirstOrDefault(w => w.IsVisible);
        }
        catch { }
    }

    /// <summary>Après « Quitter le jeu » dans l'overlay : retour à l'interface d'où le jeu a été lancé.</summary>
    internal void ReturnToLaunchUi()
    {
        try
        {
            if (launchFromBp) { if (bigWin == null) ToggleBigPicture(); else RefocusBigPicture(); return; }
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!string.IsNullOrEmpty(launchPage) && page != launchPage) ShowPage(launchPage);
            Activate(); Topmost = true; Topmost = false;
            var dw = launchDetail;
            if (dw != null && dw.IsLoaded) { if (dw.WindowState == WindowState.Minimized) dw.WindowState = WindowState.Normal; dw.Show(); dw.Activate(); }
        }
        catch { }
    }

    /// <summary>Note l'heure de lancement d'un jeu (onglet « Récents » du Big Picture).</summary>
    internal void MarkPlayed(Game g)
    {
        try { if (g == null) return; RememberLaunchUi(); MarkPlayingAuto(g, true); cfg.LastPlayed ??= new(); cfg.LastPlayed[g.Id.ToString()] = Fr.Now; cfg.Save(); StartPlayTracking(g); WatchBigPictureLaunch(); } catch { }
    }

    bool LaunchGameCore(Game g)
    {
        ApplyLaunch(g);
        StartSindenIfNeeded(g);
        if (g.SteamLaunchId > 0)
        {
            LaunchSteamQuiet(g.SteamLaunchId, g.Vr && g.VrOnly);      // Steam reste en arrière-plan ; jeu uniquement VR : SteamVR
            SetStatus($"▶ Lancement de « {g.Name} » via Steam…");
            return true;
        }
        if (!string.IsNullOrEmpty(g.EpicLaunchUri))
        {
            OpenUrl(g.EpicLaunchUri);
            SetStatus($"▶ Lancement de « {g.Name} » via Epic Games…");
            return true;
        }
        if (g.ExtraLaunch.Count > 0)
        {
            var o = g.ExtraLaunch[0];
            bool ok = o.Launch();
            SetStatus(ok ? $"▶ Lancement de « {g.Name} » ({o.Style.Label})…" : $"✖ Lancement impossible : {o.Target}");
            return ok;
        }
        if (EmuEntryOf(g) != null)
        {
            var eerr = LaunchEmu(g);
            SetStatus(eerr == null ? $"▶ Lancement de « {g.Name} »…" : "✖ " + eerr);
            return eerr == null;
        }
        if (Ps3EntryOf(g) != null && Rpcs3Ready)
        {
            var err = LaunchPs3(g);
            SetStatus(err == null ? $"▶ Lancement de « {g.Name} » avec RPCS3…" : "✖ " + err);
            return err == null;
        }
        return false;
    }

    HashSet<string> libNames; int libNamesCount = -1;

    internal void ApplyLibStatus(Game g)
    {
        ApplyLaunch(g);
        lock (lib.Lock)
        {
            if (lib.Games.TryGetValue(g.Id.ToString(), out var e))
            {
                g.Status = e.Status;
                g.MyRating = e.MyRating;
                g.InLib = true;
                g.OwnedText = "✔  POSSÉDÉ" + (string.IsNullOrEmpty(e.Status) ? "" : "  ·  " + Statuts.Label(e.Status).ToUpperInvariant());
            }
            else
            {
                // jeu importé d'un launcher sous un autre identifiant : on le reconnaît à son nom
                if (libNames == null || libNamesCount != lib.Games.Count)
                {
                    libNames = new HashSet<string>(); libNamesCount = lib.Games.Count;
                    foreach (var x in lib.Games.Values) { var n = NormName(x.Name); if (!string.IsNullOrEmpty(n)) libNames.Add(n); }
                }
                var nn = NormName(g.Name);
                if (!string.IsNullOrEmpty(nn) && libNames.Contains(nn)) g.InLib = true;
            }
        }
    }

    internal void StartCoverFor(Game g, CancellationToken ct) => StartCover(g, ct);

    void StartCover(Game g, CancellationToken ct)
    {
        if (g.Cover != null || g.CoverChecked) return;
        _ = LoadCoverAsync(g, ct);
    }

    async Task LoadCoverAsync(Game g, CancellationToken ct)
    {
        try { await covers.LoadAsync(g, ct); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogAdd($"Jaquette {g.Name} : {ex.Message}"); }
    }

    // ------------------------------------------------------------------ navigation
    void Nav_Click(object sender, RoutedEventArgs e) => ShowPage((string)((Button)sender).Tag, true);

    void BuildLibTabs()
    {
        LibTabsA.Visibility = LibTabsB.Visibility = LibTabsC.Visibility = Visibility.Collapsed;   // onglets Bibliothèque / Collections retirés
        return;
#pragma warning disable CS0162
        foreach (var panel in new[] { LibTabsA, LibTabsB, LibTabsC })
        {
            panel.Children.Clear();
            foreach (var (key, text) in new[] { ("bib", "📚  Ma bibliothèque"), ("col", "🗂  Collections") })
            {
                bool on = page == key;
                var t = new Border
                {
                    Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand,
                    Background = on ? Res("AccentBrush") : Res("CardBrush"),
                    Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") }
                };
                var k = key;
                t.MouseLeftButtonUp += (_, _) => { if (page != k) ShowPage(k); };
                panel.Children.Add(t);
            }
        }
#pragma warning restore CS0162
    }

    void ShowPage(string name, bool defer = false)
    {
        page = name;
        PageHome.Visibility = name == "home" ? Visibility.Visible : Visibility.Collapsed;
        PageDec.Visibility = name == "dec" ? Visibility.Visible : Visibility.Collapsed;
        PageBib.Visibility = name == "bib" ? Visibility.Visible : Visibility.Collapsed;
        PageSta.Visibility = name == "sta" ? Visibility.Visible : Visibility.Collapsed;
        PagePar.Visibility = name == "par" ? Visibility.Visible : Visibility.Collapsed;
        PageCon.Visibility = name == "con" ? Visibility.Visible : Visibility.Collapsed;
        PageCol.Visibility = name == "col" ? Visibility.Visible : Visibility.Collapsed;
        PageCal.Visibility = name == "cal" ? Visibility.Visible : Visibility.Collapsed;
        PageFree.Visibility = name == "free" ? Visibility.Visible : Visibility.Collapsed;
        PagePs3.Visibility = name == "ps3" ? Visibility.Visible : Visibility.Collapsed;
        PageAch.Visibility = name == "ach" ? Visibility.Visible : Visibility.Collapsed;
        PageFriends.Visibility = name == "friends" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (key, btn) in navButtons)
        {
            bool on = key == name;
            btn.Background = on ? Res("CardBrush") : Brushes.Transparent;
            btn.Foreground = on ? Res("TextBrush") : Res("MutedBrush");
        }
        BuildLibTabs();
        void BuildPage()
        {
        var swPage = System.Diagnostics.Stopwatch.StartNew();
        try {
        if (name == "bib") { libKind = ""; libBrand = ""; libStore = ""; LibPlats.Children.Clear(); LibConsoles.Children.Clear(); LibConsolesLabel.Visibility = Visibility.Collapsed; RefreshLibrary(); }
        else if (name == "home") OpenHomePage();
        else if (name == "sta") BuildStats();
        else if (name == "col") OpenCollectionsPage();
        else if (name == "con") BuildConsoles();
        else if (name == "cal") OpenCalendarPage();
        else if (name == "free") OpenFreePage();
        else if (name == "ach") OpenAchPage();
        else if (name == "friends") OpenFriendsPage();
        else if (name == "ps3") OpenPs3Page();
        else if (name == "par") { _ = XboxRefreshAsync(); EnsureEmuUpdateCard(); EnsurePadStyleCard(); EnsureGunCard(); EnsureEmuSaveCard(); EnsureAccesCard(); }
        } finally { if (swPage.ElapsedMilliseconds >= 150) logs.Add("Page « " + name + " » : " + swPage.ElapsedMilliseconds + " ms"); }          // seules les pages lentes sont notées dans le Journal
        }
        if (!defer) { BuildPage(); return; }
        Dispatcher.BeginInvoke(new Action(() => { if (page == name) BuildPage(); }), System.Windows.Threading.DispatcherPriority.Loaded);          // clic sur le menu : la page s'affiche tout de suite, son contenu se remplit juste après
    }

    internal Library Lib => lib;

    void RawgLink_Click(object sender, MouseButtonEventArgs e) => OpenUrl("https://igdb.io");

    static string FindVlc()
    {
        var candidates = new List<string>
        {
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC", "vlc.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VideoLAN", "VLC", "vlc.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "VideoLAN", "VLC", "vlc.exe"),
        };
        foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            try
            {
                using var k = root.OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
                var dir = k?.GetValue("InstallDir") as string;
                if (!string.IsNullOrEmpty(dir)) candidates.Insert(0, System.IO.Path.Combine(dir, "vlc.exe"));
            }
            catch { }
        }
        return candidates.FirstOrDefault(System.IO.File.Exists);
    }

    /// <summary>Lit une vidéo (bande-annonce) avec VLC ; false si VLC n'est pas installé.</summary>
    /// <summary>Adresse qui n'affiche que la vidéo (lecteur YouTube intégré), pas tout le site.</summary>
    internal static string VideoOnlyUrl(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:v=|youtu\.be/|/embed/)([\w-]{11})");
        return m.Success ? "https://www.youtube.com/embed/" + m.Groups[1].Value + "?autoplay=1&rel=0" : url;
    }


    internal static void OpenUrl(string url)
    {
        try
        {
            if (url.StartsWith("legendary://launch/", StringComparison.OrdinalIgnoreCase) && LegendaryExe != null)
            {
                Process.Start(new ProcessStartInfo(LegendaryExe, "launch " + url.Substring("legendary://launch/".Length)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = System.IO.Path.GetDirectoryName(LegendaryExe) });
                return;
            }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    internal static void OpenGamePage(Game g) =>
        OpenUrl("https://igdb.io/games/" + (string.IsNullOrEmpty(g.Slug) ? g.Id.ToString() : g.Slug));

    // ------------------------------------------------------------------ Découvrir
    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        debounce.Stop();
        debounce.Start();
    }

    void DecHide_Click(object sender, RoutedEventArgs e)
    {
        cfg.HideOwned = DecHideOwned.IsChecked == true;
        cfg.Save();
        if (ready) DecSearch();
    }

    void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready) DecSearch();
    }

    void DecScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (!ready || DecHome.Visibility == Visibility.Visible || e.VerticalChange == 0 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) return;
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 400)
            DecSearch(false);
    }

    async void DecSearch(bool reset = true)
    {
        if (!igdb.HasIgdb)
        {
            SetStatus("Ajoutez vos identifiants IGDB dans Paramètres.");
            return;
        }
        if (reset && IsDecHome()) { decToken++; ShowDecHome(); return; }      // aucune recherche : étagères d'accueil
        if (reset) { DiscHost.Visibility = Visibility.Collapsed; DecHome.Visibility = Visibility.Collapsed; DecItems.Visibility = Visibility.Visible; homeToken++; }
        if (reset)
        {
            decPage = 1; decMore = true; decToken++;
            decCts.Cancel(); decCts = new CancellationTokenSource();
            decGames.Clear();
            DecEmpty.Visibility = Visibility.Collapsed;
            DecScroll.ScrollToTop();
        }
        else if (decLoading || !decMore) return;

        decLoading = true;
        int tok = decToken, pg = decPage;
        var ct = decCts.Token;
        string q = SearchBox.Text.Trim();
        string genre = GenresList[Math.Max(0, GenreBox.SelectedIndex)].Value;
        string plat = PlatList[Math.Max(0, PlatBox.SelectedIndex)].Value;
        string order = SortList[Math.Max(0, SortBox.SelectedIndex)].Value;
        if (q.Length > 0 && order == "-added") order = "";      // pertinence quand on cherche
        SetStatus("Recherche…");
        bool hide = DecHideOwned.IsChecked == true;
        try
        {
            int added = 0, extra = 0, count = 0;
            while (true)
            {
                var (games, total, hasNext) = await igdb.SearchAsync(q, pg, order, genre, plat, decCompany);
                if (tok != decToken) return;
                count = total;
                foreach (var g in games)
                {
                    ApplyLibStatus(g); g.OwnedBadge = g.InLib;
                    if (hide && g.InLib && g.Status != "toplay") continue;   // déjà dans ma collection
                    decGames.Add(g);
                    StartCover(g, ct);
                    added++;
                }
                decMore = hasNext;
                decPage = pg + 1;
                // si presque tout a été masqué, on charge directement les pages suivantes
                if (!hide || added >= 12 || !hasNext || ++extra >= 6) break;
                pg++;
                SetStatus($"Recherche… ({decGames.Count} jeux que vous n'avez pas)");
            }
            DecEmpty.Visibility = decGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetStatus(hide ? $"{count:N0} jeux sur IGDB · ceux de votre bibliothèque sont masqués" : $"{count:N0} jeux");
        }
        catch (Exception ex)
        {
            if (tok == decToken) SetStatus($"Erreur IGDB : {ex.Message}");
        }
        finally
        {
            if (tok == decToken) decLoading = false;
        }
    }

    void Card_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is Game g)
        {
            if (bibGames.Contains(g) && (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || bibGames.Any(x => x.Selected))) { ToggleSelect(g); return; }          // Ctrl + clic (ou sélection en cours) : on coche au lieu d'ouvrir la fiche
            OpenDetail(g, ListOf(fe));
        }
    }

    /// <summary>Liste de jeux dans laquelle se trouve une carte (pour tourner les pages d'une fiche à l'autre).</summary>
    internal static List<Game> ListOf(DependencyObject d)
    {
        while (d != null)
        {
            if (d is ItemsControl ic && ic.ItemsSource is System.Collections.IEnumerable src)
                return src.OfType<Game>().ToList();
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>Fiches ouvertes avant la fiche actuelle (bouton « Retour »).</summary>
    internal readonly List<(Game Game, List<Game> List)> detailBack = new();

    internal void OpenDetail(Game g, List<Game> list = null, bool full = false, bool back = false)
    {
        if (detail != null && detail.IsLoaded)
        {
            if (!back && detail.CurrentGame != null && detail.CurrentGame.Id != g.Id) { detailBack.Add((detail.CurrentGame, detail.CurrentList)); if (detailBack.Count > 30) detailBack.RemoveAt(0); }
            detail.Close();
        }
        else if (!back) detailBack.Clear();          // fiche ouverte depuis une page : on repart d'un historique vide
        detail = new DetailWindow(this, g);
        detail.SetNav(list, full);
        detail.Show();
    }

    // ------------------------------------------------------------------ Bibliothèque
    // ---- séparation « jeux PC (lançables) » / « consoles (non lançables) »
    string libGroup = "any";
    readonly Dictionary<string, Border> groupChips = new();
    static bool IsPlatPc(string p) => p != null && System.Text.RegularExpressions.Regex.IsMatch(p, @"\bpc\b|windows|linux|\bmac|macos|steam", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    // jeu importé d'un launcher ou de Steam sans plateforme enregistrée (anciennes versions) : c'est un jeu PC
    static bool IsPc(Game g) => g.Platforms.Any(IsPlatPc) || (g.Platforms.Count == 0 && ((g.Slug ?? "").StartsWith("loc-") || g.SteamApp > 0));

    /// <summary>Vrai quand toute la bibliothèque est sur PC (aucune console) : Découvrir et Sorties se limitent alors aux jeux PC.</summary>
    bool PcOnlyLibrary()
    {
        List<Game> mine; lock (lib.Lock) mine = lib.Games.Values.Where(g => !g.Hidden && g.Status != "toplay").ToList();
        if (mine.Count == 0) return false;
        if (colStore.Collections.Any(c => c.Games.Count > 0 && FamilyOf(c.Name) is not ("PC" or "Recompilation"))) return false;
        return mine.All(g => g.Platforms.Count == 0 || IsPc(g));
    }

    void BuildGroupChips()
    {
        foreach (var key in new[] { "any", "pc", "console", "emu", "recomp" })
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(0, 0, 6, 2), Cursor = Cursors.Hand, Tag = key,
                Background = Res("CardBrush"), BorderThickness = new Thickness(0), BorderBrush = Brushes.Transparent,
                Child = new TextBlock { Foreground = Res("TextBrush"), FontSize = 13, FontWeight = FontWeights.SemiBold },
            };
            chip.MouseLeftButtonUp += (s, _) => { libGroup = (string)((Border)s).Tag; if (libGroup == "recomp") { var rscan = RecompScanAsync(); } var pv = suppress; suppress = true; try { FPlat.SelectedIndex = 0; } finally { suppress = pv; } RefreshLibrary(); };
            groupChips[key] = chip;
            LibGroups.Children.Add(chip);
        }
    }

    void BuildLibChips()
    {
        // ordre des cartes : Ma collection, Terminé, En cours, Joué, Pas joué, Non classé, Liste de souhaits, puis Ma collection
        var keys = new[] { "col", "owned", "playing", "played", "dropped", "beat", "toplay", "hidden" };
        foreach (var key in keys)
        {
            // carte de statut : gros nombre + libellé, liseré de la couleur du statut
            var card = new StackPanel { Orientation = Orientation.Horizontal };
            card.Children.Add(new TextBlock { FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            card.Children.Add(new TextBlock { FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 3, 12, 3),
                Margin = new Thickness(0, 0, 8, 4), Cursor = Cursors.Hand, Tag = key,
                Background = Res("CardBrush"), BorderThickness = new Thickness(0, 0, 0, 2),
                BorderBrush = key is "all" or "col" or "ps3" or "hidden" ? Res("AccentBrush") : FromHex(Statuts.Color(key)),
                Child = card,
            };
            chip.MouseLeftButtonUp += (s, _) =>
            {
                libFilter = (string)((Border)s).Tag;
                RefreshLibrary();
            };
            libChips[key] = chip;
            LibChips.Children.Add(chip);
        }
    }

    readonly DispatcherTimer libDebounce = new() { Interval = TimeSpan.FromMilliseconds(250) };
    bool libDebounceHooked;

    // ---- ordre alphabétique rapide + barre de lettres
    string libLetter = "";
    readonly Dictionary<string, Border> letterChips = new();

    static string Initial(string name)
    {
        var s = (name ?? "").TrimStart();
        if (s.Length == 0) return "#";
        var d = s.Normalize(System.Text.NormalizationForm.FormD)[0];       // É -> E
        var up = char.ToUpperInvariant(d);
        return up is >= 'A' and <= 'Z' ? up.ToString() : "#";
    }

    void BuildLetterBar()
    {
        foreach (var l in new[] { "#" }.Concat(Enumerable.Range('A', 26).Select(c => ((char)c).ToString())))
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 3, 3),
                Cursor = Cursors.Hand, Tag = l, Background = Res("CardBrush"),
                Child = new TextBlock { Text = l, FontSize = 12, Foreground = Res("TextBrush") },
            };
            chip.MouseLeftButtonUp += (s, _) =>
            {
                var letter = (string)((Border)s).Tag;
                libLetter = libLetter == letter ? "" : letter;      // second clic : retire le filtre
                RefreshLibrary();
            };
            letterChips[l] = chip;
            LetterBar.Children.Add(chip);
        }
    }

    bool zoomSync;
    /// <summary>Place la barre de zoom : 14 jeux par ligne à gauche, 2 à droite ; sans choix enregistré, la position de la taille normale.</summary>
    void SyncLibZoom()
    {
        try
        {
            int n = cfg.LibCols;
            if (n <= 0) { double avail = BibScroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 6; n = avail > 200 ? (int)Math.Round(avail / 196.0) : 6; }
            n = Math.Clamp(n, 2, 14);
            zoomSync = true; LibZoom.Value = 14 - n; zoomSync = false;
            LibZoomTxt.Text = n + " / ligne";
        }
        catch { zoomSync = false; }
    }
    /// <summary>Jeux par ligne : la liste est agrandie / réduite pour que le nombre choisi tienne exactement dans la largeur (chaque jaquette fait 196 px avec ses marges).</summary>
    void ApplyLibCols()
    {
        try
        {
            int n = cfg.LibCols;
            if (n <= 0) { BibItems.LayoutTransform = Transform.Identity; return; }
            double avail = BibScroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 6;
            if (avail < 200) return;
            double sc = Math.Clamp(avail / (n * 196.0), 0.3, 2.5);
            BibItems.LayoutTransform = new ScaleTransform(sc, sc);
        }
        catch { }
    }

    void LibZoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (zoomSync || !IsLoaded) return;
        int n = 14 - (int)Math.Round(LibZoom.Value);
        cfg.LibCols = n; cfg.Save(); LibZoomTxt.Text = n + " / ligne";
        ApplyLibCols();
    }

    void BibScroll_SizeChanged(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) { ApplyLibCols(); if (cfg.LibCols <= 0) SyncLibZoom(); } }

    void AzToggle_Click(object sender, RoutedEventArgs e)
    {
        // bascule A → Z / Z → A (le tri passe sur « Nom »)
        LibSortBox.SelectedIndex = LibSortBox.SelectedIndex == 0 ? 1 : 0;
    }

    void LibSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (LibSearchHint != null) LibSearchHint.Visibility = string.IsNullOrEmpty(LibSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (!ready) return;
        if (!libDebounceHooked)
        {
            libDebounceHooked = true;
            libDebounce.Tick += (_, _) => { libDebounce.Stop(); RefreshLibrary(); };
        }
        libDebounce.Stop();
        libDebounce.Start();
    }

    void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var w = new AddGameWindow(this);
        w.Closed += (_, _) => { if (page == "bib") RefreshLibrary(); };
        w.Show();
    }

    void LibSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready) RefreshLibrary();
    }

    // ------------------------------------------------------------------ mes filtres
    FilterSpec CurrentFilter()
    {
        var f = new FilterSpec { Status = libFilter is "all" or "hidden" ? null : libFilter };   // "col" = hors liste de souhaits
        f.Sel = fSel.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        if (FPlat.SelectedIndex > 0) f.Platform = FPlat.SelectedItem as string;
        var selIds = LibSelectionIds();
        if (selIds != null) f.Extra = g => selIds.Contains(g.Id);
        if (int.TryParse(FYearFrom.Text.Trim(), out var y1)) f.YearFrom = y1;
        if (int.TryParse(FYearTo.Text.Trim(), out var y2)) f.YearTo = y2;
        f.MinMine = Math.Max(0, FMine.SelectedIndex);
        f.RankBy = Math.Max(0, FRankBy.SelectedIndex);
        f.TopN = TopSteps[Math.Clamp(FTop.SelectedIndex, 0, TopSteps.Length - 1)];
        f.MinRawg = RawgSteps[Math.Clamp(FRawg.SelectedIndex, 0, RawgSteps.Length - 1)];
        UpdateFilterBadge();
        return f;
    }

    /// <summary>Les listes de genres et de plateformes se construisent à partir des jeux de la bibliothèque.</summary>
    void RefreshFilterOptions(List<Game> all)
    {
        var prev = suppress;
        suppress = true;
        try
        {
            var keepPlat = FPlat.SelectedIndex > 0 ? FPlat.SelectedItem as string : null;
            var plats = new List<string> { "Toutes plateformes" };
            colIdsCache.Clear();
            FilterSpec.PlatformResolver = name =>
            {
                if (colIdsCache.TryGetValue(name, out var set)) return set;
                var c = colStore.Collections.FirstOrDefault(x => x.Shown == name || x.Name == name);
                set = c?.Games.Select(x => x.Id).ToHashSet();
                if (c != null && set != null && FamilyOf(c.Name) == "Émulation")          // collection d'émulation : les jeux de la bibliothèque de même nom comptent aussi (fiche IGDB d'un autre numéro)
                {
                    var nm = c.Games.Select(x => NormName(x.Name)).Where(x => x.Length > 2).ToHashSet();
                    lock (lib.Lock) { foreach (var lg in lib.Games.Values) if (nm.Contains(NormName(lg.Name)) && !SeparatedFromRom(lg)) set.Add(lg.Id); }
                }
                colIdsCache[name] = set;
                return set;
            };
            // plateformes = mes collections (PC, PlayStation, Xbox, Nintendo…), dans l'ordre de la section Collections
            var colNames = colStore.Collections.OrderBy(c => FamilyOrder(FamilyOf(c.Name))).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => c.Shown).ToList();
            plats.AddRange(colNames.Count > 0 ? colNames : all.SelectMany(x => x.Platforms).Distinct().OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase));
            string pSig = plats.Count + ":" + all.Count + ":" + colStore.Collections.Sum(c => c.Games.Count);
            if (pSig != fPlatMapSig)          // quelles collections contiennent chaque jeu : sert à la section « Plateformes » du panneau
            {
                fPlatMapSig = pSig; fPlatMap.Clear();
                foreach (var pn in plats.Skip(1))
                {
                    var pset = FilterSpec.PlatformResolver(pn); if (pset == null) continue;
                    foreach (var pid in pset) { if (!fPlatMap.TryGetValue(pid, out var pl)) fPlatMap[pid] = pl = new List<string>(); pl.Add(pn); }
                }
            }
            FPlat.ItemsSource = plats;
            FPlat.SelectedIndex = keepPlat == null ? 0 : Math.Max(0, plats.IndexOf(keepPlat));
        }
        finally { suppress = prev; }
        UpdateFilterSide(all);
    }

    void FilterToggle_Click(object sender, RoutedEventArgs e)
    {
        FilterPanel.Visibility = FilterPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (FilterPanel.Visibility == Visibility.Visible) { if (fSideDirty && fLastAll != null) UpdateFilterSide(fLastAll); RefreshFilterTimes(); var mt = BackfillModesAsync(); }          // relance la récupération des modes de jeu si elle s'était arrêtée
    }

    void FilterCtl_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready && !suppress) RefreshLibrary();
    }

    void FilterText_Changed(object sender, TextChangedEventArgs e)
    {
        if (ready && !suppress) RefreshLibrary();
    }

    void FilterReset_Click(object sender, RoutedEventArgs e)
    {
        suppress = true;
        try
        {
            libFilter = "col";
            fSel.Clear(); SyncFilterChecks(); FPlat.SelectedIndex = 0; libBrand = ""; libKind = ""; libStore = ""; libGroup = "any";
            FMine.SelectedIndex = 0; FRawg.SelectedIndex = 0;
            FRankBy.SelectedIndex = 0; FTop.SelectedIndex = 0;
            FYearFrom.Text = ""; FYearTo.Text = "";
        }
        finally { suppress = false; }
        RefreshLibrary();
    }

    void FilterSave_Click(object sender, RoutedEventArgs e)
    {
        var f = CurrentFilter();
        var name = Prompt("Enregistrer le filtre", "Nom du filtre :");
        if (name == null) return;
        f.Name = name;
        cfg.SavedFilters.RemoveAll(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
        cfg.SavedFilters.Add(f);
        cfg.Save();
        BuildSavedChips();
        SetStatus($"Filtre « {name} » enregistré.");
    }

    void BuildSavedChips()
    {
        SavedChips.Children.Clear();
        SavedChips.Visibility = cfg.SavedFilters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var f in cfg.SavedFilters.ToList())
        {
            var spec = f;
            var del = new TextBlock { Text = "  ✕", Foreground = Res("MutedBrush"), FontSize = 12, ToolTip = "Supprimer ce filtre" };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new TextBlock { Text = "⭐ " + spec.Name, Foreground = Res("TextBrush"), FontSize = 12 });
            panel.Children.Add(del);
            var chip = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand, Background = Res("CardBrush"), BorderBrush = Res("AccentBrush"),
                BorderThickness = new Thickness(1), Child = panel,
            };
            chip.MouseLeftButtonUp += (_, _) => ApplyFilter(spec);
            del.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                cfg.SavedFilters.Remove(spec);
                cfg.Save();
                BuildSavedChips();
            };
            SavedChips.Children.Add(chip);
        }
    }

    void ApplyFilter(FilterSpec s)
    {
        suppress = true;
        try
        {
            libFilter = string.IsNullOrEmpty(s.Status) ? "all" : s.Status;
            fSel.Clear();
            if (s.Sel != null) foreach (var kv in s.Sel) SelOf(kv.Key).UnionWith(kv.Value ?? new List<string>());
            if (!string.IsNullOrEmpty(s.Genre)) SelOf("genre").Add(s.Genre);
            SyncFilterChecks();
            SelectItem(FPlat, s.Platform);
            FYearFrom.Text = s.YearFrom?.ToString() ?? "";
            FYearTo.Text = s.YearTo?.ToString() ?? "";
            FMine.SelectedIndex = Math.Clamp(s.MinMine, 0, 5);
            FRankBy.SelectedIndex = Math.Clamp(s.RankBy, 0, 2);
            FTop.SelectedIndex = Math.Max(0, Array.IndexOf(TopSteps, s.TopN));
            FRawg.SelectedIndex = Math.Max(0, Array.IndexOf(RawgSteps, s.MinRawg));
        }
        finally { suppress = false; }
        FilterPanel.Visibility = Visibility.Visible;
        RefreshLibrary();
    }

    static void SelectItem(ComboBox box, string value)
    {
        var list = box.ItemsSource as List<string>;
        int i = value == null || list == null ? 0 : list.IndexOf(value);
        box.SelectedIndex = i < 0 ? 0 : i;
    }

    string Prompt(string title, string label)
    {
        var box = new TextBox { Margin = new Thickness(0, 6, 0, 12), MinWidth = 300 };
        string result = null;
        var win = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Res("BgBrush"),
        };
        var ok = new Button { Content = "Enregistrer", Style = (Style)FindResource("AccentButton"), HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => { result = box.Text.Trim(); win.DialogResult = true; };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = Res("TextBrush") });
        panel.Children.Add(box);
        panel.Children.Add(ok);
        win.Content = panel;
        box.Loaded += (_, _) => box.Focus();
        return win.ShowDialog() == true && !string.IsNullOrEmpty(result) ? result : null;
    }

    // ------------------------------------------------------------------ affichage de la bibliothèque
    static int StatusOrder(string status)
    {
        int i = Array.FindIndex(Statuts.All, s => s.Key == status);
        return i < 0 ? 99 : i;
    }

    int libHouseSig = -1; DateTime libHouseAt = DateTime.MinValue;

    void RefreshLibrary()
    {
        if (!ready) return;
        var swLib = System.Diagnostics.Stopwatch.StartNew(); var marks = new List<string>();
        void Mark(string what) { marks.Add(what + " " + swLib.ElapsedMilliseconds); }
        // remises en ordre (doublons Xbox, Game Pass, Quest…) : seulement quand le contenu a changé ou au plus toutes les 2 minutes, pas à chaque affichage
        int houseSig; lock (lib.Lock) houseSig = lib.Games.Count * 31 + colStore.Collections.Sum(c => c.Games.Count);
        if (houseSig != libHouseSig || (DateTime.Now - libHouseAt).TotalSeconds > 120)
        {
            libHouseSig = houseSig; libHouseAt = DateTime.Now;
            try { EnsureQuestList(); } catch { }
            try { WishlistOwnedSweep(); } catch { }
            try { RecompSeparateSweep(); } catch { }          // jeu de la liste de souhaits devenu possédé : « Pas joué »
            try { DedupXboxConsole(); } catch { }
            try { TagGamePassConsole(); } catch { }
            try { EnsureXboxPinned(); SyncXboxColToLib(); } catch { }          // les jeux de la collection « Xbox PC » sont toujours dans la bibliothèque
            lock (lib.Lock) libHouseSig = lib.Games.Count * 31 + colStore.Collections.Sum(c => c.Games.Count);
        }
        Mark("remises en ordre");
        List<Game> all, hiddenAll;
        lock (lib.Lock) { hiddenAll = lib.Games.Values.Where(g => g.Hidden).ToList(); all = lib.Games.Values.Where(g => !g.Hidden).ToList(); }
        if (libFilter == "hidden") all = hiddenAll;
        // genres / plateformes proposés : uniquement ceux des jeux que je possède (hors liste de souhaits)
        RefreshFilterOptions(libFilter == "toplay" ? all : all.Where(g => g.Status != "toplay").ToList());
        Mark("options de filtre");

        LibCols.Children.Clear(); LibColsLabel.Visibility = Visibility.Collapsed;      // barre des collections retirée de Ma bibliothèque
        var counts = all.GroupBy(g => g.Status ?? "").ToDictionary(x => x.Key, x => x.Count());
        foreach (var (key, chip) in libChips)
        {
            int n = key == "hidden" ? hiddenAll.Count : key == "ps3" ? Ps3Games().Count : key == "all" ? all.Count : key == "col" ? all.Count - counts.GetValueOrDefault("toplay") : counts.GetValueOrDefault(key);
            var label = key == "hidden" ? "🙈 Masqués" : key == "ps3" ? "🎮 PS3 (RPCS3)" : key == "all" ? "Tous" : key == "col" ? "Ma collection" : Statuts.Label(key);
            var card = (StackPanel)chip.Child;
            ((TextBlock)card.Children[0]).Text = n.ToString("N0");
            ((TextBlock)card.Children[1]).Text = label;
            chip.Background = key == libFilter
                ? (key is "all" or "col" or "ps3" or "hidden" ? Res("AccentBrush") : FromHex(Statuts.Color(key)))
                : Res("CardBrush");
            ((TextBlock)card.Children[1]).Foreground = key == libFilter ? Res("TextBrush") : Res("MutedBrush");
        }

        // PC / Consoles : sans la liste de souhaits (sauf quand on la consulte)
        // PC / console : d'après mes collections (Steam, Epic… = PC ; PlayStation, Switch, RPCS3… = consoles) ; sans collection, d'après les plateformes
        var inPc = new HashSet<int>(); var inCon = new HashSet<int>(); var inEmu = new HashSet<int>(); var emuColl = new HashSet<int>(); var inSub = new HashSet<int>(); var inRec = new HashSet<int>();
        foreach (var c in colStore.Collections)
        {
            var fam = FamilyOf(c.Name);
            if (PlatformIcons.KeyOf(c.Name) == "pad" && fam != "Recompilation") continue;
            if (fam == "Abonnement") foreach (var x in c.Games) inSub.Add(x.Id);
            else if (fam == "Recompilation") foreach (var x in c.Games) inRec.Add(x.Id);
            else if (fam == "PC") foreach (var x in c.Games) inPc.Add(x.Id);
            else if (IsEmuName(c.Name)) { if (EmuColActive(c)) foreach (var x in c.Games) inEmu.Add(x.Id); else foreach (var x in c.Games) inCon.Add(x.Id); }          // sans jeu détecté : collection de console ordinaire
            else if (fam != "Autres") foreach (var x in c.Games) inCon.Add(x.Id);
        }
        var detected = EmuDetectedGames();          // émulation = uniquement les jeux détectés (RPCS3 + ROM PS1 / PS2 / PSP / SNES / Wii)
        Mark("jeux d'émulation");
        foreach (var dg in detected) inEmu.Add(dg.Id);
        bool IsPcG0(Game g) => !inRec.Contains(g.Id) && (inPc.Contains(g.Id) || (!inCon.Contains(g.Id) && !inEmu.Contains(g.Id) && !emuColl.Contains(g.Id) && IsPc(g) && EmuEntryOf(g) == null));
        bool IsConG0(Game g) => !inRec.Contains(g.Id) && (inCon.Contains(g.Id) || (!inPc.Contains(g.Id) && !inEmu.Contains(g.Id) && !emuColl.Contains(g.Id) && !IsPc(g)));
        var emuPlat = new Dictionary<string, HashSet<string>>();
        foreach (var x in detected) { var k0 = NormName(x.Name); if (!emuPlat.TryGetValue(k0, out var hs)) emuPlat[k0] = hs = new HashSet<string>(); foreach (var p0 in x.Platforms ?? new List<string>()) hs.Add(p0); }
        // même nom ET même plateforme (sinon « Shadow of the Colossus » PS4 / PS2 / PS3 se mélangeaient et la jaquette apparaissait en double)
        bool IsEmuG0(Game g) => inEmu.Contains(g.Id) || ((!IsPc(g) || EmuEntryOf(g) != null) && emuPlat.TryGetValue(NormName(g.Name), out var ps0) && (ps0.Count == 0 || (g.Platforms ?? new List<string>()).Count == 0 || (g.Platforms ?? new List<string>()).Any(ps0.Contains)));
        var cPc = new Dictionary<int, bool>(); var cCon = new Dictionary<int, bool>(); var cEmu = new Dictionary<int, bool>();          // classement de chaque jeu calculé une seule fois par affichage
        bool IsPcG(Game g) { if (!cPc.TryGetValue(g.Id, out var v)) cPc[g.Id] = v = IsPcG0(g); return v; }
        bool IsConG(Game g) { if (!cCon.TryGetValue(g.Id, out var v)) cCon[g.Id] = v = IsConG0(g); return v; }
        bool IsEmuG(Game g) { if (!cEmu.TryGetValue(g.Id, out var v)) cEmu[g.Id] = v = IsEmuG0(g); return v; }
        // jeux d'émulation qui ne sont que dans la collection (ou la liste RPCS3), pas dans la bibliothèque : on les affiche quand même
        var emuExtra = new List<Game>();
        if (libFilter != "hidden" && libFilter != "toplay")
        {
            var haveIds = all.Select(x0 => x0.Id).ToHashSet(); var haveNames = all.Select(x0 => NormName(x0.Name)).ToHashSet();
            foreach (var eg in detected) if (!all.Any(x0 => x0.Id == eg.Id || (NormName(x0.Name) == NormName(eg.Name) && (IsEmuG(x0) || EmuEntryOf(x0) != null))) && haveIds.Add(eg.Id)) { ApplyLibStatus(eg); ApplyPlats(eg); emuExtra.Add(eg); }          // ApplyPlats : le logo de la console (PS2…) sur la jaquette
        }
        // abonnements : tout le catalogue de la collection (pas seulement les jeux déjà dans la bibliothèque)
        Mark("extras émulation");
        var subExtra = new List<Game>();
        {
            var haveSub = all.Select(x0 => x0.Id).ToHashSet();
            foreach (var sc in colStore.Collections.Where(k => FamilyOf(k.Name) == "Abonnement"))
                foreach (var sg in sc.Games) if (haveSub.Add(sg.Id)) { ApplyLibStatus(sg); subExtra.Add(sg); }
        }
        Mark("classement");
        var counted = libFilter == "toplay" ? all : all.Where(g => g.Status != "toplay").ToList();
        var emuFilt = CurrentFilter();          // le nombre affiché suit exactement la liste affichée (mêmes filtres)
        var pcN = counted.Count(IsPcG);
        foreach (var (key, chip) in groupChips)
        {
            var label = key == "pc" ? $"🖥  PC · {pcN:N0}" : key == "sub" ? $"⭐  Abonnements · {counted.Count(g => inSub.Contains(g.Id)) + subExtra.Count}" : key == "console" ? $"🎮  Consoles réelles · {(counted.Count(g => IsConG(g) && !IsEmuG(g))):N0}" : key == "recomp" ? $"🧩  Recompilation · {inRec.Count:N0}" : key == "emu" ? $"🕹  Émulation · {(all.Where(emuFilt.Matches).Count(IsEmuG) + emuExtra.Count(emuFilt.Matches)):N0}" : "Tous";
            ((TextBlock)chip.Child).Text = label;
            chip.Visibility = key == "recomp" && inRec.Count < 1 && libGroup != "recomp" ? Visibility.Collapsed : Visibility.Visible;          // aucun jeu recompilation : pastille cachée
            chip.Background = key == libGroup ? Res("AccentBrush") : Res("CardBrush");
            chip.BorderBrush = Brushes.Transparent;
        }
        // plateformes du groupe choisi = mes collections (Steam, Epic… / PlayStation 5, Switch… / RPCS3)
        LibGroupCols.Children.Clear();
        var famChips = new Dictionary<string, List<Border>>();
        int PcStoreRank(string cn)          // boutiques PC les plus courantes d'abord
        {
            var n0 = (cn ?? "").ToLowerInvariant();
            string[] order = { "steam", "epic", "gog", "ubisoft", "ea app", "amazon", "xbox pc", "rockstar", "battle", "stove", "indiegala", "abandonware" };
            for (int i = 0; i < order.Length; i++) if (n0.Contains(order[i])) return i;
            return 99;
        }
        LibGroups.Visibility = Visibility.Visible;
        var curPlatName = FPlat.SelectedIndex > 0 ? FPlat.SelectedItem as string : null;
        var chipRank = new Dictionary<Border, int>();          // rang de sortie de la console : tri des pastilles
        var chipBrand = new Dictionary<Border, string>();          // marque de chaque pastille (groupe Émulation : séparations Nintendo, Sony, Sega…)
        var countedIds = counted.Select(x0 => x0.Id).ToHashSet(); var allIds = all.Select(x0 => x0.Id).ToHashSet();
        foreach (var c in colStore.Collections.Where(c => PlatformIcons.KeyOf(c.Name) != "pad")
                     .Where(c => { var f = FamilyOf(c.Name); return libGroup == "any" || (libGroup == "pc" ? f == "PC" : libGroup == "sub" ? f == "Abonnement" : libGroup == "emu" ? f == "Émulation" : libGroup == "recomp" ? f == "Recompilation" : f != "PC" && f != "Abonnement" && f != "Émulation" && f != "Recompilation"); })
                     .OrderBy(c => FamilyOrder(FamilyOf(c.Name))).ThenBy(c => PcStoreRank(c.Name)).ThenBy(c => FamilyOf(c.Name) == "Émulation" ? EmuRank(c.Name) : 0).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var shown = c.Shown; bool on = curPlatName == shown;
            int tileN = c.Games.Count(x0 => countedIds.Contains(x0.Id) || !allIds.Contains(x0.Id));          // même règle que la grille : sans la liste de souhaits (sauf si elle est affichée)
            if (on)
            {
                // diagnostic : pourquoi certains jeux de la collection ne sont pas dans la grille (écrit une seule fois dans le Journal)
                try
                {
                    var allNames = all.Select(x0 => NormName(x0.Name)).ToHashSet();
                    var dWish = new List<string>(); var dOther = new List<string>(); var dOut = new List<string>(); var dDup = new List<string>(); var seenN = new HashSet<string>();
                    foreach (var x0 in c.Games)
                    {
                        if (!seenN.Add(NormName(x0.Name))) dDup.Add(x0.Name);
                        if (countedIds.Contains(x0.Id)) continue;
                        if (allIds.Contains(x0.Id)) dWish.Add(x0.Name);
                        else if (allNames.Contains(NormName(x0.Name))) dOther.Add(x0.Name);
                        else dOut.Add(x0.Name);
                    }
                    var diagTxt = "Plateforme « " + shown + " » : " + c.Games.Count + " dans la collection, " + tileN + " comptés. Liste de souhaits/masqués : " + (dWish.Count == 0 ? "aucun" : string.Join(", ", dWish))
                        + " · autre fiche du même nom : " + (dOther.Count == 0 ? "aucun" : string.Join(", ", dOther)) + " · hors bibliothèque : " + (dOut.Count == 0 ? "aucun" : string.Join(", ", dOut)) + " · doublons : " + (dDup.Count == 0 ? "aucun" : string.Join(", ", dDup));
                    if (diagTxt != lastPlatDiag) { lastPlatDiag = diagTxt; LogAdd(diagTxt); }
                }
                catch { }
            }
            var t = PlatformTile.Make(c.Name, shown, tileN, on, Res);
            t.MouseLeftButtonUp += (_, _) =>
            {
                var pv = suppress; suppress = true;
                try { int i = FPlat.ItemsSource is System.Collections.IList l ? l.IndexOf(shown) : -1; FPlat.SelectedIndex = on || i < 0 ? 0 : i; }
                finally { suppress = pv; }
                RefreshLibrary();
            };
            var fam2 = FamilyOf(c.Name);
            if (!famChips.TryGetValue(fam2, out var fl)) famChips[fam2] = fl = new List<Border>();
            fl.Add(t); chipRank[t] = ReleaseRank(c.Name); chipBrand[t] = fam2 == "Émulation" ? EmuBrand(c.Name) : fam2 == "Rétro" ? "Sega & rétro" : fam2;
            if (on) libFamOpen = fam2;          // la famille de la plateforme choisie reste dépliée
        }
        // familles repliables : une pastille par famille (▸ / ▾), un clic déplie ses plateformes en dessous
        void BuildFamUI()
        {
            // épuré : les plateformes du groupe choisi directement en dessous, rien quand « Tous »
            LibGroupCols.Children.Clear();
            if (libGroup == "any" || libGroup == "recomp") return;          // une seule plateforme : pas de doublon avec le groupe
            if (libGroup == "emu" || libGroup == "console")          // émulation et consoles : les marques côte à côte (titre au-dessus, vignettes en ligne), un filet vertical entre deux marques
            {
                var brandRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
                foreach (var bgp in famChips.Values.SelectMany(x => x).GroupBy(chip => chipBrand.TryGetValue(chip, out var bnm) ? bnm : "Autres").OrderBy(x => libGroup == "emu" ? EmuBrandOrder(x.Key) : (Array.IndexOf(new[] { "PlayStation", "Xbox", "Nintendo", "Sega & rétro", "Réalité virtuelle" }, x.Key) is var bi && bi >= 0 ? bi : 99)))
                {
                    var bblock = new StackPanel();
                    bblock.Children.Add(new TextBlock { Text = bgp.Key.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush"), Margin = new Thickness(2, 4, 0, 5) });
                    var bwp = new WrapPanel();
                    foreach (var chip2 in bgp.OrderBy(cx => chipRank.GetValueOrDefault(cx, 999999))) { if (chip2.Parent is Panel pp2) pp2.Children.Remove(chip2); bwp.Children.Add(chip2); }
                    bblock.Children.Add(bwp);
                    bool firstBrand = brandRow.Children.Count == 0;
                    brandRow.Children.Add(new Border { Child = bblock, BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(firstBrand ? 0 : 1, 0, 0, 0), Padding = new Thickness(firstBrand ? 0 : 14, 0, 6, 0), Margin = new Thickness(firstBrand ? 0 : 6, 0, 0, 0) });
                }
                LibGroupCols.Children.Add(brandRow);
                return;
            }
            var wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            foreach (var ch in famChips.Values.SelectMany(x => x).ToList()) { if (ch.Parent is Panel pp) pp.Children.Remove(ch); wp.Children.Add(ch); }
            LibGroupCols.Children.Add(wp);
        }
        Mark("pastilles");
        BuildFamUI();
        Mark("familles");
        var filter = CurrentFilter();
        IEnumerable<Game> games = libFilter == "ps3" ? Ps3Games() : all.Where(filter.Matches);
        if (libFilter == "ps3") { }   // les jeux PS3 (RPCS3) s'affichent toujours
        else if (libGroup == "pc") games = games.Where(IsPcG);
        else if (libGroup == "recomp") { var gl = games.Where(g => inRec.Contains(g.Id)).ToList(); var have2 = all.Select(x0 => x0.Id).ToHashSet(); foreach (var rc in colStore.Collections.Where(c => FamilyOf(c.Name) == "Recompilation")) foreach (var rg in rc.Games) if (have2.Add(rg.Id)) { ApplyLibStatus(rg); if (filter.Matches(rg)) gl.Add(rg); } games = gl; }          // aussi les jeux de la collection absents de la bibliothèque
        else if (libGroup == "console") games = games.Where(g => IsConG(g) && !IsEmuG(g));
        else if (libGroup == "emu") games = games.Where(IsEmuG).Concat(emuExtra.Where(filter.Matches));      // consoles + émulation (RPCS3, PS1, PS2, PSP…) ensemble;   // « PS3 (RPCS3) » : jeux de l'émulateur, même hors compte IGDB
        var q = LibSearch.Text.Trim();
        if (q.Length > 0) games = games.Where(g => g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (g.Developers ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase) || (g.Publishers ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase));      // nom du jeu, du développeur ou de l'éditeur
        var present = new HashSet<string>(games.Select(g => Initial(g.Name)));     // lettres qui ont des jeux
        foreach (var (l, chip) in letterChips)
        {
            chip.Background = l == libLetter ? Res("AccentBrush") : Res("CardBrush");
            chip.Opacity = present.Contains(l) || l == libLetter ? 1 : 0.3; chip.IsHitTestVisible = present.Contains(l) || l == libLetter;          // lettre sans jeu : grisée et non cliquable
        }
        if (libLetter.Length > 0) games = games.Where(g => Initial(g.Name) == libLetter);
        LetterBar.Visibility = LibSortBox.SelectedIndex <= 1 ? Visibility.Visible : Visibility.Collapsed;   // lettres seulement en tri par nom
        AzBtn.Content = LibSortBox.SelectedIndex == 1 ? "Z → A" : "A → Z";
        int sort = Math.Max(0, LibSortBox.SelectedIndex);
        var byName = StringComparer.CurrentCultureIgnoreCase;
        games = sort switch
        {
            1 => games.OrderByDescending(g => g.Name, byName),
            2 => games.OrderByDescending(g => g.MyRating).ThenByDescending(g => g.Rating.GetValueOrDefault()).ThenBy(g => g.Name, byName),
            3 => games.OrderByDescending(g => g.Rating.GetValueOrDefault()).ThenByDescending(g => g.MyRating).ThenBy(g => g.Name, byName),
            4 => games.Where(g => g.MyRating > 0).OrderBy(g => g.MyRating).ThenBy(g => g.Name, byName),
            5 => games.OrderByDescending(g => g.Added),
            6 => games.OrderBy(g => g.Added),
            7 => games.OrderByDescending(g => g.Released ?? ""),
            8 => games.Where(g => !string.IsNullOrEmpty(g.Released)).OrderBy(g => g.Released),
            9 => games.OrderBy(g => StatusOrder(g.Status)).ThenBy(g => g.Name, byName),
            _ => games.OrderBy(g => g.Name, byName),
        };
        // classement du filtre « 🏆 Classement » : prime sur le tri, avec Top N éventuel
        if (filter.RankBy > 0)
        {
            Func<Game, double> crit = filter.RankBy == 1 ? g => g.MyRating : g => g.Rating.GetValueOrDefault();
            var ranked = games.Where(g => crit(g) > 0)
                .OrderByDescending(crit)
                .ThenByDescending(g => filter.RankBy == 1 ? g.Rating.GetValueOrDefault() : g.MyRating)
                .ThenBy(g => g.Name, byName).ToList();
            if (filter.TopN > 0) ranked = ranked.Take(filter.TopN).ToList();
            games = ranked;
        }
        var list = games.ToList();
        if (libFilter == "playing" && q.Length == 0 && libLetter.Length == 0 && filter.RankBy == 0)          // « En cours » : du jeu joué le plus récemment au plus ancien
        {
            var playLp5 = cfg.LastPlayed ?? new();
            list = list.OrderByDescending(g => playLp5.TryGetValue(g.Id.ToString(), out var playTt5) ? playTt5 : 0.0).ThenByDescending(g => g.Added).ToList();
        }
        Mark("filtre et tri (" + list.Count + " jeux)");
        if (filter.RankBy > 0) sort = filter.RankBy == 1 ? 2 : 3;      // numéros #1, #2… affichés

        // numéro de classement affiché sur la jaquette pour les deux classements
        bool ranking = sort is 2 or 3;
        int rank = 0;
        foreach (var g in all) g.Rank = 0;
        foreach (var g in list)
        {
            bool rated = sort == 2 ? g.MyRating > 0 : g.Rating.GetValueOrDefault() > 0;
            g.Rank = ranking && rated ? ++rank : 0;
        }

        bibCts.Cancel(); bibCts = new CancellationTokenSource();
        bibGames.Clear();
        bibPending = list;
        var bct = bibCts.Token;
        AddChunk(bibGames, bibPending, g => StartCover(g, bct));
        BibEmpty.Text = all.Count == 0
            ? "Votre bibliothèque est vide.\nAjoutez des jeux depuis « Découvrir »\nou importez-les depuis tes launchers."
            : "Aucun jeu ne correspond.";
        BibEmpty.Visibility = list.Count == 0 && bibGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Mark("cartes");
        if (swLib.ElapsedMilliseconds >= 400) LogAdd("Bibliothèque : " + swLib.ElapsedMilliseconds + " ms (temps cumulé après chaque étape : " + string.Join(", ", marks) + ")");
    }

    // ------------------------------------------------------------------ modifications d'un jeu
    internal string GetStatus(int id)
    {
        lock (lib.Lock) return lib.Games.TryGetValue(id.ToString(), out var e) ? e.Status : null;
    }

    internal int GetMyRating(int id)
    {
        lock (lib.Lock) return lib.Games.TryGetValue(id.ToString(), out var e) ? e.MyRating : 0;
    }

    internal bool SetMyRating(int id, int rating)
    {
        lock (lib.Lock)
        {
            if (!lib.Games.TryGetValue(id.ToString(), out var e)) return false;
            e.MyRating = rating;
        }
        lib.Save();
        return true;
    }

    internal void SetGameStatus(Game g, string status)
    {
        lock (lib.Lock)
        {
            if (!lib.Games.TryGetValue(g.Id.ToString(), out var e))
            {
                e = g.CloneForLibrary();
                lib.Games[g.Id.ToString()] = e;
            }
            e.Status = status;
            e.Dirty = true;
            lib.Tombstones.Remove(g.Id);
        }
        g.Status = status;
        try          // jeu de console réelle : sans lancement par Sanctuary, la date du changement de statut sert de « dernière fois joué » (accueil)
        {
            if ((status == "playing" || status == "played" || status == "dropped" || status == "beat") && !IsPc(g) && EmuEntryOf(g) == null) { cfg.LastPlayed ??= new(); cfg.LastPlayed[g.Id.ToString()] = Fr.Now; cfg.Save(); }
        }
        catch { }
        foreach (var o in decGames.Concat(colGames).Concat(calGames).Where(x => x.Id == g.Id)) o.Status = status;
        lib.Save();
        SetStatus($"« {g.Name} » → {Statuts.Label(status)}");
        _ = PushAsync(g.Id, status);
        if (page == "bib") RefreshLibrary();
    }

    async Task PushAsync(int id, string status)
    {
        if (string.IsNullOrEmpty(cfg.Token)) return;
        try
        {
            if (await igdb.PushStatusAsync(id, status))
            {
                lock (lib.Lock)
                {
                    if (lib.Games.TryGetValue(id.ToString(), out var e) && e.Status == status) e.Dirty = false;
                }
                lib.Save();
            }
        }
        catch (Exception ex) { LogAdd($"Envoi IGDB : {ex.Message}"); }
    }

    /// <summary>Retire de la bibliothèque les jeux ajoutés en bloc depuis l'ancienne page RPCS3 (liste lue dans rpcs3_games.json).</summary>
    void CleanRpcs3_Click(object sender, RoutedEventArgs e)
    {
        var file = System.IO.Path.Combine(Paths.Data, "rpcs3_games.json");
        if (!System.IO.File.Exists(file)) { SetStatus("Aucune liste RPCS3 trouvée : rien à nettoyer."); return; }
        System.Text.Json.Nodes.JsonNode root;
        try { root = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(file)); }
        catch (Exception ex) { SetStatus("Liste RPCS3 illisible : " + ex.Message); return; }

        double scan = IgdbClient.D(root?["updated"]) ?? 0;
        var ids = new HashSet<int>();
        foreach (var n in root?["entries"] as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray())
        {
            var id = IgdbClient.I(n?["game"]?["id"]);
            if (id != 0) ids.Add(id);
        }

        List<Game> targets;
        lock (lib.Lock)
            targets = lib.Games.Values
                .Where(g => ids.Contains(g.Id) && g.Status == "owned" && g.Added >= scan - 60)
                .OrderBy(g => g.Name).ToList();
        if (targets.Count == 0) { SetStatus("Aucun jeu RPCS3 à retirer (les jeux d'origine sont conservés)."); return; }

        var names = string.Join("\n", targets.Take(40).Select(g => "• " + g.Name)) + (targets.Count > 40 ? $"\n… et {targets.Count - 40} autres" : "");
        if (MessageBox.Show(this, $"Retirer ces {targets.Count} jeu(x) de votre bibliothèque ?\n\n{names}",
                "Nettoyage RPCS3", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        foreach (var g in targets) RemoveGame(g);
        SetStatus($"✔ {targets.Count} jeu(x) RPCS3 retiré(s).");
        try { System.IO.File.Move(file, file + ".fait", true); } catch { }
    }

    static Game CardGame(object sender) =>
        sender is MenuItem mi && mi.Parent is ContextMenu cm && cm.PlacementTarget is FrameworkElement fe ? fe.DataContext as Game : null;

    void CardMenu_Hide(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender);
        if (g == null) return;
        Game real; lock (lib.Lock) real = lib.Games.Values.FirstOrDefault(x => x.Id == g.Id) ?? g;
        real.Hidden = !real.Hidden; g.Hidden = real.Hidden;
        lib.Save();
        SetStatus(real.Hidden ? $"🙈 « {real.Name} » masqué (retrouve-le dans la carte « Masqués »)." : $"« {real.Name} » de nouveau visible.");
        RefreshLibrary();
    }

    void CardMenu_Open(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender);
        if (g != null) OpenDetail(g, (sender as MenuItem)?.Parent is ContextMenu cm && cm.PlacementTarget is DependencyObject t ? ListOf(t) : null);
    }

    /// <summary>Clic droit sur une jaquette > « Retirer de ma bibliothèque » (sans ouvrir la fiche).</summary>
    void CardMenu_Remove(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender);
        if (g == null) return;
        bool inLib;
        lock (lib.Lock) inLib = lib.Games.ContainsKey(g.Id.ToString());
        if (!inLib) { SetStatus($"« {g.Name} » n'est pas dans votre bibliothèque."); return; }
        if (MessageBox.Show(this, $"Retirer « {g.Name} » de votre bibliothèque ?", "Retirer le jeu",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        RemoveGame(g);
    }

    internal void RemoveGame(Game g)
    {
        lock (lib.Lock)
        {
            lib.Games.Remove(g.Id.ToString());
            if (!lib.Tombstones.Contains(g.Id)) lib.Tombstones.Add(g.Id);
        }
        g.Status = null;
        foreach (var o in decGames.Concat(colGames).Concat(calGames).Where(x => x.Id == g.Id)) o.Status = null;
        lib.Save();

        // fichiers de jaquette en cache de ce jeu
        foreach (var suffix in new[] { "", ".land", ".lite", ".nopt" })
        {
            try { System.IO.File.Delete(System.IO.Path.Combine(Paths.Cache, $"{g.Id}{suffix}.jpg")); } catch { }
        }

        // un autre jeu du même nom (autre identifiant IGDB) peut encore être dans la bibliothèque : on le signale
        var norm = NormName(g.Name);
        Game twin;
        lock (lib.Lock) twin = lib.Games.Values.FirstOrDefault(x => x.Id != g.Id && NormName(x.Name) == norm);
        SetStatus(twin == null
            ? $"« {g.Name} » retiré de la bibliothèque."
            : $"« {g.Name} » retiré, mais un autre jeu du même nom (n° IGDB {twin.Id}) est encore dans la bibliothèque : retirez-le aussi (clic droit sur sa jaquette).");
        _ = RemoveRemoteAsync(g.Id);
        _ = RemoveFromCollectionsAsync(g);
        RefreshLibrary();
    }

    /// <summary>Retire aussi le jeu de toutes les collections IGDB qui le contiennent (sur IGDB et dans la copie locale).</summary>
    async Task RemoveFromCollectionsAsync(Game g)
    {
        var cols = colStore.Collections.Where(c => c.Games.Any(x => x.Id == g.Id)).ToList();
        if (cols.Count == 0) return;
        int n = 0;
        foreach (var c in cols)
        {
            try
            {
                if (!string.IsNullOrEmpty(cfg.Token) && !await igdb.RemoveFromCollectionAsync(c.Id, g.Id))
                    LogAdd($"Collection « {c.Name} » : IGDB n'a pas retiré « {g.Name} ».");
                c.Games.RemoveAll(x => x.Id == g.Id);
                c.GamesCount = Math.Max(0, c.GamesCount - 1);
                n++;
            }
            catch (Exception ex) { LogAdd($"Collection « {c.Name} » : {ex.Message}"); }
        }
        colStore.Save();
        BuildColList();
        if (colSelected.Length > 0) SelectCollection(colSelected);
        SetStatus($"« {g.Name} » retiré de la bibliothèque et de {n} collection(s).");
    }

    async Task RemoveRemoteAsync(int id)
    {
        if (string.IsNullOrEmpty(cfg.Token)) return;
        try { await igdb.RemoveRemoteAsync(id); }
        catch (Exception ex) { LogAdd($"Suppression IGDB : {ex.Message}"); }
    }

    // ------------------------------------------------------------------ Statistiques
    // ------------------------------------------------------------------ Paramètres
    void SaveKeys_Click(object sender, RoutedEventArgs e)
    {
        var oldSgdb = cfg.SgdbKey;
        cfg.ApiKey = ApiKeyBox.Text.Trim();
        cfg.SgdbKey = SgdbBox.Text.Trim();
        cfg.DeeplKey = DeeplBox.Text.Trim();
        cfg.Translate = TranslateCheck.IsChecked == true;
        cfg.PadCombo = Math.Max(0, PadComboBox.SelectedIndex); cfg.MediaFull = MediaModeBox.SelectedIndex == 1; cfg.RunInBackground = true; cfg.AutoStartWindows = true; ApplyAutoStart(cfg.AutoStartWindows);
        bool oldFirst = cfg.SgdbFirst;
        cfg.SgdbFirst = SgdbFirstCheck.IsChecked == true;
        bool igdbChanged = cfg.IgdbId != IgdbIdBox.Text.Trim() || cfg.IgdbSecret != IgdbSecretBox.Text.Trim() || cfg.IgdbFirst != (IgdbFirstCheck.IsChecked == true);
        cfg.IgdbId = IgdbIdBox.Text.Trim(); cfg.IgdbSecret = IgdbSecretBox.Text.Trim(); cfg.IgdbFirst = IgdbFirstCheck.IsChecked == true;
        cfg.ExophaseUser = ExoBox.Text.Trim().TrimStart('@');
        cfg.RomRoot = RomBox.Text.Trim(); cfg.Rpcs3Path = Rpcs3Box.Text.Trim(); cfg.Rpcs3IsoPath = Rpcs3IsoBox.Text.Trim();
        cfg.XblKey = XblKeyBox.Text.Trim(); cfg.SteamKey = SteamKeyBox.Text.Trim(); cfg.SteamUser = SteamUserBox.Text.Trim();
        cfg.RaUser = RaUserBox.Text.Trim(); cfg.RaKey = RaKeyBox.Text.Trim();
        cfg.Save();
        if (cfg.SgdbKey != oldSgdb || cfg.SgdbFirst != oldFirst || igdbChanged) covers.ClearFallback();
        SetStatus("Clés enregistrées.");
        ShowPage("dec");
        DecSearch();
    }

    void Rpcs3Test_Click(object sender, RoutedEventArgs e)
    {
        cfg.Rpcs3Path = Rpcs3Box.Text.Trim();
        Rpcs3Result.Text = rpcs3.Test();
    }

    async void ExoTest_Click(object sender, RoutedEventArgs e)
    {
        cfg.ExophaseUser = ExoBox.Text.Trim().TrimStart('@');
        ExoResult.Text = "Test en cours…";
        ExoResult.Text = await exo.TestAsync();
    }

    async void SgdbTest_Click(object sender, RoutedEventArgs e)
    {
        SgdbResult.Text = "Test en cours…";
        SgdbResult.Text = await covers.TestSgdbAsync(SgdbBox.Text);
    }

    async void IgdbTest_Click(object sender, RoutedEventArgs e)
    {
        IgdbResult.Text = "Test en cours…";
        cfg.IgdbId = IgdbIdBox.Text.Trim(); cfg.IgdbSecret = IgdbSecretBox.Text.Trim(); cfg.Save();
        IgdbResult.Text = await covers.TestIgdbAsync(IgdbIdBox.Text, IgdbSecretBox.Text);
    }

    void IgdbGetKey_Click(object sender, RoutedEventArgs e) => OpenUrl("https://dev.twitch.tv/console/apps");

    void SgdbGetKey_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.steamgriddb.com/profile/preferences/api");

    async void Login_Click(object sender, RoutedEventArgs e)
    {
        var email = MailBox.Text.Trim();
        var pw = PassBox.Password;
        if (email.Length == 0 || pw.Length == 0)
        {
            MessageBox.Show("Entrez votre email et votre mot de passe IGDB.", "Connexion", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SetStatus("Connexion à IGDB…");
        try
        {
            await igdb.LoginAsync(email, pw);
            cfg.Save();
            PassBox.Clear();
            RefreshState();
            SetStatus("Connecté à IGDB. Lancement de la synchronisation…");
            await DoSync();
        }
        catch (Exception ex)
        {
            SetStatus("Connexion échouée.");
            MessageBox.Show($"Échec : {ex.Message}\n\nVérifiez l'email et le mot de passe (compte avec mot de passe, pas Google ou Steam).",
                "Connexion IGDB", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    void Logout_Click(object sender, RoutedEventArgs e)
    {
        cfg.Token = "";
        cfg.Save();
        RefreshState();
        SetStatus("Déconnecté de IGDB (votre bibliothèque locale est conservée).");
    }

    void AutoSync_Click(object sender, RoutedEventArgs e)
    {
        cfg.AutoSync = AutoSyncCheck.IsChecked == true;
        cfg.Save();
    }

    void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "JSON|*.json", FileName = "mes_jeux.json" };
        if (dlg.ShowDialog() != true) return;
        lock (lib.Lock) Json.Write(dlg.FileName, lib);
        SetStatus("Exporté vers " + dlg.FileName);
    }

    void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "JSON|*.json" };
        if (dlg.ShowDialog() != true) return;
        var other = Json.Read<Library>(dlg.FileName);
        int n = 0;
        if (other?.Games != null)
        {
            lock (lib.Lock)
            {
                foreach (var g in other.Games.Values)
                {
                    if (g == null || g.Id == 0 || string.IsNullOrEmpty(g.Status)) continue;
                    var key = g.Id.ToString();
                    if (lib.Games.ContainsKey(key)) continue;
                    g.Genres ??= new(); g.Platforms ??= new();
                    if (g.Added == 0) g.Added = Fr.Now;
                    g.Dirty = true;
                    lib.Games[key] = g;
                    n++;
                }
            }
            lib.Save();
        }
        SetStatus($"{n} jeux importés.");
        if (page == "bib") RefreshLibrary();
    }

    void BetterCovers_Click(object sender, RoutedEventArgs e)
    {
        covers.ClearFallback();
        foreach (var g in decGames.Concat(bibGames).Where(x => x.Cover == null && x.Landscape != null).Distinct())
        {
            g.Landscape = null;
            g.CoverChecked = false;
            _ = LoadCoverAsync(g, CancellationToken.None);
        }
        SetStatus("Recherche de meilleures jaquettes lancée.");
    }

    void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        covers.ClearAll();
        SetStatus("Cache vidé : les jaquettes seront retéléchargées à l'affichage.");
    }

    // ------------------------------------------------------------------ Synchronisation
    async void Sync_Click(object sender, RoutedEventArgs e) => await DoSync();

    DispatcherTimer syncTimer;

    async Task DoSync()
    {
        if (string.IsNullOrEmpty(cfg.Token))
        {
            ShowPage("par");
            SetStatus("Connectez-vous à votre bibliothèque pour synchroniser.");
            return;
        }
        if (syncing) return;
        syncing = true;
        SyncBtn.IsEnabled = false;
        SyncBtn.Content = "Synchronisation…";
        SetStatus("Synchronisation avec IGDB…");
        try
        {
            var res = await SyncService.RunAsync(igdb, lib, LogAdd);
            lib.Save();
            var gap = res.Reported != null && res.Reported != res.RemoteCount ? $" (⚠ IGDB en annonce {res.Reported})" : "";
            SetStatus($"✔ Synchro : {res.RemoteCount} jeux sur IGDB{gap} · {res.Added} ajoutés · {res.Updated} mis à jour · "
                      + $"{res.Stale} obsolètes retirés · {res.Pushed} envoyés"
                      + (res.Failed > 0 ? $" · {res.Failed} non envoyés" : "")
                      + (res.Complete ? "" : " · ⚠ lecture incomplète (voir le journal)"));
        }
        catch (UnauthorizedAccessException ex)
        {
            cfg.Token = "";
            cfg.Save();
            SetStatus("✖ " + ex.Message);
        }
        catch (Exception ex)
        {
            LogAdd($"Synchro : {ex.Message}");
            SetStatus("✖ Synchro impossible : " + ex.Message);
        }
        finally
        {
            syncing = false;
            SyncBtn.IsEnabled = true;
            SyncBtn.Content = "⟳  Synchroniser avec IGDB";
            RefreshState();
            if (page == "bib") RefreshLibrary();
            foreach (var g in decGames) { ApplyLibStatus(g); g.OwnedBadge = g.InLib; }
        }
    }

    void Log_Click(object sender, RoutedEventArgs e)
    {
        string text;
        lock (logs) text = logs.Count == 0 ? "(vide — lancez une synchronisation)" : string.Join("\n", logs);
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"),
            FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12, 12, 12, 6),
        };
        var copy = new Button { Content = "Copier le journal", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        copy.Click += (_, _) => { Clipboard.SetText(box.Text); SetStatus("Journal copié dans le presse-papiers."); };
        var panel = new DockPanel();
        DockPanel.SetDock(copy, Dock.Bottom);
        panel.Children.Add(copy);
        panel.Children.Add(box);
        new Window
        {
            Title = "Journal de synchronisation", Width = 780, Height = 440, Owner = this,
            Background = Res("BgBrush"), Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        }.Show();
    }
}
