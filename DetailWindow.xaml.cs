using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

public partial class DetailWindow : Window
{
    readonly MainWindow main;
    readonly Game game;
    internal int GameId => game.Id;
    internal async void RefreshPlatforms()
    {
        try
        {
            main.ApplyLaunch(game);
            var old = ExtraBtns.Children.Cast<UIElement>().ToList();
            ExtraBtns.Children.Clear(); platSig = "";
            await InitExtraAsync();
            _ = InitSteamAsync(); _ = InitEpicAsync();
            // la bibliothèque est parfois en cours de rechargement (changement de page) : si rien n'est revenu, on garde les boutons d'avant et on réessaie
            if (ExtraBtns.Children.Count == 0 && old.Count > 0 && SteamBtn.Visibility != Visibility.Visible && EpicBtn.Visibility != Visibility.Visible)
            {
                foreach (var o in old) ExtraBtns.Children.Add(o);
                if (platRetry++ < 3) _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(2500); if (IsLoaded) RefreshPlatforms(); });
            }
            else platRetry = 0;
            RelayoutPlatforms();
        }
        catch { }
    }
    int platRetry;
    readonly Dictionary<string, Border> chips = new();
    readonly List<TextBlock> stars = new();
    readonly CancellationTokenSource cts = new();

    string devNames, pubNames;
    string header = "", original = "", translated, translateError, descSource = "IGDB";
    bool showingFr, webEnglish;

    public DetailWindow(MainWindow main, Game game)
    {
        InitializeComponent();
        DescBox.TextChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            DescBox.UpdateLayout();
            bool expanded = double.IsPositiveInfinity(DescBox.MaxHeight);
            DescMore.Visibility = Visibility.Collapsed;          // la description s'affiche en entier
        }), System.Windows.Threading.DispatcherPriority.Background);
        this.main = main;
        this.game = game;
        Owner = main;
        DataContext = game;
        Title = game.Name;
        Closed += (_, _) => { cts.Cancel(); StopInline(); DescCache.Flush(); };
        platTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        BuildInstBox();
        platTimer.Tick += (_, _) => { RelayoutPlatforms(); UpdateInstBox(); FitCover(); };
        platTimer.Start();
        Closed += (_, _) => platTimer.Stop();

        // s'ouvre en grand (fenêtre agrandie) ; F11 = plein écran sans bordure, Échap = en sortir
        DockOnMain();
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; GoBack(); } };          // bouton « précédent » de la souris          // la fiche se pose exactement sur la fenêtre principale (même fenêtre, pas de fenêtre en plus)
        SizeChanged += (_, _) =>
        {
            double w = ActualWidth >= 1700 ? 400 : ActualWidth >= 1300 ? 340 : 270;
            coverMaxW = w; SideCol.Width = w; FitCover();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.OriginalSource is not System.Windows.Controls.Primitives.TextBoxBase)
            {
                if (e.Key is Key.Left or Key.PageUp) { Go(-1); e.Handled = true; }
                else if (e.Key is Key.Right or Key.PageDown) { Go(1); e.Handled = true; }
            }
        };

        MetaText.Text = $"Sortie : {Fr.Date(game.Released)}   ·   Note IGDB : "
                        + (game.Rating.GetValueOrDefault() > 0 ? $"{game.Rating * 20:0}/100" : "—");
        var pt = main.PlayTimeText(game);
        if (pt != null) MetaText.Text += "   ·   ⏱ Temps de jeu : " + pt;
        InfoText.Text = "Genres : " + (game.Genres.Count > 0 ? string.Join(", ", game.Genres.Select(Fr.Genre)) : "—")
                        + "\nPlateformes : " + (game.Platforms.Count > 0 ? string.Join(", ", game.Platforms) : "—");
        void Row(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value == "—") return;
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush") });
            var v = new TextBlock { Text = value, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("TextBrush") };
            Grid.SetColumn(v, 1); g.Children.Add(v);
            InfoRows.Children.Add(g);
        }
        // bloc « TEMPS DE JEU » : total en gros, détail dessous, mis à jour toutes les 20 s (session en cours)
        var ptBig = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("TextBrush") };
        var ptSub = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 4, 0, 0), LineHeight = 18 };
        var ptBox = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        ptBox.Children.Add(new TextBlock { Text = "⏱  TEMPS DE JEU", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("MutedBrush") });
        ptBox.Children.Add(ptBig); ptBox.Children.Add(ptSub);
        var lpRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        lpRow.Children.Add(new TextBlock { Text = "J'y ai joué :  ", FontSize = 12, Foreground = (Brush)FindResource("MutedBrush") });
        foreach (var (lpText, lpDays) in new[] { ("aujourd'hui", 0), ("hier", 1), ("il y a une semaine", 7) })
        {
            var lpDaysCopy = lpDays;
            var lpLink = new TextBlock { Text = lpText, FontSize = 12, Cursor = Cursors.Hand, Foreground = (Brush)FindResource("AccentBrush"), Margin = new Thickness(0, 0, 12, 0), ToolTip = "Note la date de dernière partie (Accueil : Joués récemment)" };
            lpLink.MouseLeftButtonUp += (_, _) => { main.MarkPlayedAt(game, lpDaysCopy); RefreshPlay(); };
            lpRow.Children.Add(lpLink);
        }
        ptBox.Children.Add(lpRow);
        void RefreshPlay() { var pi = main.PlayTimeInfo(game); ptBig.Text = pi.Total; ptSub.Text = pi.Detail; ptSub.Visibility = string.IsNullOrEmpty(pi.Detail) ? Visibility.Collapsed : Visibility.Visible; }
        RefreshPlay();
        var playTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        playTimer.Tick += (_, _) => RefreshPlay(); playTimer.Start(); Closed += (_, _) => playTimer.Stop();
        Action<int> liveHook = id => { if (id == game.Id) Dispatcher.BeginInvoke(new Action(() => { try { RefreshPlay(); var t2 = main.PlayTimeText(game); if (t2 != null) { var mt = MetaText.Text; var ix = mt.IndexOf("   ·   ⏱ Temps de jeu : "); MetaText.Text = (ix >= 0 ? mt.Substring(0, ix) : mt) + "   ·   ⏱ Temps de jeu : " + t2; } } catch { } })); };
        MainWindow.LiveTimeChanged += liveHook; Closed += (_, _) => MainWindow.LiveTimeChanged -= liveHook;          // le temps total se met à jour dès qu'une partie se termine (ou toutes les 30 s pendant la partie)
        InfoRows.Children.Insert(0, ptBox);
        // bloc « JOUEURS EN CE MOMENT » : nombre de joueurs connectés sur Steam, comme sur la page Steam du jeu (rafraîchi toutes les minutes)
        var plBig = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("TextBrush") };
        var plBox = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
        plBox.Children.Add(new TextBlock { Text = "👥  JOUEURS EN CE MOMENT", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("MutedBrush") });
        plBox.Children.Add(plBig);
        plBox.Children.Add(new TextBlock { Text = "connectés sur Steam", FontSize = 12, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 2, 0, 0) });
        InfoRows.Children.Insert(1, plBox);
        InfoRows.Children.Insert(2, new TextBlock { Text = "INFORMATIONS", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 2, 0, 8) });
        int plApp = 0; bool plLooked = false;
        async void RefreshPlayers()
        {
            try
            {
                if (!plLooked)
                {
                    plLooked = true;
                    plApp = game.SteamLaunchId > 0 ? game.SteamLaunchId : game.SteamApp;
                    if (plApp == 0 && game.Id > 0 && main.Igdb.HasIgdb) plApp = await main.Igdb.SteamAppIdAsync(game.Id) ?? 0;
                }
                if (plApp <= 0) return;
                var cnt = await SteamPlayers.NowAsync(plApp);
                if (!IsLoaded) return;
                if (cnt is int cn) { plBig.Text = SteamPlayers.Format(cn); plBox.Visibility = Visibility.Visible; }
            }
            catch { }
        }
        RefreshPlayers();
        var plTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        plTimer.Tick += (_, _) => RefreshPlayers(); plTimer.Start(); Closed += (_, _) => plTimer.Stop();
        InfoRows.Children.Add(devHost);          // Développeur / Éditeur (cliquables) : remplis par RefreshDevRows
        RefreshDevRows();
        Row("Sortie", Fr.Date(game.Released));
        Row("Genres", game.Genres.Count > 0 ? string.Join(", ", game.Genres.Select(Fr.Genre)) : null);
        Row("Plateformes", game.Platforms.Count > 0 ? string.Join(", ", game.Platforms) : null);

        foreach (var (key, label, _) in Statuts.All)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 6, 11, 6),
                Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, Tag = key,
                Child = new TextBlock { Text = label, Foreground = (Brush)FindResource("TextBrush"), FontSize = 12 },
            };
            chip.MouseLeftButtonUp += (s, _) =>
            {
                main.SetGameStatus(game, (string)((Border)s).Tag);
                Paint();
            };
            chips[key] = chip;
            StatusPanel.Children.Add(chip);
        }

        for (int i = 0; i < 5; i++)
        {
            int value = i + 1;
            var star = new TextBlock { Text = "★", FontSize = 22, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 2, 0) };
            star.MouseLeftButtonUp += (_, _) => ClickStar(value);
            stars.Add(star);
            StarsPanel.Children.Add(star);
        }

        Paint();
        HookFades();
        _ = LoadAsync();
    }

    double coverMaxW = 270;
    /// <summary>La jaquette se réduit juste assez pour que toute la colonne de gauche tienne dans la fenêtre, sans défilement.</summary>
    void FitCover()
    {
        try
        {
            if (!IsLoaded || SideCol.ActualHeight <= 0) return;
            double other = SideCol.ActualHeight - CoverBox.ActualHeight;          // tout ce qui est sous la jaquette
            double avail = ActualHeight - 48 - other - 6;
            double h = Math.Clamp(avail, Math.Min(300, coverMaxW * 1.5), coverMaxW * 1.5);
            double w = h / 1.5;
            if (Math.Abs(CoverBox.Width - w) < 2) return;
            CoverBox.Width = w; CoverBox.Height = h;
        }
        catch { }
    }

    /// <summary>Chaque encadré (médias, succès, prix, boutiques, collections, durée…) apparaît en fondu quand il se remplit.</summary>
    void HookFades()
    {
        foreach (FrameworkElement el in new FrameworkElement[] { SoluceBox, RelatedPanel, PriceBox, StoresBox, StoresCard, CollBox })          // pas les médias ni les succès : leur navigateur intégré s'affiche mal sous une animation d'opacité
        {
            if (el == null) continue;
            var e0 = el;
            e0.IsVisibleChanged += (_, a) =>
            {
                if (a.NewValue is not true) return;
                try
                {
                    DependencyObject t = e0; FrameworkElement card = e0;
                    for (int i = 0; i < 6 && t != null; i++)
                    {
                        t = VisualTreeHelper.GetParent(t);
                        if (t is Border b && b.CornerRadius.TopLeft >= 12) { card = b; break; }
                    }
                    var an = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320));
                    an.Completed += (_, _) => card.BeginAnimation(OpacityProperty, null);          // l'animation ne reste pas accrochée à l'élément
                    card.BeginAnimation(OpacityProperty, an);
                }
                catch { }
            };
        }
    }

    void Paint()
    {
        var cur = main.GetStatus(game.Id);
        foreach (var (key, chip) in chips)
        {
            chip.Background = key == cur
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(Statuts.Color(key)))
                : (Brush)FindResource("CardBrush");
        }
        int rating = main.GetMyRating(game.Id);
        for (int i = 0; i < stars.Count; i++)
        {
            stars[i].Foreground = i < rating
                ? new SolidColorBrush(Color.FromRgb(0xfa, 0xcc, 0x15))
                : new SolidColorBrush(Color.FromRgb(0x6b, 0x73, 0x88));
        }
    }

    void ClickStar(int value)
    {
        int current = main.GetMyRating(game.Id);
        if (!main.SetMyRating(game.Id, current == value ? 0 : value))
            main.SetStatusText("Ajoutez d'abord le jeu à votre bibliothèque (choisissez un statut).");
        Paint();
    }

    bool ps3Btn;
    void AddPs3Button()
    {
        if (ps3Btn) return; ps3Btn = true;
        ExtraBtns.Children.Insert(0, MakeStoreButton(new LaunchOption { Store = "RPCS3" }, "JOUER", "VIA RPCS3", () =>
        {
            var launchErr = main.LaunchPs3(game);
            if (launchErr != null) MessageBox.Show(this, launchErr, "RPCS3");
            else main.SetStatusText($"▶ Lancement de « {game.Name} » avec RPCS3…");
        }));
    }

    bool vrBtn;
    /// <summary>Jeu VR installé via Steam : bouton « JOUER en VR » (force le mode SteamVR ; le bouton normal lance comme d'habitude).</summary>
    void AddVrButton()
    {
        if (vrBtn) return; vrBtn = true;
        var vb = MakeStoreButton(new LaunchOption { Store = "Steam" }, "JOUER", "VIA STEAM VR", () => main.LaunchVr(game));
        ExtraBtns.Children.Insert(0, vb);
    }

    bool emuBtn;
    void AddEmuButton()
    {
        if (emuBtn) return; emuBtn = true;
        var e = main.EmuEntryOf(game); var lbl = MainWindow.EmuAppName(e.Console);          // « DuckStation », « PCSX2 » (pas « PlayStation 1 (DuckStation) », coupé)
        var emuBtnCtl = MakeStoreButton(new LaunchOption { Store = "RPCS3" }, "JOUER", "VIA " + lbl.ToUpperInvariant(), () =>
        {
            var err = main.LaunchEmu(game);
            if (err != null) MessageBox.Show(this, err, "Émulateur");
            else main.SetStatusText($"▶ Lancement de « {game.Name} »…");
        });
        if (emuBtnCtl.Tag is PlatInfo emuInfo) emuInfo.Store = MainWindow.EmuLogoName(e.Console);          // logo de l'émulateur (PCSX2…), pas celui de RPCS3
        ExtraBtns.Children.Insert(0, emuBtnCtl);
    }

    bool IsPs3Game() => (game.Platforms ?? new()).Concat(game.PlatKeys ?? new()).Any(p => PlatformIcons.KeyOf(p ?? "") == "ps3");

    async Task FindPs3EntryAsync()
    {
        await main.EnsurePs3ScanAsync();
        if (IsLoaded && main.Ps3EntryOf(game) != null) AddPs3Button();
    }

    /// <summary>Soluce et guides du jeu : recherches prêtes (web, vidéos, GameFAQs, guides Steam).</summary>
    void BuildSoluce()
    {
        SoluceLinks.Children.Clear();
        var q = Uri.EscapeDataString(game.Name);
        void Add(string label, string url, string tip = null)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, ToolTip = tip,
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("TextBrush"), FontWeight = FontWeights.SemiBold } };
            b.MouseLeftButtonUp += (_, _) => MainWindow.OpenUrl(url);
            SoluceLinks.Children.Add(b);
        }
        string G(string extra, string site = null) => "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " " + extra) + (site != null ? Uri.EscapeDataString(" site:" + site) : "");
        Add("🇫🇷 Jeuxvideo.com", G("soluce", "jeuxvideo.com"), "Recherche Google limitée à jeuxvideo.com");
        Add("🇫🇷 Gamekult", G("guide", "gamekult.com"), "Recherche Google limitée à gamekult.com");
        Add("GameFAQs", "https://gamefaqs.gamespot.com/search?game=" + q);
        Add("IGN Guides", "https://www.ign.com/search?q=" + Uri.EscapeDataString(game.Name + " walkthrough"));
        Add("PowerPyx", G("guide", "powerpyx.com"), "Recherche Google limitée à powerpyx.com");
        Add("Fandom Wiki", "https://www.fandom.com/?s=" + q);
        Add("▶ YouTube", "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(game.Name + " walkthrough"));
        Add("🏆 Guide des succès", G("guide succès trophées"), "Recherche Google : guide des succès / trophées de ce jeu");
    }

    // ------------------------------------------------------------------ description, traduction, jeux similaires
    async Task LoadAsync()
    {
        try { await LoadAsyncCore(); }
        catch (Exception ex)
        {
            main.LogAdd("Fiche (description) : " + ex);
            try { if (string.IsNullOrEmpty(original)) original = $"Description indisponible (erreur : {ex.GetType().Name} — {ex.Message})."; descSource = "none"; Render(); } catch { }
        }
    }

    async Task LoadAsyncCore()
    {
        // description déjà vue : elle s'affiche tout de suite (cache disque), puis se met à jour si IGDB a changé
        try
        {
            var ce = DescCache.Get(game.Id);
            var mo0 = MetaOverrides.Get(game.Id)?.Description;
            if (!string.IsNullOrWhiteSpace(mo0)) { original = mo0; descSource = "moi"; webEnglish = false; translated = null; showingFr = false; LangBtn.Visibility = Visibility.Collapsed; Render(); }          // ma description écrite à la main : affichée tout de suite, sans attendre IGDB
            else if (ce != null && !string.IsNullOrWhiteSpace(ce.Desc))
            {
                original = ce.Desc; devNames = ce.Dev; pubNames = ce.Pub; descSource = "IGDB";
                if (!string.IsNullOrWhiteSpace(MetaOverrides.Get(game.Id)?.Description)) { original = MetaOverrides.Get(game.Id).Description; descSource = "moi"; }
                else if (main.Cfg.Translate) { var tr = main.Translator.Cached(game.Id); if (!string.IsNullOrWhiteSpace(tr)) { translated = tr; showingFr = true; LangBtn.Content = "Voir l'original"; } }
                Render();
            }
        }
        catch { }
        // tout ce qui ne dépend pas de la fiche IGDB démarre tout de suite, en parallèle
        var detailTask = main.Igdb.GameAsync(game.Id);
        try
        {
            _ = LoadStoresAsync();
            _ = LoadTtbAsync();
            _ = LoadExtrasBadgeAsync();
            ShowAchievements();
            LoadPrices();
            BuildSoluce();
            if (main.Ps3EntryOf(game) != null) AddPs3Button();
            if (main.EmuEntryOf(game) != null) AddEmuButton();
            if (game.Vr && !game.VrOnly && game.SteamLaunchId > 0) AddVrButton();
            else if (main.Rpcs3Ready && IsPs3Game()) _ = FindPs3EntryAsync();   // liste RPCS3 pas encore lue : on la lit puis le bouton apparaît
            if (main.Ps3EntryOf(game) != null || (main.Rpcs3Ready && IsPs3Game()))
            {
                Action onExit = () => Dispatcher.BeginInvoke(new Action(() => { if (IsLoaded && main.Ps3EntryOf(game) != null) ShowAchievements(); }));
                main.Ps3Exited += onExit; Closed += (_, _) => main.Ps3Exited -= onExit;      // jeu fermé : les trophées se mettent à jour tout seuls
            }
            _ = InitSteamAsync();
            _ = InitEpicAsync();
            _ = InitExtraAsync();
            StartXboxInstallWatch(false);          // au retour sur la fiche (après une installation) : INSTALLER devient JOUER
            _ = LoadCollectionsAsync();
        }
        catch (Exception ex0) { main.LogAdd("Fiche (éléments) : " + ex0); }

        JsonNode d = null;
        string err = null;
        try { d = await detailTask.WaitAsync(TimeSpan.FromSeconds(25)); }
        catch (Exception ex) { err = ex.Message; }
        if (!IsLoaded) return;
        _ = LoadRelatedAsync(d);
        _ = LoadMediaAsync(d);

        if (d != null)
        {
            var sb = new StringBuilder();
            string Names(JsonNode n) => string.Join(", ",
                (n as JsonArray ?? new JsonArray()).Select(x => IgdbClient.S(x?["name"])).Where(x => x != null));
            var dev = Names(d["developers"]);
            var pub = Names(d["publishers"]);
            if (dev.Length > 0) { devNames = dev; if (string.IsNullOrEmpty(game.Developers)) game.Developers = dev; }
            if (pub.Length > 0) { pubNames = pub; if (string.IsNullOrEmpty(game.Publishers)) { game.Publishers = pub; game.PubChecked = true; } }
            if (IgdbClient.I(d["metacritic"]) > 0) metaScore = IgdbClient.I(d["metacritic"]).ToString();
            if (IgdbClient.I(d["playtime"]) > 0) playAvg = IgdbClient.I(d["playtime"]) + " h";
            header = "";          // plus d'en-tête dans la description : tout est dans la colonne de gauche
            original = MetaOverrides.Get(game.Id)?.Description ?? IgdbClient.S(d["description_raw"]) ?? "Pas de description.";
            try { if (!string.IsNullOrWhiteSpace(IgdbClient.S(d["description_raw"]))) DescCache.Put(game.Id, IgdbClient.S(d["description_raw"]), dev, pub); } catch { }
        }
        else
        {
            original = $"Description indisponible ({err}).";
        }
        // pas de description IGDB (jeu local, fiche vide) : on la cherche sur Steam / Wikipédia
        var custom = MetaOverrides.Get(game.Id)?.Description;
        if (string.IsNullOrWhiteSpace(custom) && (d == null || string.IsNullOrWhiteSpace(IgdbClient.S(d["description_raw"]))))
        {
            Render();
            try
            {
                var wm = await MetaSources.FetchAsync(main.Igdb.Http, game, main.LogAdd, main.Cfg.IgdbId, main.Cfg.IgdbSecret);
                if (!IsLoaded) return;
                if (wm != null && !string.IsNullOrWhiteSpace(wm.Description))
                {
                    original = wm.Description; descSource = wm.Source; webEnglish = wm.English;
                    var sb2 = new StringBuilder();
                    if (!string.IsNullOrEmpty(wm.Developer)) devNames = wm.Developer;
                    if (!string.IsNullOrEmpty(wm.Publisher)) pubNames = wm.Publisher;
                    if (!string.IsNullOrEmpty(wm.Released)) sb2.AppendLine("Sortie : " + wm.Released);
                    if (wm.Genres.Count > 0) sb2.AppendLine("Genres : " + string.Join(", ", wm.Genres));
                    header = "";
                    if (game.Genres.Count == 0 && wm.Genres.Count > 0) game.Genres = wm.Genres;
                }
                else if (d == null) { descSource = "none"; original = "Pas de description trouvée (ni sur IGDB, ni sur Steam, ni sur Wikipédia). Tu peux en écrire une dans « Éditer métadonnées »."; }
            }
            catch (Exception ex) { main.LogAdd("Métadonnées web : " + ex.Message); }
        }
        var mine = MetaOverrides.Get(game.Id)?.Description;
        if (!string.IsNullOrWhiteSpace(mine)) { original = mine; descSource = "moi"; webEnglish = false; translated = null; showingFr = false; LangBtn.Visibility = Visibility.Collapsed; }
        Render();


        if ((d != null && descSource == "IGDB" || webEnglish) && main.Cfg.Translate && !string.IsNullOrWhiteSpace(original))
        {
            try
            {
                translated = await main.Translator.TranslateAsync(game.Id, original, cts.Token);
                if (!IsLoaded) return;
                showingFr = true;
                LangBtn.Content = "Voir l'original";
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                translateError = ex.Message;
                main.LogAdd($"Traduction : {ex.Message}");
            }
            if (IsLoaded) Render();
        }
    }

    readonly StackPanel devHost = new();
    string metaScore, playAvg;
    /// <summary>Lignes « Développeur » et « Éditeur » de la colonne de gauche (noms cliquables → jeux du studio dans Découvrir).</summary>
    void RefreshDevRows()
    {
        devHost.Children.Clear();
        void LinkRow(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush") });
            var v = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("TextBrush") };
            var names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int shown = Math.Min(names.Length, 3);
            for (int i = 0; i < shown; i++)
            {
                var nm = names[i];
                var run = new System.Windows.Documents.Run(nm) { Cursor = Cursors.Hand, TextDecorations = TextDecorations.Underline, ToolTip = "Voir tous les jeux de " + nm };
                run.MouseLeftButtonUp += (_, _) => { main.SearchLibraryFor(nm, game, navList); Close(); };
                v.Inlines.Add(run);
                if (i < shown - 1) v.Inlines.Add(new System.Windows.Documents.Run(", "));
            }
            if (names.Length > shown) v.Inlines.Add(new System.Windows.Documents.Run("  … +" + (names.Length - shown)) { Foreground = (Brush)FindResource("MutedBrush"), ToolTip = string.Join(", ", names.Skip(shown)) });
            Grid.SetColumn(v, 1); g.Children.Add(v);
            devHost.Children.Add(g);
        }
        LinkRow("Développeur", string.IsNullOrWhiteSpace(devNames) ? game.Developers : devNames);
        LinkRow("Éditeur", string.IsNullOrWhiteSpace(pubNames) ? game.Publishers : pubNames);
        void Plain(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush") });
            var v = new TextBlock { Text = value, FontSize = 12.5, Foreground = (Brush)FindResource("TextBrush") };
            Grid.SetColumn(v, 1); g.Children.Add(v);
            devHost.Children.Add(g);
        }
        Plain("Metacritic", metaScore);
        Plain("Durée moyenne", playAvg);
    }

    void Render()
    {
        try { RefreshDevRows(); } catch (Exception ex) { main.LogAdd("Liens studio : " + ex.Message); }
        bool fr = showingFr && translated != null;
        var prev = DescBox.Text;
        bool canTr = (descSource == "IGDB" || webEnglish) && !string.IsNullOrWhiteSpace(original);
        LangBtn.Visibility = canTr ? Visibility.Visible : Visibility.Collapsed;
        LangBtn.Content = translated == null ? "🌐 Traduire en français" : showingFr ? "Voir l'original" : "Voir la traduction";
        DescBox.Text = header + (fr ? translated : original)
            + (!fr && descSource == "IGDB" && translateError != null ? "\n\n(Traduction indisponible : " + translateError + ".)" : "");
        if (prev != null && prev.StartsWith("Chargement"))          // la description apparaît en fondu au lieu de « sauter » à l'écran
        { var an = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)); an.Completed += (_, _) => DescBox.BeginAnimation(OpacityProperty, null); DescBox.BeginAnimation(OpacityProperty, an); }
    }

    async void Lang_Click(object sender, RoutedEventArgs e)
    {
        if (translated == null)          // pas encore traduite (réglage de traduction automatique coupé) : on la traduit à la demande
        {
            LangBtn.IsEnabled = false; LangBtn.Content = "Traduction…";
            try { translated = await main.Translator.TranslateAsync(game.Id, original, cts.Token); showingFr = true; translateError = null; }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { translateError = ex.Message; main.LogAdd("Traduction : " + ex.Message); }
            if (!IsLoaded) return;
            LangBtn.IsEnabled = true; Render(); return;
        }
        showingFr = !showingFr;
        Render();
    }

    int moreOffset;
    readonly HashSet<int> relatedSeen = new();
    async void MoreRelated_Click(object sender, RoutedEventArgs e)
    {
        MoreRelatedBtn.IsEnabled = false; var old = MoreRelatedBtn.Content; MoreRelatedBtn.Content = "Recherche…";
        try
        {
            if (relatedSeen.Count == 0 && RelatedItems.ItemsSource is IEnumerable<Game> cur) foreach (var y in cur) relatedSeen.Add(y.Id);
            relatedSeen.Add(game.Id);
            var add = new List<Game>();
            for (int tries = 0; tries < 4 && add.Count < 10; tries++)
            {
                var page = await main.Igdb.MoreSimilarAsync(game, moreOffset, 20);
                moreOffset += 20;
                if (page.Count == 0) { moreOffset = 0; relatedSeen.Clear(); relatedSeen.Add(game.Id); break; }      // fin de la liste : on repart du début
                foreach (var g in page)
                    if (add.Count < 10 && relatedSeen.Add(g.Id)) add.Add(g);
            }
            if (!IsLoaded || add.Count == 0) { MoreRelatedBtn.Content = old; return; }
            foreach (var g in add) main.ApplyLibStatus(g);
            RelatedItems.ItemsSource = add;          // les nouveaux jeux remplacent les précédents
            foreach (var g in add) _ = LoadMiniAsync(g);
            MoreRelatedBtn.Content = old;
        }
        catch (Exception ex) { main.LogAdd("Jeux similaires : " + ex.Message); MoreRelatedBtn.Content = old; }
        finally { MoreRelatedBtn.IsEnabled = true; }
    }

    async Task LoadRelatedAsync(JsonNode detail)
    {
        try
        {
            var list = await main.Igdb.RelatedAsync(game.Id, detail);
            if (!IsLoaded || list.Count == 0) return;
            foreach (var g in list) main.ApplyLibStatus(g);
            RelatedItems.ItemsSource = list;
            RelatedTitle.Text = $"Jeux similaires  ·  {list.Count}";
            RelatedPanel.Visibility = Visibility.Visible;
            { var an = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)); an.Completed += (_, _) => RelatedPanel.BeginAnimation(OpacityProperty, null); RelatedPanel.BeginAnimation(OpacityProperty, an); }
            foreach (var g in list) _ = LoadMiniAsync(g);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { main.LogAdd($"Jeux similaires : {ex.Message}"); }
    }

    async Task LoadMediaAsync(JsonNode detail)
    {
        try
        {
            var media = await TrailerFinder.FindAsync(main, game);
            if (media.Count == 0 && IsLoaded) { await Task.Delay(2500); if (IsLoaded) media = await TrailerFinder.FindAsync(main, game); }          // rien au premier essai : un seul nouvel essai (échec réseau passager)
            if (!IsLoaded) return;
            if (media.Count == 0)
            {
                // IGDB n'a rien : on propose au moins la recherche de la bande-annonce
                MediaTitle.Text = "Captures et vidéos";
                MediaStrip.Children.Add(YoutubeButton());
                MediaBox.Visibility = Visibility.Visible;
                return;
            }
            int videos = media.Count(m => m.IsVideo);
            MediaTitle.Text = $"Captures et vidéos  ·  {media.Count - videos} image(s), {videos} vidéo(s)";
            for (int i = 0; i < media.Count; i++)
            {
                int idx = i;
                var m = media[i];
                var grid = new Grid { Width = 224, Height = 126, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, Background = Brushes.Black };
                var pic = new Image { Stretch = Stretch.UniformToFill };
                grid.Children.Add(pic);
                _ = SetThumbAsync(pic, m.Thumb ?? m.Url);
                if (m.IsVideo)
                {
                    grid.Children.Add(new Border
                    {
                        Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "▶", Foreground = Brushes.White, FontSize = 16,
                                                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                                Margin = new Thickness(3, 0, 0, 0) },
                    });
                }
                grid.ToolTip = m.IsVideo ? m.Title + " (clic : lecture)" : m.Title;
                grid.MouseLeftButtonUp += (_, _) =>
                {
                    // vidéos : lues directement sur la page ; images : visionneuse
                    new MediaWindow(this, game.Name, media, idx) { ForceFull = m.IsVideo }.Show();
                };
                MediaStrip.Children.Add(grid);
            }
            if (videos == 0) MediaStrip.Children.Insert(0, YoutubeButton());
            MediaBox.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            main.LogAdd($"Médias : {ex.Message}");
            try { if (IsLoaded && MediaStrip.Children.Count == 0) { MediaStrip.Children.Add(YoutubeButton()); MediaBox.Visibility = Visibility.Visible; } } catch { }
        }
    }

    // ---------------------------------------------------------------- lecture des vidéos directement sur la page
    Microsoft.Web.WebView2.Wpf.WebView2 videoWv;
    MediaElement videoMe;

    static string YtId(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:v=|youtu\.be/|/embed/)([\w-]{11})");
        return m.Success ? m.Groups[1].Value : null;
    }

    async void PlayInline(IgdbClient.MediaItem m)
    {
        VideoHost.Visibility = Visibility.Visible; VideoCloseBtn.Visibility = Visibility.Visible;
        try
        {
            var id = YtId(m.Url);
            if (id != null)
            {
                if (videoMe != null) { videoMe.Stop(); videoMe.Visibility = Visibility.Collapsed; }
                if (videoWv == null)
                {
                    videoWv = new Microsoft.Web.WebView2.Wpf.WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
                    VideoGrid.Children.Insert(0, videoWv);
                    var folder = System.IO.Path.Combine(Paths.Data, "webview");
                    System.IO.Directory.CreateDirectory(folder);
                    var env = await WebEnv.GetAsync();
                    await videoWv.EnsureCoreWebView2Async(env);
                }
                videoWv.Visibility = Visibility.Visible;
                YoutubePlayer.Play(videoWv.CoreWebView2, id);
            }
            else
            {
                if (videoWv != null) { videoWv.CoreWebView2?.Navigate("about:blank"); videoWv.Visibility = Visibility.Collapsed; }
                if (videoMe == null)
                {
                    videoMe = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform };
                    VideoGrid.Children.Insert(0, videoMe);
                }
                videoMe.Visibility = Visibility.Visible;
                videoMe.Source = new Uri(m.Url);
                videoMe.Play();
            }
        }
        catch (Exception ex)
        {
            main.LogAdd("Vidéo : " + ex.Message);
            VideoHost.Visibility = Visibility.Collapsed; VideoCloseBtn.Visibility = Visibility.Collapsed;
            MainWindow.OpenUrl(MainWindow.VideoOnlyUrl(m.Url));       // à défaut : navigateur, la vidéo seule
        }
    }

    void StopInline()
    {
        try { videoWv?.CoreWebView2?.Navigate("about:blank"); } catch { }
        try { videoMe?.Stop(); } catch { }
    }

    void VideoClose_Click(object sender, RoutedEventArgs e)
    {
        StopInline();
        VideoHost.Visibility = Visibility.Collapsed; VideoCloseBtn.Visibility = Visibility.Collapsed;
    }

    bool docked, undocked;
    FrameworkElement dockRoot; PresentationSource dockSrc;

    /// <summary>Colle la fiche sur la zone de la fenêtre principale : sans bordure, hors barre des tâches, elle suit la fenêtre quand on la déplace ou la redimensionne.</summary>
    void DockOnMain()
    {
        try
        {
            var root = main.Content as FrameworkElement;
            var src = PresentationSource.FromVisual(main);
            if (root == null || src == null || !main.IsVisible || main.WindowState == WindowState.Minimized) { WindowState = WindowState.Maximized; return; }
            docked = true; dockRoot = root; dockSrc = src;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual; WindowState = WindowState.Normal;
            FitDock();
            main.LocationChanged += (_, _) => FitDock();
            main.SizeChanged += (_, _) => FitDock();
            main.StateChanged += (_, _) => { if (!docked) return; if (main.WindowState == WindowState.Minimized) Hide(); else { Show(); FitDock(); } };
            Closed += (_, _) => { docked = false; try { main.Activate(); } catch { } };          // fenêtre fermée : ses événements ne la rouvrent plus
        }
        catch { docked = false; WindowState = WindowState.Maximized; }
    }

    void FitDock()
    {
        if (!docked || dockRoot == null || dockSrc == null) return;
        try
        {
            var tl = dockSrc.CompositionTarget.TransformFromDevice.Transform(dockRoot.PointToScreen(new Point(0, 0)));
            Left = tl.X; Top = tl.Y; Width = dockRoot.ActualWidth; Height = dockRoot.ActualHeight;
        }
        catch { }
    }

    /// <summary>Fiche détachée : vraie fenêtre (barre de titre, réduire / agrandir / restaurer, redimensionnable, dans la barre des tâches).</summary>
    void Undock()
    {
        docked = false; undocked = true;
        WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = true;
        double w = Math.Min(1200, Math.Max(800, dockRoot.ActualWidth - 120)), h = Math.Min(800, Math.Max(560, dockRoot.ActualHeight - 100));
        Left = main.Left + (main.ActualWidth - w) / 2; Top = main.Top + (main.ActualHeight - h) / 2; Width = w; Height = h;
        MinWidth = 700; MinHeight = 480;
        MaxBtn.Content = "❐"; MaxBtn.ToolTip = "Ancrer sur la fenêtre principale";
    }

    void Redock()
    {
        if (dockRoot == null) return;
        WindowState = WindowState.Normal; MinWidth = 0; MinHeight = 0;
        docked = true; undocked = false;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        FitDock();
        MaxBtn.Content = "▢"; MaxBtn.ToolTip = "Détacher en fenêtre (réduire, agrandir, redimensionner)";
    }

    async Task SetThumbAsync(Image pic, string url)
    {
        try
        {
            var bs = await main.Covers.ThumbAsync(url, 448);
            if (bs != null && IsLoaded) pic.Source = bs;
        }
        catch (Exception ex) { main.LogAdd($"Vignette : {ex.Message}"); }
    }

    Button YoutubeButton()
    {
        var b = new Button { Content = "▶  Bande-annonce sur YouTube", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += async (_, _) =>
        {
            // cherche la bande-annonce et la lit directement dans la page (plus d'ouverture de YouTube)
            try
            {
                b.IsEnabled = false;
                var found = await TrailerFinder.FindAsync(main, game);
                var v = found.FirstOrDefault(x => x.IsVideo);
                if (v != null) new MediaWindow(this, game.Name, found, found.IndexOf(v)) { ForceFull = true }.Show(); else main.SetStatusText("Aucune bande-annonce trouvée pour ce jeu.");
            }
            catch (Exception ex) { main.LogAdd("Bande-annonce : " + ex.Message); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }

    /// <summary>Cases à cocher de mes collections (enregistrées sur ce PC).</summary>
    async Task LoadCollectionsAsync()
    {
        await Task.CompletedTask;
        // (pas de test « IsLoaded » : la fiche appelle ceci depuis son constructeur, avant le chargement, et les collections n'apparaissaient plus)
        CollPanel.Children.Clear();
        var cols = main.CollectionsData.Collections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var text = (Brush)FindResource("TextBrush"); var muted = (Brush)FindResource("MutedBrush");
        var accent = (Brush)FindResource("AccentBrush"); var card = (Brush)FindResource("CardBrush");

        var line = (Brush)FindResource("LineBrush");
        var onBg = new SolidColorBrush(Color.FromArgb(0x30, 0x7c, 0x5c, 0xff));
        var rows = new List<(Border Row, string Name)>();

        // une ligne par collection, pleine largeur : logo, nom, et une pastille ronde à cocher à droite
        Border Row(CollectionData c, string fam)
        {
            bool emuCol = fam == "Émulation"; var gnm = MainWindow.NormName(game.Name);
            bool on = c.Games.Any(x => x.Id == game.Id) || (gnm.Length > 2 && c.Games.Any(x => MainWindow.NormName(x.Name) == gnm));          // reconnu aussi par le nom (même jeu, fiche locale ou IGDB)
            var dock = new DockPanel { LastChildFill = true };
            var logo = PlatformIcons.Create(PlatformIcons.KeyOf(c.Name) != "pad" ? c.Name : (fam == "Rétro" ? "sega" : fam), 18, text);
            logo.Margin = new Thickness(0, 0, 9, 0); logo.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(logo, Dock.Left); dock.Children.Add(logo);
            var tick = new TextBlock { Text = "✓", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var sw = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Child = tick };
            DockPanel.SetDock(sw, Dock.Right); dock.Children.Add(sw);
            dock.Children.Add(new TextBlock { Text = c.Shown, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 4), Cursor = System.Windows.Input.Cursors.Hand, Child = dock, BorderThickness = new Thickness(1) };
            bool hover = false;
            void Paint()
            {
                tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                sw.Background = on ? accent : Brushes.Transparent; sw.BorderBrush = on ? accent : muted;
                row.Background = on ? onBg : (hover ? card : Brushes.Transparent);
                row.BorderBrush = on ? accent : (hover ? line : Brushes.Transparent);
            }
            Paint();
            bool busy = false;
            row.MouseEnter += (_, _) => { hover = true; Paint(); };
            row.MouseLeave += (_, _) => { hover = false; Paint(); };
            row.MouseLeftButtonUp += async (_, _) =>
            {
                if (busy || emuCol) return;          // collections d'émulation : tenues à jour toutes seules d'après les dossiers de ROM
                busy = true; row.IsEnabled = false; row.Opacity = 0.6;
                bool want = !on;
                bool ok = await main.SetInCollectionAsync(c, game, want);
                if (ok) on = want;                     // IGDB a refusé : on garde l'état réel
                row.IsEnabled = true; row.Opacity = 1; Paint(); busy = false;
                UpdateCollSummary();
            };
            if (emuCol) row.ToolTip = "Géré automatiquement d'après tes dossiers de ROM";
            rows.Add((row, c.Shown ?? c.Name));
            return row;
        }

        var flow = new StackPanel();
        CollPanel.Children.Add(flow);
        var sections = new List<(TextBlock Head, StackPanel Panel)>();
        TextBox search = null;
        if (cols.Count > 6)
        {
            search = new TextBox { Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(8, 6, 8, 6), FontSize = 12.5, ToolTip = "Chercher une plateforme" };
            flow.Children.Add(search);
            flow.Children.Add(new TextBlock { Text = "🔎  Tape pour filtrer les plateformes", FontSize = 10.5, Foreground = muted, Margin = new Thickness(2, 0, 0, 2) });
        }
        var gnAll = MainWindow.NormName(game.Name);
        bool InCol(CollectionData cc) => cc.Games.Any(g => g.Id == game.Id) || (gnAll.Length > 2 && cc.Games.Any(g => MainWindow.NormName(g.Name) == gnAll));
        // chaque famille a son titre ; les collections qui contiennent déjà ce jeu passent en premier
        void Section(string emoji, string title, IEnumerable<(CollectionData C, string Fam)> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var head = new TextBlock { Text = $"{emoji} {title}  ·  {list.Count(x => InCol(x.C))}/{list.Count}", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = muted, Margin = new Thickness(0, 10, 0, 6) };
            flow.Children.Add(head);
            var sp = new StackPanel();
            foreach (var x in list.OrderByDescending(x => InCol(x.C))) sp.Children.Add(Row(x.C, x.Fam));
            flow.Children.Add(sp);
            sections.Add((head, sp));
        }

        var withFam = cols.Select(c => (C: c, Fam: MainWindow.FamilyOf(c.Name))).ToList();
        string[] pcOrder = { "steam", "epic", "gog", "ubisoft", "ea", "origin", "xbox", "battle", "stove", "amazon", "itch", "rockstar" };
        int PcRank(string n) { var l = n.ToLowerInvariant(); for (int i = 0; i < pcOrder.Length; i++) if (l.Contains(pcOrder[i])) return i; return pcOrder.Length; }
        Section("🖥", "PC", withFam.Where(x => x.Fam == "PC").OrderBy(x => PcRank(x.C.Name)).ThenBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase));
        Section("🎮", "CONSOLES", withFam.Where(x => x.Fam != "PC" && x.Fam != "Abonnement" && x.Fam != "Émulation" && x.Fam != "Recompilation").OrderBy(x => Array.IndexOf(new[] { "PlayStation", "Xbox", "Nintendo", "Rétro", "Autres" }, x.Fam)).ThenBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase));
        Section("🕹", "ÉMULATION", withFam.Where(x => x.Fam == "Émulation").OrderBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase));
        if (search != null)
            search.TextChanged += (_, _) =>
            {
                var q = MainWindow.NormName(search.Text ?? "");
                foreach (var r in rows) r.Row.Visibility = q.Length == 0 || MainWindow.NormName(r.Name).Contains(q) ? Visibility.Visible : Visibility.Collapsed;
                foreach (var s2 in sections) s2.Head.Visibility = s2.Panel.Children.Cast<UIElement>().Any(e => e.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
            };

        CollBox.Visibility = Visibility.Visible;
        UpdateCollSummary();
    }

    /// <summary>Résumé court : seules les collections qui contiennent ce jeu ; « Modifier » déplie la liste complète.</summary>
    void UpdateCollSummary()
    {
        try
        {
            CollSummary.Children.Clear();
            var text = (Brush)FindResource("TextBrush"); var muted = (Brush)FindResource("MutedBrush");
            var gn = MainWindow.NormName(game.Name); var mine = main.CollectionsData.Collections.Where(c => c.Games.Any(x => x.Id == game.Id) || (gn.Length > 2 && c.Games.Any(x => MainWindow.NormName(x.Name) == gn))).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();          // collection d'émulation reconnue aussi par le nom du jeu (fiche IGDB d'un autre numéro)
            if (mine.Count == 0) { CollSummary.Children.Add(new TextBlock { Text = "Aucune plateforme choisie : clique sur « Modifier ».", Foreground = muted, FontSize = 13 }); return; }
            foreach (var c in mine)
            {
                var fam = MainWindow.FamilyOf(c.Name);
                bool compact = mine.Count > 2;          // plus de 2 collections : seulement les logos (le nom s'affiche au survol), pour gagner de la place
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var logo = PlatformIcons.Create(PlatformIcons.KeyOf(c.Name) != "pad" ? c.Name : (fam == "Rétro" ? "sega" : fam), compact ? 17 : 18, text);
                if (!compact) logo.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(logo);
                if (!compact) row.Children.Add(new TextBlock { Text = c.Shown, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = text, VerticalAlignment = VerticalAlignment.Center });
                CollSummary.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = compact ? new Thickness(7, 5, 7, 5) : new Thickness(9, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), ToolTip = c.Shown, Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1), Child = row });
            }
        }
        catch { }
    }

    /// <summary>Carte « DLC, extensions et patchs » sous la durée pour finir le jeu (cachée s'il n'y a rien).</summary>
    async Task LoadExtrasBadgeAsync()
    {
        try
        {
            var (text, tip, links) = await main.ExtrasBadgeAsync(game);
            if (text == null) return;
            if (ExtrasHead.Parent is Panel hp)
            {
                for (int i = hp.Children.Count - 1; i >= 0; i--) if (hp.Children[i] is WrapPanel w0 && Equals(w0.Tag, "pills")) hp.Children.RemoveAt(i);
                var pills = MainWindow.ExtrasPills(text, 14, main.ExtrasClicks(game, tip, links)); pills.Tag = "pills"; pills.Margin = new Thickness(0, 4, 0, 0);
                hp.Children.Insert(hp.Children.IndexOf(ExtrasHead), pills);
            }
            ExtrasHead.Visibility = Visibility.Collapsed; ExtrasBody.Visibility = Visibility.Collapsed; ExtrasLinks.Visibility = Visibility.Collapsed;
            ExtrasCard.Visibility = Visibility.Visible;
        }
        catch { }
    }

    /// <summary>Durée pour finir le jeu (IGDB) dans sa propre carte ; le lien ouvre HowLongToBeat pour ce jeu.</summary>
    async Task LoadTtbAsync()
    {
        try
        {
            TtbInfo.Text = "Recherche de la durée…";
            var r = await main.Igdb.TimeToBeatAsync(game.Id);
            if (r != null && r.Value.Fast > 1440000) r = null;          // durée absurde (plus de 400 h) : donnée IGDB fausse
            string ttbSrc = "IGDB";
            if (r == null) { TtbInfo.Text = "Pas de durée chez IGDB : recherche sur HowLongToBeat…"; r = await HltbClient.LookupAsync(game.Name); ttbSrc = "HowLongToBeat";
                if (r == null) { var rp = await HltbClient.RawgPlaytimeAsync(game.Name, main.Cfg.RawgKey); if (rp != null) { r = (0, rp.Value, 0); ttbSrc = "RAWG, durée moyenne de jeu"; } }
            }
            TtbGrid.Children.Clear();
            if (r == null) { TtbInfo.Text = "Pas de durée connue (IGDB et HowLongToBeat) : clique ici pour la chercher sur HowLongToBeat."; return; }
            static string F(int sec) => sec <= 0 ? "—" : sec < 3600 ? $"{Math.Max(1, sec / 60)} min" : $"{Math.Round(sec / 3600.0 * 2) / 2:0.#} h";
            void Tile(string value, string label)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                sp.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("TextBrush") });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap });
                TtbGrid.Children.Add(sp);
            }
            Tile(F(r.Value.Fast), "Histoire principale");
            Tile(F(r.Value.Normal), "Histoire + extras");
            Tile(F(r.Value.Full), "100 % (complétiste)");
            TtbInfo.Text = "Durées moyennes des joueurs (source " + ttbSrc + ").";
        }
        catch (Exception ex) { TtbInfo.Text = "Durée indisponible (" + ex.Message + ") : clique ici pour la chercher sur HowLongToBeat."; }
    }

    void Ttb_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainWindow.OpenUrl("https://howlongtobeat.com/?q=" + Uri.EscapeDataString(game.Name));


    bool collWired; DateTime collClosedAt = DateTime.MinValue;

    /// <summary>« Modifier » ouvre la liste dans une fenêtre flottante : la fiche ne s'allonge plus.</summary>
    void CollToggle_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!collWired)
        {
            collWired = true;
            CollPop.Closed += (_, _) => { collClosedAt = DateTime.UtcNow; CollToggle.Text = "Modifier ▾"; UpdateCollSummary(); };
        }
        if ((DateTime.UtcNow - collClosedAt).TotalMilliseconds < 300) return;          // le clic qui vient de fermer la liste ne la rouvre pas
        CollPop.IsOpen = true; CollToggle.Text = "Terminer ▴";
    }


    /// <summary>Petit bouton ⟳ : relit Exophase / RPCS3 maintenant, puis recharge la liste des succès de ce jeu.</summary>
    async void AchRefresh_Click(object sender, RoutedEventArgs e)
    {
        AchRefreshBtn.IsEnabled = false;
        var spin = new System.Windows.Media.RotateTransform(0);
        AchRefreshBtn.RenderTransformOrigin = new Point(0.5, 0.5); AchRefreshBtn.RenderTransform = spin;
        spin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        AchInfo("Actualisation des succès…");
        try { await main.RefreshAchNowAsync(); }
        catch (Exception ex) { main.LogAdd("Actualisation des succès : " + ex.Message); }
        if (!IsLoaded) return;
        achExpanded = false;
        ShowAchievements();
        spin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        AchRefreshBtn.RenderTransform = null;
        AchRefreshBtn.IsEnabled = true;
    }

    /// <summary>Ouvre la vraie page des succès du jeu sur Exophase dans une fenêtre de Sanctuary (état exact de ton profil).</summary>
    /// <summary>Vrai si ce jeu n'a pas de source directe (Steam, Xbox, RetroAchievements, RPCS3) : on reprend alors la page Exophase.</summary>
    // la liste des succès ne défile pas toute seule : la molette fait défiler la fiche
    void AchInner_Wheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        e.Handled = true;
        InfoScroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }

    void DescMore_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        bool expanded = double.IsPositiveInfinity(DescBox.MaxHeight);
        DescBox.MaxHeight = expanded ? 150 : double.PositiveInfinity;
        DescMore.Text = expanded ? "Lire la suite ▾" : "Réduire ▴";
    }

    bool UseExophasePage(AchGame g)
    {
        return false;          // plus de page Exophase intégrée : la liste des succès de Sanctuary pour toutes les plateformes
#pragma warning disable CS0162
        if (g.Source != "exo") return false;
        var det = MainWindow.NormName(g.Detail ?? "");
        var cfg = main.Cfg;
        if (det.Contains("xbox") && !string.IsNullOrWhiteSpace(cfg.XblKey)) return false;
        if (det.Contains("retro") && !string.IsNullOrWhiteSpace(cfg.RaUser) && !string.IsNullOrWhiteSpace(cfg.RaKey)) return false;
        if ((det.Contains("steam") || det == "pc" || det.Contains("windows")) && !string.IsNullOrWhiteSpace(cfg.SteamKey) && !string.IsNullOrWhiteSpace(cfg.SteamUser)) return false;
        if (det.Contains("ps3") || det.Contains("playstation3")) return !main.Rpcs3Ready;
        // jeux PC (GOG, Epic, Ubisoft, EA…) : même liste d'icônes que Steam (lue sur Exophase), pas la page web intégrée
        if (det.Contains("gog") || det.Contains("epic") || det.Contains("ubisoft") || det.Contains("uplay") || det == "ea" || det.Contains("ea app") || det.Contains("origin") || det == "pc" || det.Contains("windows") || det.Contains("steam")) return false;
        return true;
#pragma warning restore CS0162
    }

    /// <summary>Jeu RPCS3 dont le nom ne correspond pas : on choisit à la main le jeu dans la liste des trophées de RPCS3.</summary>
    void AchLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sets = main.Rpcs3Sets();
            var menu = new ContextMenu { PlacementTarget = AchLinkBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var keyAll = Rpcs3Client.NameKey(main.Ps3TrophyName(game));
            var none = new MenuItem { Header = "🚫  Aucun trophée pour ce jeu" };
            none.Click += (_, _) => { main.Cfg.Ps3TrophyLinks ??= new(); main.Cfg.Ps3TrophyLinks[keyAll] = "none"; main.Cfg.Save(); ShowAchievements(); };
            menu.Items.Add(none);
            var autoI = new MenuItem { Header = "↺  Automatique" };
            autoI.Click += (_, _) => { main.Cfg.Ps3TrophyLinks?.Remove(keyAll); main.Cfg.Save(); ShowAchievements(); };
            menu.Items.Add(autoI); menu.Items.Add(new Separator());
            if (sets.Count == 0) menu.Items.Add(new MenuItem { Header = "Aucun trophée trouvé dans RPCS3", IsEnabled = false });
            foreach (var (id, title, got, total) in sets.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                var key = Rpcs3Client.NameKey(main.Ps3TrophyName(game));
                var item = new MenuItem { Header = $"{title}   ({got} / {total})" };
                var dirId = id;
                item.Click += (_, _) => { main.Cfg.Ps3TrophyLinks ??= new(); main.Cfg.Ps3TrophyLinks[key] = dirId; main.Cfg.Save(); ShowAchievements(); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        catch (Exception ex) { main.LogAdd("Choix des trophées : " + ex.Message); }
    }

    void AchExo_Click(object sender, RoutedEventArgs e)
    {
        if (achGameView == null) return;
        try { new ExophaseViewWindow(this, achGameView, main.Exo.GamePageUrls(achGameView)).Show(); }
        catch (Exception ex) { main.LogAdd("Page Exophase : " + ex.Message); }
    }

    async Task ShowRaIfRecognizedAsync(AchGame raGame)
    {
        bool notRecognized = false;
        try { notRecognized = await main.RaVersionNotRecognizedAsync(game); } catch { }
        if (notRecognized || !IsLoaded) return;
        AchTitle.Text = "🏆 Succès RetroAchievements";
        AchBar.Visibility = Visibility.Collapsed; AchSub.Text = "";
        AchBox.Visibility = Visibility.Visible; AchListBox.Visibility = Visibility.Visible;
        _ = LoadAchListAsync(raGame);
    }

    void ShowAchievements()
    {
        AchExoBtn.Visibility = Visibility.Collapsed; AchLinkBtn.Visibility = Visibility.Collapsed; achGameView = null; AchWebHost.Visibility = Visibility.Collapsed;
        var all = main.AchData.AllGames;
        var hits = main.AchGamesFor(game);          // mêmes données et même rapprochement que la page Succès
        if (hits.Count > 0 && hits.All(a => a.Total == 0)) { AchBox.Visibility = Visibility.Collapsed; return; }      // 0 / 0 succès : rien à afficher
        hits = hits.Where(a => a.Total > 0).ToList();
        var tlink = main.TrophyLinkOf(game);
        if ((main.Ps3EntryOf(game) != null && main.Rpcs3Ready) || (tlink != null && tlink != "none"))
        {
            // jeu RPCS3 : trophées de RPCS3 uniquement (Exophase ne gère pas RPCS3) : trophées lus directement dans le dossier de RPCS3 (toujours à jour)
            if (main.Cfg.Ps3TrophyLinks != null && main.Cfg.Ps3TrophyLinks.TryGetValue(Rpcs3Client.NameKey(main.Ps3TrophyName(game)), out var lk) && lk == "none")
            { AchTitle.Text = "🏆 Trophées PS3 (RPCS3)"; AchBar.Visibility = Visibility.Collapsed; AchBox.Visibility = Visibility.Collapsed; return; }
            AchListBox.Visibility = Visibility.Visible;
            AchTitle.Text = "🏆 Trophées PS3 (RPCS3)";
            AchBar.Visibility = Visibility.Collapsed;
            AchSub.Text = "";
            AchBox.Visibility = Visibility.Visible;
            AchListBox.Visibility = Visibility.Visible;
            _ = LoadAchListAsync(new AchGame { Source = "rpcs3", Name = main.Ps3TrophyName(game), Detail = "PS3" });
            return;
        }
        if (hits.Count == 0 && main.RaEmuGame(game) is { } raGame)
        {
            AchBox.Visibility = Visibility.Collapsed;          // affiché seulement si ta version est reconnue par RetroAchievements
            _ = ShowRaIfRecognizedAsync(raGame);
            return;
        }
        if (hits.Count == 0 && main.XboxPcAchGame(game) is { } xbGame)
        {
            AchTitle.Text = "🏆 Succès Xbox";
            AchBar.Visibility = Visibility.Collapsed; AchSub.Text = "";
            AchBox.Visibility = Visibility.Visible; AchListBox.Visibility = Visibility.Visible;
            _ = LoadAchListAsync(xbGame);
            return;
        }
        if (hits.Count == 0)
        {
            AchBox.Visibility = Visibility.Collapsed;          // pas de succès connus : rien à afficher (comme dans le Big Picture)
            return;
        }
        try { main.LogAdd($"Fiche « {game.Name} » : succès liés → " + string.Join(" | ", hits.Select(h => $"« {h.Name} » ({h.Source}, {h.Earned}/{h.Total})"))); } catch { }
        var a0 = hits.OrderByDescending(a => a.Earned).First();
        int earned = hits.Sum(a => a.Earned), total = hits.Sum(a => a.Total);
        int pct = total > 0 ? (int)Math.Round(100.0 * earned / total) : 0;
        AchTitle.Text = $"🏆 Mes succès : {earned} / {total} ({pct} %)" + (a0.Complete ? "  ⭐ 100 %" : "");
        AchBar.Value = pct;
        AchSub.Text = string.Join("\n", hits.Select(a =>
            $"{(string.IsNullOrEmpty(a.Detail) ? a.SourceLabel : a.Detail)} · {a.Earned} / {a.Total}"
            + (a.Last > 0 ? "  ·  dernière activité : " + DateTimeOffset.FromUnixTimeSeconds((long)a.Last).LocalDateTime.ToString("dd/MM/yyyy") : "")));
        AchBox.Visibility = Visibility.Visible;
        var withLinks = hits.FirstOrDefault();
        achGameView = withLinks;
        if (withLinks != null && UseExophasePage(withLinks))
        {
            // plateformes gérées par Exophase : sa page des succès est reprise telle quelle dans la fiche du jeu
            AchListBox.Visibility = Visibility.Collapsed; AchBar.Visibility = Visibility.Visible;
            AchWebHost.Visibility = Visibility.Visible; AchExoBtn.Visibility = Visibility.Visible;          // « Voir sur Exophase » reste disponible si la liste ne se lit pas
            if (AchWebHost.Child == null)
            {
                var pane = new ExophasePane(); AchWebHost.Child = pane;
                pane.Load(withLinks, main.Exo.GamePageUrls(withLinks));
            }
            return;
        }
        AchWebHost.Visibility = Visibility.Collapsed;
        AchListBox.Visibility = Visibility.Visible;
        if (withLinks != null) _ = LoadAchListAsync(withLinks);

    }

    // ------------------------------------------------------------------ liste des succès, un par un
    List<AchItem> achItems = new();
    string achSource;
    AchGame achGameView;
    string achFilter = "all";
    static string AchItemsFile => System.IO.Path.Combine(Paths.Data, "ach_items.json");
    static readonly object achFileGate = new();

    bool achExpanded, achExpandedNo;          // dépliage séparé : débloqués / verrouillés
    int steamAppId;
    async Task InitSteamAsync()
    {
        try
        {
            if (string.IsNullOrEmpty(game.Status)) return;                 // seulement les jeux de ma bibliothèque
            main.ApplyLaunch(game);
            var ownedSt = main.StoresOf(game);
            if (!ownedSt.Contains("Steam") && game.SteamLaunchId == 0 && ownedSt.Count > 0) return;      // je possède le jeu ailleurs, pas sur Steam ; si aucune boutique n'est connue, on regarde si IGDB le place sur Steam
            if (game.SteamLaunchId > 0)                                    // installé sur ce PC : JOUER tout de suite
            {
                steamAppId = game.SteamLaunchId; SteamBtn.Tag = "JOUER"; SteamBtn.Content = game.Vr && game.VrOnly ? "VIA STEAM VR" : "VIA STEAM"; SteamBtn.Visibility = Visibility.Visible; return;
            }
            var id = await main.Igdb.SteamAppIdAsync(game.Id) ?? 0;
            if (id == 0 && !ownedSt.Contains("Steam")) return;          // boutique inconnue et jeu absent de Steam : pas de bouton
            if (IsLoaded) { steamAppId = id; SteamBtn.Tag = "INSTALLER"; SteamBtn.Visibility = Visibility.Visible; }
        }
        catch (Exception ex) { main.LogAdd("Fiche (bouton Steam) : " + ex.Message); }
    }

    sealed class PlatInfo { public string Store, From, To, Action, Label; }
    System.Windows.Threading.DispatcherTimer platTimer;

    // ---- progression de l'installation (GOG / Epic / Amazon / IndieGala), juste sous le bloc JOUER / INSTALLER
    Border instBox; TextBlock instStore, instPct, instInfo; NiceBar instBar; Button instCancel, instPause, instResume, instOpen, uninstBtn;

    void BuildInstBox()
    {
        var accent = Color.FromRgb(0x7c, 0x5c, 0xff); var accent2 = Color.FromRgb(0x4d, 0xd0, 0xff);
        instStore = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(accent2) };
        instPct = new TextBlock { Text = "0 %", FontSize = 30, FontWeight = FontWeights.Black, Foreground = Brushes.White, FontFamily = new FontFamily("Bahnschrift, Segoe UI") };
        instBar = new NiceBar(accent, accent2) { Margin = new Thickness(0, 4, 0, 6) };
        instInfo = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(0xb0, 255, 255, 255)) };
        instPause = new Button { Content = "⏸  Pause", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 8, 0), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
        instPause.Click += (_, _) => { try { MainWindow.InstState st; lock (MainWindow.InstallStates) { MainWindow.InstallStates.TryGetValue(game.Id, out st); } st?.Pause?.Invoke(); UpdateInstBox(); } catch { } };
        instResume = new Button { Content = "▶  Reprendre", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 8, 0), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
        instResume.Click += (_, _) => { try { MainWindow.InstState st; lock (MainWindow.InstallStates) { MainWindow.InstallStates.TryGetValue(game.Id, out st); } st?.Resume?.Invoke(); UpdateInstBox(); } catch { } };
        instOpen = new Button { Content = "Ouvrir l'application", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 8, 0), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
        instOpen.Click += (_, _) => { try { MainWindow.InstState st; lock (MainWindow.InstallStates) { MainWindow.InstallStates.TryGetValue(game.Id, out st); } st?.Open?.Invoke(); } catch { } };
        instCancel = new Button { Content = "⏹  Arrêter", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand };
        instCancel.Click += (_, _) => { try { lock (MainWindow.InstallStates) { if (MainWindow.InstallStates.TryGetValue(game.Id, out var st)) st.Cancel?.Invoke(); } } catch { } };
        var sp = new StackPanel(); sp.Children.Add(instStore); sp.Children.Add(instPct); sp.Children.Add(instBar); sp.Children.Add(instInfo);
        var instBtns = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };          // à la ligne si la colonne est étroite
        instBtns.Children.Add(instPause); instBtns.Children.Add(instResume); instBtns.Children.Add(instOpen); instBtns.Children.Add(instCancel); sp.Children.Add(instBtns);
        instBox = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(14, 10, 14, 12), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x15, 0x19, 0x22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B)), Child = sp };
        int i = SideCol.Children.IndexOf(PlatRow);
        SideCol.Children.Insert(i >= 0 ? i + 1 : SideCol.Children.Count, instBox);
        uninstBtn = new Button { Content = "🗑  Désinstaller", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(0, 6, 0, 6), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand,
            Foreground = new SolidColorBrush(Color.FromRgb(0xff, 0x8a, 0x8a)), Background = new SolidColorBrush(Color.FromArgb(0x22, 0xff, 0x40, 0x40)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, 0xff, 0x60, 0x60)), BorderThickness = new Thickness(1) };
        uninstBtn.Click += (_, _) => main.UninstallGame(game, this);
        ActionsHost.Children.Insert(Math.Max(0, ActionsHost.Children.IndexOf(RemoveBtn)), uninstBtn);          // avec « Retirer », à l'écart de « Éditer »
    }

    MainWindow.InstState instRefreshed;

    void UpdateInstBox()
    {
        try
        {
            MainWindow.InstState st;
            lock (MainWindow.InstallStates) { if (!MainWindow.InstallStates.TryGetValue(game.Id, out st)) st = null; }
            // installation terminée : INSTALLER devient JOUER tout de suite (sans attendre le prochain contrôle périodique)
            if (st != null && st.Done && st.Ok && !ReferenceEquals(st, instRefreshed))
            {
                instRefreshed = st; xboxLastCheck = DateTime.MinValue;
                if (xboxWatch == null) StartXboxInstallWatch(false);
                _ = CheckXboxInstalledAsync();
            }
            bool busy = st != null && !st.Done;
            uninstBtn.Visibility = !busy && main.EmuEntryOf(game) == null && MainWindow.IsPcInstalled(game) ? Visibility.Visible : Visibility.Collapsed;
            if (st == null || (st.Done && (DateTime.UtcNow - st.End).TotalSeconds > (st.Ok ? 20 : 90))) { instBox.Visibility = Visibility.Collapsed; return; }
            instBox.Visibility = Visibility.Visible;
            instStore.Text = st.Store;
            instBar.IsIndeterminate = st.Pct < 0 && !st.Done;
            if (st.Pct >= 0) { instBar.Value = st.Pct; instPct.Text = $"{Math.Floor(st.Pct):0} %"; } else if (!st.Done) instPct.Text = "…";          // 99,9 ne s'affiche plus « 100 % »
            instInfo.Text = (st.Paused ? "⏸ en pause  ·  " : "") + st.Info;
            instPause.Visibility = !st.Done && st.Pause != null ? Visibility.Visible : Visibility.Collapsed;
            instResume.Visibility = !st.Done && st.Resume != null ? Visibility.Visible : Visibility.Collapsed;          // toujours proposé : utile aussi si Steam est resté gelé après un redémarrage de Sanctuary
            instOpen.Visibility = !st.Done && st.Open != null ? Visibility.Visible : Visibility.Collapsed;
            instCancel.Visibility = st.Done || st.Cancel == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { }
    }
    string platSig = "";

    /// <summary>Un seul moyen de jouer : la grande bannière. Plusieurs plateformes : des blocs ronds alignés à l'horizontale (logo + JOUER / INSTALLER).</summary>
    void RelayoutPlatforms()
    {
        try
        {
            var items = new List<(PlatInfo Info, Button Btn)>();
            if (SteamBtn.Visibility == Visibility.Visible) items.Add((new PlatInfo { Store = "Steam", From = "#00c853", To = "#00acc1", Action = SteamBtn.Tag as string ?? "JOUER", Label = game.Vr && game.VrOnly && game.SteamLaunchId > 0 ? "STEAM VR" : "Steam" }, SteamBtn));
            if (EpicBtn.Visibility == Visibility.Visible) items.Add((new PlatInfo { Store = "Epic", From = "#4b5563", To = "#1f2430", Action = EpicBtn.Tag as string ?? "JOUER", Label = "Epic Games" }, EpicBtn));
            foreach (var ch in ExtraBtns.Children) if (ch is Button eb && eb.Tag is PlatInfo pi && eb.Visibility == Visibility.Visible) items.Add((pi, eb));
            var sig = items.Count < 1 ? "" : string.Join("|", items.Select(i => i.Info.Store + ":" + i.Info.Action + ":" + i.Info.Label));
            if (sig == platSig) return;
            platSig = sig;
            PlatRow.Children.Clear();
            if (items.Count < 1) { PlatRow.Visibility = Visibility.Collapsed; return; }       // la grande bannière n'est jamais affichée : seuls les blocs ronds le sont
            LaunchHost.Visibility = Visibility.Collapsed; PlatRow.Visibility = Visibility.Visible;
            foreach (var (info, btn) in items)
            {
                Color C(string h) { try { return (Color)ColorConverter.ConvertFromString(h); } catch { return Colors.Gray; } }
                var circle = new Border
                {
                    Width = 62, Height = 62, CornerRadius = new CornerRadius(31), BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)),
                    Background = new LinearGradientBrush(C(info.From), C(info.To), 45),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = C(info.From), BlurRadius = 16, ShadowDepth = 0, Opacity = 0.5 },
                    RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
                    Child = PlatformIcons.Create(info.Store, 30, Brushes.White)
                };
                if (circle.Child is System.Windows.Controls.Image rimg && rimg.Width > 46) { rimg.Height = rimg.Height * 46 / rimg.Width; rimg.Width = 46; rimg.Margin = new Thickness(0); }          // logo large (NES, Neo Geo, Mega Drive…) : réduit pour ne pas être coupé par le rond
                if (circle.Child is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; }
                bool install = info.Action.StartsWith("INST", StringComparison.OrdinalIgnoreCase);
                var cell = new StackPanel { Width = 82, Margin = new Thickness(2, 0, 2, 6), Cursor = Cursors.Hand, ToolTip = info.Action + " via " + info.Label };
                cell.Children.Add(circle);
                cell.Children.Add(new TextBlock { Text = (install ? "⬇ " : "▶ ") + info.Action, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
                cell.Children.Add(new TextBlock { Text = info.Label, FontSize = 10, Foreground = (Brush)FindResource("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 80 });
                cell.MouseEnter += (_, _) => { ((ScaleTransform)circle.RenderTransform).ScaleX = ((ScaleTransform)circle.RenderTransform).ScaleY = 1.08; circle.BorderBrush = Brushes.White; };
                cell.MouseLeave += (_, _) => { ((ScaleTransform)circle.RenderTransform).ScaleX = ((ScaleTransform)circle.RenderTransform).ScaleY = 1; circle.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)); };
                var target = btn;
                cell.MouseLeftButtonUp += (_, _) => target.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                PlatRow.Children.Add(cell);
            }
        }
        catch { }
    }

    static readonly (string Store, string Host, string Label)[] ExtraStores =
    {
        ("Ubisoft", "ubisoft.com", "VOIR SUR UBISOFT"), ("EA", "ea.com", "VOIR SUR EA APP"), ("GOG", "gog.com", "VOIR SUR GOG"),
        ("Amazon", "amazon.", "VOIR SUR AMAZON"), ("Xbox", "microsoft.com", "VOIR SUR XBOX"), ("Rockstar", "rockstargames.com", "VOIR SUR ROCKSTAR"), ("Stove", "onstove.com", "VOIR SUR STOVE"), ("IndieGala", "indiegala.com", "VOIR SUR INDIEGALA"),
    };

    Button MakeStoreButton(LaunchOption sample, string label, string sub, Action click)
    {
        var (_, from, to) = sample.Style;
        var bd = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)),
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 45),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = (Color)ColorConverter.ConvertFromString(from), BlurRadius = 18, ShadowDepth = 0, Opacity = 0.5 },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1)
        };
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        line.Children.Add(new TextBlock { Text = "▶", Foreground = Brushes.White, FontSize = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.Black, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), VerticalAlignment = VerticalAlignment.Center });
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        col.Children.Add(line);
        col.Children.Add(new TextBlock { Text = sub, Foreground = new SolidColorBrush(Color.FromArgb(0xcc, 255, 255, 255)), FontSize = 10, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        bd.Child = col;
        var b = new Button { Height = 58, Margin = new Thickness(0, 12, 0, 0), Cursor = Cursors.Hand, Content = bd, Template = null };
        b.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        b.MouseEnter += (_, _) => { bd.BorderBrush = Brushes.White; ((ScaleTransform)bd.RenderTransform).ScaleX = ((ScaleTransform)bd.RenderTransform).ScaleY = 1.03; };
        b.MouseLeave += (_, _) => { bd.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)); ((ScaleTransform)bd.RenderTransform).ScaleX = ((ScaleTransform)bd.RenderTransform).ScaleY = 1; };
        b.Click += (_, _) => click();
        b.Tag = new PlatInfo { Store = sample.Store, From = from, To = to, Action = label, Label = (sub ?? "").StartsWith("VIA ") ? sub.Substring(4) : sub };
        return b;
    }

    /// <summary>Ubisoft Connect, EA app, GOG, Amazon Games, Xbox PC : bouton JOUER si installé, sinon lien vers la boutique.</summary>
    int extraGen;
    void AddExtra(int gen, Button b)
    {
        if (gen != extraGen) return;
        if (b.Tag is PlatInfo pi && ExtraBtns.Children.OfType<Button>().Any(x => x.Tag is PlatInfo q && q.Store == pi.Store && q.Action == pi.Action)) return;          // pas de doublon
        ExtraBtns.Children.Add(b);
    }

    async Task InitExtraAsync()
    {
        int my = ++extraGen;          // un appel plus récent annule les ajouts des appels plus anciens (changement de page pendant la lecture des liens)
        try
        {
            if (string.IsNullOrEmpty(game.Status) && !main.InXboxPc(game) && main.StoresOf(game).Count == 0) return;          // les jeux de « Xbox PC » ont leurs boutons même hors bibliothèque
            main.ApplyLaunch(game);
            var owned = main.StoresOf(game);
            var shown = new HashSet<string>();
            foreach (var o in game.ExtraLaunch)
            {
                var opt = o;
                var shownName = o.Store;
                var sample = o;
                if (o.Store == "Perso")
                {
                    // cible choisie à la main : on la rattache à sa boutique (Amazon Games…) pour afficher « JOUER via Amazon Games » et ne plus proposer INSTALLER
                    var pn = main.PersoStore(game, o.Target).ToLowerInvariant();
                    var key = pn.Contains("amazon") ? "Amazon" : pn.Contains("ubisoft") ? "Ubisoft" : pn.StartsWith("ea") ? "EA" : pn.Contains("gog") ? "GOG" : pn.Contains("microsoft") || pn.Contains("xbox") ? "Xbox" : pn.Contains("rockstar") ? "Rockstar" : "Perso";
                    shownName = key; sample = new LaunchOption { Store = key, Name = o.Name, Target = o.Target, WorkDir = o.WorkDir, Args = o.Args };
                }
                if (!shown.Add(shownName)) continue;
                AddExtra(my, MakeStoreButton(sample, "JOUER", "VIA " + sample.Style.Label, () =>
                {
                    main.MarkPlayed(game); if (!opt.Launch()) MessageBox.Show(this, "Lancement impossible :\n" + opt.Target, "Sanctuary");
                }));
            }
            // possédé mais pas installé : INSTALLER (ouvre la page du jeu dans la boutique)
            var missing = ExtraStores.Where(x => owned.Contains(x.Store) && !shown.Contains(x.Store)).ToList();
            if (missing.Count == 0) { await InstallFallbackAsync(); return; }
            System.Collections.Generic.List<(string Name, string Url)> links = new();
            if (missing.Any(x => x.Store is "Ubisoft" or "EA"))          // Xbox n'a pas besoin des liens IGDB : ses boutons s'affichent tout de suite
            {
                try { links = (await main.Igdb.StoreLinksAsync(game.Id)).ToList(); } catch { links = new(); }
                if (!IsLoaded || my != extraGen) return;
            }
            foreach (var (store, host, label) in missing)
            {
                var l = links.FirstOrDefault(x => x.Url != null && x.Url.Contains(host, StringComparison.OrdinalIgnoreCase));
                // page du jeu dans la boutique si IGDB la connaît, sinon ouverture de l'application (bibliothèque) pour l'installer
                var ubi = store == "Ubisoft" ? LauncherLocal.UbisoftId(game.Name, main.LogAdd) : null;
                var url = store == "Xbox" ? "ms-windows-store://search/?query=" + Uri.EscapeDataString(game.Name) : ubi != null ? "uplay://install/" + ubi : l.Url ?? store switch
                {
                    "Ubisoft" => "uplay://", "EA" => "origin2://library/open", "GOG" => "goggalaxy://",
                    "Amazon" => "amazon-games://", "Rockstar" => "https://socialclub.rockstargames.com/", "Stove" => "https://store.onstove.com/", "IndieGala" => "https://www.indiegala.com/library/showcase/1", _ => "ms-windows-store://downloadsandupdates",
                };
                var sample = new LaunchOption { Store = store };
                var st2 = store;
                if (store == "Xbox" && main.XboxCloudOk(game))          // jeu Xbox non installé : jouable en streaming avec Xbox Cloud Gaming
                {
                    AddExtra(my, MakeStoreButton(sample, "JOUER", "VIA XBOX CLOUD", () => main.PlayXboxCloud(game)));
                }
                AddExtra(my, MakeStoreButton(sample, "INSTALLER", "VIA " + sample.Style.Label, () => { StartXboxInstallWatch(); if (st2 == "Xbox") { main.InstallXbox(game); return; } if (st2 == "Amazon" && main.NileInstall(game)) return; if (st2 == "GOG" && main.GogInstall(game)) return; if (st2 == "Rockstar") { main.RockInstall(game); return; } if (st2 == "IndieGala") { main.IndieInstall(game); return; } if (st2 == "Stove") { main.StoveInstall(game); return; } MainWindow.OpenUrl(url); }));
                shown.Add(store);
            }
        }
        catch (Exception ex) { main.LogAdd("Fiche (boutons installer) : " + ex.Message); }
    }

    /// <summary>Jeu ni installé ni rattaché à une boutique connue : on propose quand même INSTALLER pour chaque boutique où IGDB sait qu'il est vendu.</summary>
    async Task InstallFallbackAsync()
    {
        try
        {
            if (ExtraBtns.Children.Count > 0 || SteamBtn.Visibility == Visibility.Visible || EpicBtn.Visibility == Visibility.Visible || game.LaunchVisibility == Visibility.Visible) return;
            System.Collections.Generic.List<(string Name, string Url)> links;
            try { links = (await main.Igdb.StoreLinksAsync(game.Id)).ToList(); } catch { return; }
            if (!IsLoaded || ExtraBtns.Children.Count > 0) return;
            foreach (var (store, host, label) in ExtraStores)
            {
                var l = links.FirstOrDefault(x => x.Url != null && x.Url.Contains(host, StringComparison.OrdinalIgnoreCase));
                if (l.Url == null) continue;
                var sample = new LaunchOption { Store = store }; var u = l.Url;
                ExtraBtns.Children.Add(MakeStoreButton(sample, "INSTALLER", "VIA " + sample.Style.Label, () => MainWindow.OpenUrl(u)));
            }
        }
        catch (Exception ex) { main.LogAdd("Fiche (installer) : " + ex.Message); }
    }


    System.Windows.Threading.DispatcherTimer xboxWatch; bool xboxChecking; DateTime xboxLastCheck = DateTime.MinValue;

    /// <summary>Après INSTALLER via Xbox : toutes les 20 s (et au retour sur la fenêtre), on relit les jeux installés ; dès que le jeu l'est, INSTALLER devient JOUER.</summary>
    void StartXboxInstallWatch(bool poll = true)
    {
        if (xboxWatch == null)
        {
            xboxWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            xboxWatch.Tick += async (_, _) => await CheckXboxInstalledAsync();
            Activated += async (_, _) => { if (game.LaunchVisibility != Visibility.Visible) await CheckXboxInstalledAsync(); };
            Closed += (_, _) => xboxWatch.Stop();
        }
        if (!poll) return;
        xboxWatch.Start();
        var until = DateTime.Now.AddMinutes(90);
        xboxWatch.Tick += (_, _) => { if (DateTime.Now > until) xboxWatch.Stop(); };
    }

    async Task CheckXboxInstalledAsync()
    {
        if (xboxChecking || (DateTime.Now - xboxLastCheck).TotalSeconds < 10) return;
        xboxChecking = true; xboxLastCheck = DateTime.Now;
        try
        {
            await main.ScanLaunchers(true);
            main.ApplyLaunch(game);
            if (!IsLoaded || game.LaunchVisibility != Visibility.Visible) return;
            xboxWatch.Stop();
            ExtraBtns.Children.Clear();
            await InitExtraAsync();          // JOUER remplace INSTALLER
            _ = InitSteamAsync(); _ = InitEpicAsync();
            main.SetStatusText("✔ " + game.Name + " est installé.");
        }
        catch { }
        finally { xboxChecking = false; }
    }

    string epicStoreUrl;
    async Task InitEpicAsync()
    {
        try
        {
            if (string.IsNullOrEmpty(game.Status)) return;                 // seulement les jeux de ma bibliothèque
            main.ApplyLaunch(game);                                         // (re)détecte les jeux Steam / Epic installés
            if (!main.StoresOf(game).Contains("Epic") && string.IsNullOrEmpty(game.EpicLaunchUri)) return;      // pas possédé sur Epic
            if (!string.IsNullOrEmpty(game.EpicLaunchUri)) { EpicBtn.Tag = "JOUER"; EpicBtn.Visibility = Visibility.Visible; return; }
            // pas installé (ou nom différent) : lien Epic Games Store du jeu, s'il est vendu là-bas
            var links = await main.Igdb.StoreLinksAsync(game.Id);
            var epic = links.FirstOrDefault(l => l.Url != null && l.Url.Contains("epicgames.com", StringComparison.OrdinalIgnoreCase));
            if (IsLoaded) { epicStoreUrl = epic.Url ?? "com.epicgames.launcher://store/library"; EpicBtn.Tag = "INSTALLER"; EpicBtn.Visibility = Visibility.Visible; }
        }
        catch { }
    }

    void Epic_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(game.EpicLaunchUri)) { main.MarkPlayed(game); MainWindow.OpenUrl(game.EpicLaunchUri); }      // le launcher Epic démarre le jeu
        else if (main.LegendaryInstall(game)) { }                                                    // pas installé : installation par Legendary
        else if (!string.IsNullOrEmpty(epicStoreUrl)) MainWindow.OpenUrl(epicStoreUrl);
    }

    void Steam_Click(object sender, RoutedEventArgs e)
    {
        if (game.SteamLaunchId == 0 && !(steamAppId > 0 && game.SteamLaunchId > 0)) { StartXboxInstallWatch(); main.InstallInSteam(game, this); }      // pas installé : confirmation, puis Steam demande où installer
        else if (steamAppId > 0) { main.MarkPlayed(game); MainWindow.LaunchSteamQuiet(steamAppId, game.SteamLaunchId > 0 && game.Vr && game.VrOnly); }
        else MainWindow.OpenUrl("steam://open/games");      // Steam lance le jeu (ou propose de l'installer)
    }

    async Task LoadAchListAsync(AchGame g)
    {
        var key = MainWindow.NormName(g.Name) + "|" + MainWindow.NormName(g.Detail ?? "");
        Dictionary<string, List<AchItem>> cache;
        lock (achFileGate) cache = Json.Read<Dictionary<string, List<AchItem>>>(AchItemsFile) ?? new();
        if (g.Source == "rpcs3") { cache.Remove(key); achItems = new(); RenderAchList(null); }          // trophées RPCS3 : jamais depuis la mémoire (d'anciennes versions y avaient rangé la liste d'un autre jeu) ; la lecture locale est immédiate
        if (g.Source != "rpcs3" && cache.TryGetValue(key, out var cached) && cached.Count > 0)
        {
            achItems = cached; RenderAchList("Mise à jour…");
        }
        else AchInfo(g.Source == "rpcs3" ? "Lecture des trophées dans RPCS3…" : "Lecture de vos succès sur Exophase…");
        try
        {
            var fresh = await main.LoadAchItemsAsync(g);
            if (!IsLoaded) return;
            achItems = fresh; achSource = main.Sources.LastSource;
            if (g.Source == "rpcs3") { try { main.LogAdd("Trophées PS3 : " + main.Sources.Rpcs3LastMatch); } catch { } }
            cache[key] = fresh;
            lock (achFileGate) Json.Write(AchItemsFile, cache);
            RenderAchList(null);
            if (g.Source == "rpcs3" && fresh.Count > 0)
            {
                int e = fresh.Count(x => x.Earned == true), pc = (int)Math.Round(100.0 * e / fresh.Count);
                AchTitle.Text = $"🏆 Trophées PS3 : {e} / {fresh.Count} ({pc} %)";
                AchBar.Value = pc; AchBar.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            main.LogAdd($"Succès {g.Name} : {ex.Message}");
            if (g.Source == "rpcs3")          // RPCS3 ne trouve pas de trophées pour ce jeu : on n'affiche plus l'ancienne liste en cache (elle venait d'un autre jeu)
            {
                try { cache.Remove(key); lock (achFileGate) Json.Write(AchItemsFile, cache); } catch { }
                if (IsLoaded) { achItems = new(); try { RenderAchList(null); } catch { } AchBar.Visibility = Visibility.Collapsed; AchTitle.Text = "🏆 Trophées PS3 (RPCS3)"; AchInfo("✖ " + ex.Message); }
                return;
            }
            if (IsLoaded)
            {
                if (achItems.Count > 0) RenderAchList("(mise à jour impossible : " + ex.Message + ")");
                else if (ex.Message.Contains("introuvable", StringComparison.OrdinalIgnoreCase)) AchBox.Visibility = Visibility.Collapsed;          // jeu sans succès : pas de carte vide
                else AchInfo("✖ " + ex.Message);
            }
        }
    }

    
    /// <summary>Icône d'un succès ; en vrai niveaux de gris pour un succès verrouillé (comme sur Steam).</summary>
    static System.Windows.Media.ImageSource AchIcon(string url, bool gray)
    {
        try
        {
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            try { bi.BeginInit(); bi.UriSource = new Uri(url); bi.DecodePixelWidth = 128; bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit(); }
            catch
            {
                // lecture directe du fichier (icônes locales de RPCS3 que l'adresse « file:// » ne charge pas)
                var path = new Uri(url).LocalPath; var bytes = System.IO.File.ReadAllBytes(path);
                bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.StreamSource = new System.IO.MemoryStream(bytes); bi.DecodePixelWidth = 128; bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit();
            }
            if (!gray) return bi;
            var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var buf = new byte[stride * h];
            bgra.CopyPixels(buf, stride, 0);
            for (int i = 0; i < buf.Length; i += 4) { byte y = (byte)(0.114 * buf[i] + 0.587 * buf[i + 1] + 0.299 * buf[i + 2]); buf[i] = buf[i + 1] = buf[i + 2] = y; }
            var g = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, stride);
            g.Freeze(); return g;
        }
        catch { return null; }
    }

    void AchInfo(string text)
    {
        AchListInfo.Text = text ?? "";
        AchListInfo.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    void RenderAchList(string note)
    {
        int got = achItems.Count(x => x.Earned == true), known = achItems.Count(x => x.Earned != null);
        AchInfo(note);          // la source et les compteurs sont déjà dans le titre et sous la barre : on n'affiche ici que les messages (erreur, mise à jour impossible)

        AchFilters.Children.Clear();
        void Chip(string key, string label)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                Background = achFilter == key ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("CardBrush"),
                Child = new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)FindResource("TextBrush") },
            };
            b.MouseLeftButtonUp += (_, _) => { achFilter = key; achExpanded = false; achExpandedNo = false; RenderAchList(note); };
            AchFilters.Children.Add(b);
        }
        achFilter = "all"; AchFilters.Visibility = Visibility.Collapsed;          // les deux groupes sont déjà séparés : plus de filtres

        AchItems.Children.Clear(); AchLocked.Children.Clear();
        var shown = achItems.Where(x => achFilter == "all" || (achFilter == "yes" ? x.Earned == true : x.Earned != true)).ToList();
        var yesList = shown.Where(x => x.Earned == true).OrderByDescending(x => x.Date).ToList();
        var noList = shown.Where(x => x.Earned != true).ToList();
        AchHeadYes.Visibility = yesList.Count > 0 ? Visibility.Visible : Visibility.Collapsed; AchHeadNo.Visibility = noList.Count > 0 ? Visibility.Visible : Visibility.Collapsed;          // comme Steam : débloqués en haut, verrouillés en bas
        AchHeadYesText.Text = $"✔ Débloqués ({yesList.Count})"; AchHeadNoText.Text = $"🔒 Verrouillés ({noList.Count})";
        if (known > 0 && known == achItems.Count)          // en-tête « Mes succès : x / y (z %) », barre et ligne de détail
        {
            int pc0 = (int)Math.Round(100.0 * got / achItems.Count);
            AchTitle.Text = $"🏆 Mes succès : {got} / {achItems.Count} ({pc0} %)"; AchBar.Value = pc0; AchBar.Visibility = Visibility.Visible;
            double lastDate = achItems.Where(x => x.Earned == true && x.Date > 0).Select(x => x.Date).DefaultIfEmpty(0).Max();
            AchSub.Text = (achSource ?? "") + $" · {got} / {achItems.Count}" + (lastDate > 0 ? " · dernière activité : " + DateTimeOffset.FromUnixTimeSeconds((long)lastDate).LocalDateTime.ToString("dd/MM/yyyy") : "");
        }
        var toTranslate = new List<(AchItem Item, TextBlock Title, TextBlock Body)>();
        void Tiles(List<AchItem> list, WrapPanel panel, int limit)
        {
        bool exp = panel == AchLocked ? achExpandedNo : achExpanded;
        foreach (var it in list.Take(exp ? int.MaxValue : limit))
        {
            // tuile-icône horizontale ; le détail (titre, description, date) s'affiche au survol
            var tile = new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 5, 5), Cursor = Cursors.Help };
            var frame = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x2a, 0x32, 0x40)),
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(0x4a, 0x55, 0x66)) };
            UIElement face;
            if (!string.IsNullOrWhiteSpace(it.Icon))
            {
                var iconSrc = AchIcon(it.Icon, false);
                face = iconSrc != null ? new Image { Stretch = Stretch.UniformToFill, Source = iconSrc } : new TextBlock { Text = "🏆", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }
            else face = new TextBlock { Text = "🏆", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            frame.Child = face;
            tile.Children.Add(frame);
            if (it.Earned == true)
            {
                var dot = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x22, 0xc5, 0x5e)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x1e, 0x25, 0x30)), BorderThickness = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0), IsHitTestVisible = false,
                    Child = new TextBlock { Text = "✔", FontSize = 8, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                tile.Children.Add(dot);
            }
            else if (it.Earned == false)
            {
                tile.Children.Add(new TextBlock { Text = "🔒", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 3, 2), IsHitTestVisible = false });
            }

            var t = new TextBlock { Text = it.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Foreground = (Brush)FindResource("TextBrush") };
            var d = new TextBlock { Text = it.Desc, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Foreground = (Brush)FindResource("MutedBrush") };
            var tip = new StackPanel();
            tip.Children.Add(t);
            if (!string.IsNullOrWhiteSpace(it.Desc)) tip.Children.Add(d);
            if (it.Rarity is double rr) tip.Children.Add(new TextBlock { Text = $"{rr:0.#} % des joueurs", FontSize = 11, Foreground = (Brush)FindResource("MutedBrush") });
            tip.Children.Add(new TextBlock { FontSize = 11, Margin = new Thickness(0, 2, 0, 0),
                Text = it.Date > 0 ? "Débloqué le " + DateTimeOffset.FromUnixTimeSeconds((long)it.Date).LocalDateTime.ToString("dddd d MMMM yyyy 'à' HH:mm", new System.Globalization.CultureInfo("fr-FR"))
                     : it.Earned == true ? "Débloqué" : "🔒 Verrouillé",
                Foreground = it.Earned == true ? new SolidColorBrush(Color.FromRgb(0x4a, 0xde, 0x80)) : (Brush)FindResource("MutedBrush") });
            tip.Children.Add(new TextBlock { Text = "Cliquez pour voir le guide", FontSize = 11, Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)FindResource("AccentBrush") });
            var itemRef = it;
            tile.MouseLeftButtonUp += (_, _) => new AchGuideWindow(this, game.Name, itemRef.Title, itemRef.Url, MainWindow.AchKind(string.Join(" ", game.Platforms ?? new List<string>()))).Show();
            tile.ToolTip = new ToolTip { Content = tip };
            ToolTipService.SetInitialShowDelay(tile, 150);
            panel.Children.Add(tile);
            if (it.Lang != "fr") toTranslate.Add((it, t, d));
        }
        if (!exp && list.Count > limit)
        {
            var more = new Border
            {
                Width = 46, Height = 46, Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand,
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("AccentBrush"), BorderThickness = new Thickness(2),
                ToolTip = $"Afficher les {list.Count - limit} autres succès",
                Child = new TextBlock { Text = "+" + (list.Count - limit), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            more.MouseLeftButtonUp += (_, _) => { if (panel == AchLocked) achExpandedNo = true; else achExpanded = true; RenderAchList(note); };
            panel.Children.Add(more);
        }
        else if (exp && list.Count > limit)          // tout est affiché : une tuile « − » permet de replier
        {
            var less = new Border
            {
                Width = 46, Height = 46, Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand,
                Background = (Brush)FindResource("CardBrush"), BorderBrush = (Brush)FindResource("AccentBrush"), BorderThickness = new Thickness(2), ToolTip = "Replier",
                Child = new TextBlock { Text = "−", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            less.MouseLeftButtonUp += (_, _) => { if (panel == AchLocked) achExpandedNo = false; else achExpanded = false; RenderAchList(note); };
            panel.Children.Add(less);
        }
        }
        Tiles(yesList, AchItems, 14);          // une rangée d'icônes, puis la tuile « +N » affiche tous les autres (comme sur Steam)
        Tiles(noList, AchLocked, 14);
        if (main.Cfg.Translate) _ = TranslateAchAsync(toTranslate);
    }

    /// <summary>Traduit les titres et descriptions en français (DeepL si une clé est saisie, sinon le traducteur gratuit), au fur et à mesure.</summary>
    async Task TranslateAchAsync(List<(AchItem Item, TextBlock Title, TextBlock Body)> rows)
    {
        var gate = new SemaphoreSlim(3);
        await Task.WhenAll(rows.Select(async r =>
        {
            await gate.WaitAsync();
            try
            {
                if (!IsLoaded) return;
                var src = (r.Item.Title + "\n" + r.Item.Desc).Trim();
                int id = -Math.Abs(StableHash(src) % 2000000000) - 1;       // identifiant négatif : jamais confondu avec un jeu
                var fr = await main.Translator.TranslateAsync(id, src, cts.Token);
                if (!IsLoaded || string.IsNullOrWhiteSpace(fr)) return;
                var parts = fr.Split(new[] { '\n' }, 2, StringSplitOptions.RemoveEmptyEntries);
                r.Title.Text = parts[0].Trim();
                if (parts.Length > 1) r.Body.Text = parts[1].Trim();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { main.LogAdd("Traduction d'un succès : " + ex.Message); }
            finally { gate.Release(); }
        }));
    }

    static int StableHash(string s)
    {
        unchecked { int h = 23; foreach (var c in s) h = h * 31 + c; return h == int.MinValue ? 0 : h; }
    }

    // ------------------------------------------------------------------ comparateurs de prix (liens)
    Border StoreChip(string label, string url, string icon, out TextBlock txt, Func<string> getUrl = null)
    {
        txt = new TextBlock { Text = icon + "  " + label, Foreground = (Brush)FindResource("TextBrush"), FontSize = 12 };
        var u = url;
        var chip = new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6),
            Cursor = Cursors.Hand, Background = (Brush)FindResource("CardBrush"), ToolTip = url, Child = txt,
        };
        chip.MouseLeftButtonUp += (_, _) => MainWindow.OpenUrl(getUrl != null ? getUrl() : u);
        return chip;
    }

    /// <summary>Jeu déjà dans la bibliothèque (hors liste de souhaits) : pas besoin de la carte « Où l'acheter ».</summary>
    bool HideStores() => !string.IsNullOrEmpty(game.Status) && game.Status != "toplay";

    void LoadPrices()
    {
        var q = Uri.EscapeDataString(game.Name);
        bool wish = game.Status == "toplay";
        // comparateurs de prix (jeu numérique)
        var t1 = StoreChip("DLCompare", "https://www.dlcompare.fr/search?q=" + q, "💰", out var dlTxt, () => dlUrl);
        dlText = dlTxt; dlUrl = "https://www.dlcompare.fr/search?q=" + q;
        CmpPanel.Children.Add(t1);
        CmpPanel.Children.Add(StoreChip("AllKeyShop", "https://www.allkeyshop.com/blog/catalogue/search-" + Uri.EscapeDataString(game.Name).Replace("%20", "+") + "/", "🔑", out _));
        CmpHdr.Visibility = Visibility.Visible;
        // occasion : Vinted et Leboncoin (pas d'API publique : la recherche s'ouvre dans le navigateur)
        var consoleLbl = ConsoleLabel();
        var qq = Uri.EscapeDataString((game.Name + " " + (consoleLbl ?? "")).Trim());
        UsedPanel.Children.Add(StoreChip("Vinted", "https://www.vinted.fr/catalog?search_text=" + qq, "👕", out _));
        UsedPanel.Children.Add(StoreChip("Leboncoin", "https://www.leboncoin.fr/recherche?category=43&text=" + qq, "🟠", out _));
        UsedHdr.Visibility = Visibility.Visible;
        if (!HideStores()) { StoresCard.Visibility = Visibility.Visible; StoresBox.Visibility = Visibility.Visible; }
        if (!wish) return;
        PriceBox.Visibility = Visibility.Visible;
        _ = LoadDlPriceAsync();
        if (game.Status == "toplay") { _ = LoadBestPriceAsync(); _ = LoadItadAsync(); }      // offres en ligne (API) seulement pour ma liste de souhaits
    }

    // ------------------------------------------------------------------ meilleur prix, tous comparateurs réunis
    StackPanel bestBox;

    /// <summary>Réunit les prix lus par IsThereAnyDeal, GG.deals (officiel et clés) et DLCompare, du moins cher au plus cher. AllKeyShop, Instant Gaming, G2A, Eneba et Kinguin n'ont pas d'API : liens de recherche seulement.</summary>
    async Task LoadBestPriceAsync()
    {
        try
        {
            var cfg = main.Cfg;
            var text = (Brush)FindResource("TextBrush"); var muted = (Brush)FindResource("MutedBrush");
            if (bestBox == null) { bestBox = new StackPanel { Margin = new Thickness(0, 0, 0, 10) }; PriceBox.Children.Insert(0, bestBox); }
            bestBox.Children.Clear();
            bestBox.Children.Add(new TextBlock { Text = "Prix les plus bas (tous les comparateurs)", FontWeight = FontWeights.SemiBold, Foreground = text, Margin = new Thickness(0, 0, 0, 6) });
            var status = new TextBlock { Text = "Recherche des prix…", Foreground = muted, FontSize = 12 }; bestBox.Children.Add(status);
            var found = new List<(string Src, double Val, string Show, string Url)>();
            async Task ItadPart()
            {
                if (string.IsNullOrWhiteSpace(cfg.ItadKey)) return;
                var id = await ItadClient.IdAsync(cfg, game); if (id == null) return;
                var entry = await ItadClient.PricesAsync(cfg, id);
                var best = (entry?["deals"] as System.Text.Json.Nodes.JsonArray ?? new()).Where(d => d?["price"]?["amount"] != null).OrderBy(d => d["price"]["amount"].GetValue<double>()).FirstOrDefault();
                if (best != null) { double v = best["price"]["amount"].GetValue<double>(); lock (found) found.Add(("IsThereAnyDeal · " + (best["shop"]?["name"]?.ToString() ?? "?"), v, ItadClient.Money(v, best["price"]["currency"]?.ToString()), best["url"]?.ToString())); }
            }
            async Task GgPart()
            {
                if (string.IsNullOrWhiteSpace(cfg.GgKey) || game.SteamApp <= 0) return;
                var map = await GgDealsClient.PricesAsync(cfg.GgKey, new[] { game.SteamApp });
                if (!map.TryGetValue(game.SteamApp, out var p)) return;
                var gu = string.IsNullOrEmpty(p.Url) ? "https://gg.deals/steam/app/" + game.SteamApp + "/" : p.Url;
                if (p.Retail is double r1 && r1 > 0) lock (found) found.Add(("GG.deals · boutiques officielles", r1, GgDealsClient.Money(r1, p.Currency), gu));
                if (p.Keyshops is double k1 && k1 > 0) lock (found) found.Add(("GG.deals · boutiques de clés (G2A, Eneba, Kinguin, Instant Gaming…)", k1, GgDealsClient.Money(k1, p.Currency), gu));
            }
            async Task DlPart()
            {
                var r = await DlCompareClient.FindAsync(game.Name);
                if (r != null && r.Price > 0) lock (found) found.Add(("DLCompare (dès)", (double)r.Price, ((double)r.Price).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " €", r.Url));
            }
            async Task Safe(Func<Task> f, string n) { try { await f(); } catch (Exception ex) { main.LogAdd("Prix " + n + " (" + game.Name + ") : " + ex.Message); } }
            await Task.WhenAll(Safe(ItadPart, "IsThereAnyDeal"), Safe(GgPart, "GG.deals"), Safe(DlPart, "DLCompare"));
            if (!IsLoaded) return;
            bestBox.Children.Remove(status);
            if (found.Count == 0) bestBox.Children.Add(new TextBlock { Text = "Aucun prix trouvé" + (string.IsNullOrWhiteSpace(cfg.ItadKey) && string.IsNullOrWhiteSpace(cfg.GgKey) ? " : ajoute tes clés IsThereAnyDeal et GG.deals dans Paramètres pour comparer toutes les boutiques." : "."), Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            int rank = 0;
            foreach (var f in found.OrderBy(x => x.Val))
            {
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0), Cursor = Cursors.Hand, ToolTip = "Ouvrir" };
                var pr = new TextBlock { Text = f.Show, FontWeight = FontWeights.Bold, Foreground = text, Width = 80, TextAlignment = TextAlignment.Right };
                DockPanel.SetDock(pr, Dock.Right); line.Children.Add(pr);
                line.Children.Add(new TextBlock { Text = (rank++ == 0 ? "🏆 " : "") + f.Src, Foreground = text, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                var u = f.Url; line.MouseLeftButtonUp += (s1, e1) => { if (!string.IsNullOrEmpty(u)) MainWindow.OpenUrl(u); };
                bestBox.Children.Add(line);
            }
            var q = Uri.EscapeDataString(game.Name);
            var links = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            links.Children.Add(new TextBlock { Text = "Voir aussi :  ", Foreground = muted, FontSize = 12 });
            foreach (var (n, u0) in new[] { ("AllKeyShop", "https://www.allkeyshop.com/blog/catalogue/search-" + q.Replace("%20", "+") + "/"), ("Instant Gaming", "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " prix site:instant-gaming.com")), ("G2A", "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " prix site:g2a.com")), ("Eneba", "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " prix site:eneba.com")), ("Kinguin", "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " prix site:kinguin.net")) })
            {
                var lk = new TextBlock { Text = n, Foreground = (Brush)FindResource("AccentBrush"), FontSize = 12, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 12, 0) };
                var u1 = u0; lk.MouseLeftButtonUp += (s1, e1) => MainWindow.OpenUrl(u1);
                links.Children.Add(lk);
            }
            bestBox.Children.Add(links);
        }
        catch (Exception ex) { main.LogAdd("Prix (tous comparateurs) : " + ex.Message); }
    }

    // ------------------------------------------------------------------ offres IsThereAnyDeal (API)
    StackPanel itadBox;

    async Task LoadItadAsync()
    {
        try
        {
            var cfg = main.Cfg;
            var text = (Brush)FindResource("TextBrush"); var muted = (Brush)FindResource("MutedBrush");
            if (itadBox == null) { itadBox = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; PriceBox.Children.Add(itadBox); }
            itadBox.Children.Clear();
            itadBox.Children.Add(new TextBlock { Text = "Meilleures offres (IsThereAnyDeal)", FontWeight = FontWeights.SemiBold, Foreground = text, Margin = new Thickness(0, 0, 0, 6) });
            // comparateurs : recherche du jeu sur AllKeyShop, DLCompare et GG.deals (ouverte dans le navigateur, rien n'est lu en arrière-plan)
            var cmpRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            cmpRow.Children.Add(new TextBlock { Text = "Comparer :  ", Foreground = muted, FontSize = 12 });
            foreach (var (siteName, siteHost) in new[] { ("AllKeyShop", "allkeyshop.com"), ("DLCompare", "dlcompare.fr"), ("GG.deals", "gg.deals"), ("Instant Gaming", "instant-gaming.com"), ("G2A", "g2a.com"), ("Eneba", "eneba.com"), ("Kinguin", "kinguin.net") })
            {
                var host = siteHost;
                var cmpLink = new TextBlock { Text = siteName, Foreground = (Brush)FindResource("AccentBrush"), FontSize = 12, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 12, 0), ToolTip = "Chercher « " + game.Name + " » sur " + siteName };
                cmpLink.MouseLeftButtonUp += (_, _) => MainWindow.OpenUrl("https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " prix site:" + host));
                cmpRow.Children.Add(cmpLink);
            }
            itadBox.Children.Add(cmpRow);
            if (string.IsNullOrWhiteSpace(cfg.GgKey))
            {
                var ggRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                var ggBox = new TextBox { Width = 200, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(5, 4, 5, 4), ToolTip = "Clé API gratuite GG.deals (facultative) : ajoute les prix des boutiques de clés" };
                var ggSave = new Button { Content = "Clé GG.deals", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
                ggSave.Click += (_, _) => { cfg.GgKey = ggBox.Text.Trim(); cfg.Save(); _ = LoadItadAsync(); };
                var ggGet = new Button { Content = "🔑", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 4), ToolTip = "Page de l'API GG.deals (clé gratuite dans tes réglages GG.deals)" };
                ggGet.Click += (_, _) => MainWindow.OpenUrl("https://gg.deals/api/prices/");
                ggRow.Children.Add(ggBox); ggRow.Children.Add(ggSave); ggRow.Children.Add(ggGet);
                itadBox.Children.Add(ggRow);
            }
            if (string.IsNullOrWhiteSpace(cfg.ItadKey))
            {
                itadBox.Children.Add(new TextBlock { Text = "Colle ta clé API gratuite IsThereAnyDeal pour voir les prix en euros de toutes les boutiques.", Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
                var row = new WrapPanel();
                var box = new TextBox { Width = 260, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(5, 4, 5, 4) };
                var save = new Button { Content = "Enregistrer", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 4) };
                save.Click += (_, _) => { cfg.ItadKey = box.Text.Trim(); cfg.Save(); _ = LoadItadAsync(); };
                var get = new Button { Content = "🔑 Obtenir une clé", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 4) };
                get.Click += (_, _) => MainWindow.OpenUrl("https://isthereanydeal.com/apps/my/");
                row.Children.Add(box); row.Children.Add(save); row.Children.Add(get);
                itadBox.Children.Add(row);
                return;
            }
            var status = new TextBlock { Text = "Recherche des offres…", Foreground = muted, FontSize = 12 };
            itadBox.Children.Add(status);
            var id = await ItadClient.IdAsync(cfg, game);
            if (!IsLoaded) return;
            if (id == null) { status.Text = "Jeu introuvable sur IsThereAnyDeal."; return; }
            var entry = await ItadClient.PricesAsync(cfg, id);
            if (!IsLoaded) return;
            itadBox.Children.Remove(status);
            double low = entry?["historyLow"]?["all"]?["amount"]?.GetValue<double>() ?? 0;
            if (low > 0) itadBox.Children.Add(new TextBlock { Text = "Prix le plus bas jamais vu : " + ItadClient.Money(low, entry["historyLow"]["all"]["currency"]?.ToString()), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = text, Margin = new Thickness(0, 0, 0, 4) });
            var deals = (entry?["deals"] as System.Text.Json.Nodes.JsonArray ?? new()).Where(d => d?["price"]?["amount"] != null).OrderBy(d => d["price"]["amount"].GetValue<double>()).Take(6).ToList();
            if (deals.Count == 0) { itadBox.Children.Add(new TextBlock { Text = "Aucune offre en ce moment.", Foreground = muted, FontSize = 12 }); return; }
            foreach (var d in deals)
            {
                var url = d["url"]?.ToString();
                int cut = d["cut"]?.GetValue<int>() ?? 0;
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0), Cursor = Cursors.Hand, ToolTip = "Ouvrir l'offre" };
                var price = new TextBlock { Text = ItadClient.Money(d["price"]["amount"].GetValue<double>(), d["price"]["currency"]?.ToString()), FontWeight = FontWeights.Bold, Foreground = text, Width = 80, TextAlignment = TextAlignment.Right };
                DockPanel.SetDock(price, Dock.Right); line.Children.Add(price);
                if (cut > 0)
                {
                    var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(124, 92, 255)), Child = new TextBlock { Text = "-" + cut + " %", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11 } };
                    DockPanel.SetDock(badge, Dock.Right); line.Children.Add(badge);
                }
                line.Children.Add(new TextBlock { Text = (d["shop"]?["name"]?.ToString() ?? "?"), Foreground = text, FontSize = 13 });
                line.MouseLeftButtonUp += (_, _) => { if (!string.IsNullOrEmpty(url)) MainWindow.OpenUrl(url); };
                itadBox.Children.Add(line);
            }
        }
        catch (Exception ex)
        {
            try { if (itadBox != null && IsLoaded) { itadBox.Children.Clear(); itadBox.Children.Add(new TextBlock { Text = "Offres indisponibles : " + ex.Message + (ex.Message.Contains("40") ? " (vérifie ta clé API)" : ""), Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12, TextWrapping = TextWrapping.Wrap }); } } catch { }
        }
    }

    /// <summary>Nom court de la console du jeu (« Switch », « PS5 »…), ou null pour un jeu PC / sans console.</summary>
    string ConsoleLabel()
    {
        var map = new Dictionary<string, string> { ["switch"]="Switch", ["ps5"]="PS5", ["ps4"]="PS4", ["ps3"]="PS3", ["ps2"]="PS2", ["ps1"]="PS1", ["psp"]="PSP", ["vita"]="PS Vita", ["ps"]="PlayStation",
            ["x360"]="Xbox 360", ["xone"]="Xbox One", ["xseries"]="Xbox Series", ["xbox"]="Xbox", ["xboxpc"]="Xbox PC", ["wiiu"]="Wii U", ["wii"]="Wii", ["n3ds"]="3DS", ["ds"]="DS", ["gc"]="GameCube",
            ["n64"]="Nintendo 64", ["snes"]="Super Nintendo", ["nes"]="NES", ["gameboy"]="Game Boy", ["md"]="Mega Drive", ["saturn"]="Saturn", ["dc"]="Dreamcast" };
        foreach (var k in game.PlatKeys ?? new())
            if (map.TryGetValue(PlatformIcons.KeyOf(k ?? ""), out var lbl)) return lbl;
        // pas de console reconnue : si le jeu n'est pas PC, on cherche quand même sans nom de console
        bool pc = (game.PlatKeys ?? new()).Any(k => { var x = PlatformIcons.KeyOf(k ?? ""); return x == "windows" || x == "steam" || x == "epic" || x == "gog" || x == "ubisoft" || x == "ea" || x == "amazon" || x == "rockstar" || x == "xboxpc" || x == "abandon"; });
        return pc ? null : "";
    }

    TextBlock dlText;
    string dlUrl;

    /// <summary>Prix « à partir de » lu sur la page de recherche DLCompare (le tableau détaillé des offres est chargé par JavaScript, donc illisible ici).</summary>
    async Task LoadDlPriceAsync()
    {
        try
        {
            var r = await DlCompareClient.FindAsync(game.Name);
            if (r == null || !IsLoaded) return;
            dlText.Text = $"💰  DLCompare · dès {r.Price:0.00} €";
            dlText.ToolTip = "Prix le plus bas affiché par DLCompare, toutes plateformes confondues (cliquez pour voir les offres détaillées).";
            dlUrl = r.Url;
        }
        catch (Exception ex) { main.LogAdd($"DLCompare {game.Name} : {ex.Message}"); }
    }

    async Task LoadStoresAsync()
    {
        try
        {
            var links = await main.Igdb.StoreLinksAsync(game.Id);
            if (!IsLoaded || links.Count == 0) return;
            foreach (var (name, url) in links)
            {
                var link = url;
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 6, 11, 6),
                    Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, ToolTip = url,
                    Background = (Brush)FindResource("CardBrush"),
                    Child = new TextBlock { Text = "🛒  " + name, Foreground = (Brush)FindResource("TextBrush"), FontSize = 12 },
                };
                chip.MouseLeftButtonUp += (_, _) => MainWindow.OpenUrl(link);
                StoresPanel.Children.Add(chip);
            }
            ShopsHdr.Visibility = Visibility.Visible;
            if (!HideStores()) { StoresCard.Visibility = Visibility.Visible; StoresBox.Visibility = Visibility.Visible; }
        }
        catch (Exception ex) { main.LogAdd($"Boutiques : {ex.Message}"); }
    }

    async Task LoadMiniAsync(Game g)
    {
        try { await main.Covers.LoadAsync(g, cts.Token, true); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { main.LogAdd($"Miniature {g.Name} : {ex.Message}"); }
    }

    void Mini_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is Game g) main.OpenDetail(g, MainWindow.ListOf(fe));
    }

    // ------------------------------------------------------------------ tourner les pages (jeu précédent / suivant)
    List<Game> navList;

    internal void SetNav(List<Game> list, bool full)
    {
        navList = list;
        int i = NavIndex();
        bool can = navList != null && navList.Count > 1 && i >= 0;
        PrevBtn.Visibility = NextBtn.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        NavInfo.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        if (can) NavInfo.Text = $"{i + 1} / {navList.Count}";
    }

    int NavIndex() => navList == null ? -1 : navList.FindIndex(x => x.Id == game.Id);

    void Go(int delta)
    {
        int i = NavIndex();
        if (navList == null || i < 0 || navList.Count < 2) return;
        var g = navList[(i + delta + navList.Count) % navList.Count];
        main.OpenDetail(g, navList);
    }

    internal Game CurrentGame => game;
    internal List<Game> CurrentList => navList;

    /// <summary>Retour : la fiche vue juste avant ; sinon on ferme la fiche et on retrouve la page d'où l'on vient.</summary>
    void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    void GoBack()
    {
        if (main.detailBack.Count > 0)
        {
            var (g, list) = main.detailBack[^1]; main.detailBack.RemoveAt(main.detailBack.Count - 1);
            main.OpenDetail(g, list, false, true);
        }
        else Close();
    }

    void Prev_Click(object sender, RoutedEventArgs e) => Go(-1);
    void Next_Click(object sender, RoutedEventArgs e) => Go(1);

    void EditMeta_Click(object sender, RoutedEventArgs e)
    {
        var win = new EditMetaWindow(this, main, game, original, m => main.SaveMeta(game, m, navList));
        win.ShowDialog();
    }

    void Ps3_Click(object sender, RoutedEventArgs e)
    {
        var err = main.LaunchPs3(game);
        main.SetStatusText(err == null ? $"« {game.Name} » lancé dans RPCS3." : "✖ RPCS3 : " + err);
    }


    void Remove_Click(object sender, RoutedEventArgs e)
    {
        main.RemoveGame(game);
        Close();
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Min_Click(object sender, RoutedEventArgs e)
    {
        if (docked) { try { main.WindowState = WindowState.Minimized; } catch { } return; }      // ancrée : on réduit Sanctuary (la fiche suit)
        WindowState = WindowState.Minimized;
    }
    void Max_Click(object sender, RoutedEventArgs e)
    {
        if (docked) { Undock(); return; }          // ▢ : détacher en fenêtre libre
        if (undocked) { Redock(); return; }        // ❐ : ancrer de nouveau sur la fenêtre principale
        if (WindowStyle == WindowStyle.None) { WindowStyle = WindowStyle.SingleBorderWindow; WindowState = WindowState.Normal; return; }   // plein écran -> fenêtre
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}
