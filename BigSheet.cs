using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Fiche d'un jeu dans le Big Picture : plateformes PC avec logos et boutons JOUER, infos, description, succès, captures et vidéos.</summary>
public class BigSheet : Grid
{
    readonly MainWindow main;
    readonly Window owner;
    readonly Game game;
    readonly Action close;
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly StackPanel body = new() { Margin = new Thickness(0, 0, 30, 70) };
    readonly StackPanel launchRow = new() { Orientation = Orientation.Vertical, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    readonly WrapPanel infoPills = new() { Margin = new Thickness(0, 0, 0, 12) };
    static Border InfoPill(string text, Brush bg) => new() { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 6), Background = bg, Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brushes.Black } };
    readonly TextBlock info = new() { FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(200, 205, 222)), TextWrapping = TextWrapping.Wrap, LineHeight = 26, Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBlock desc = new() { FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(225, 228, 238)), TextWrapping = TextWrapping.Wrap, LineHeight = 25, Text = "Chargement de la description…" };
    readonly StackPanel achBox = new();
    Border achCardEl;
    readonly WrapPanel mediaBox = new();
    readonly List<Action> launchers = new();
    List<IgdbClient.MediaItem> media = new();
    readonly CancellationTokenSource cts = new();
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(170, 176, 195));
    Color accent;
    readonly Func<List<Game>> allGames; readonly Action<Game> goTo;
    readonly Border trailerCard = new();
    readonly Image trailerImg = new() { Stretch = Stretch.UniformToFill };
    readonly StackPanel gamesBox = new();
    readonly StackPanel ttbBox = new();
    readonly WrapPanel guidesBox = new();
    readonly TextBlock playTotal = new() { FontSize = 30, FontWeight = FontWeights.Black, Foreground = Brushes.White };
    readonly TextBlock playDetail = new() { FontSize = 13, Foreground = Muted, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 2, 0, 10) };
    readonly Border videoHost = new() { Height = 460, Visibility = Visibility.Collapsed, Background = Brushes.Black, CornerRadius = new CornerRadius(14), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 14) };
    readonly Grid videoGrid = new();
    Microsoft.Web.WebView2.Wpf.WebView2 videoWv;
    MediaElement videoMe;
    public Action VideoStarted, VideoStopped;
    readonly TextBlock achDetail = new() { FontSize = 13, Foreground = Muted, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Text = "Clique sur un trophée pour ouvrir son guide." };

    public int GameId => game.Id;
    public Action Edited;          // appelé après « Éditer les métadonnées » (le Big Picture se rafraîchit)

    public BigSheet(MainWindow main, Window owner, Game game, Color accent, Action close, Func<List<Game>> allGames, Action<Game> goTo)
    {
        this.allGames = allGames; this.goTo = goTo;
        this.main = main; this.owner = owner; this.game = game; this.close = close; this.accent = accent;
        Background = new SolidColorBrush(Color.FromRgb(8, 10, 16));          // opaque : plus de ghost de l'accueil derrière la fiche
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(0);

        // ----- colonne gauche : jaquette + plateformes
        var left = new StackPanel { Margin = new Thickness(70, 70, 20, 30) };
        var coverCc = new ContentControl { Content = game, ContentTemplate = (DataTemplate)Application.Current.Resources["CoverTemplate"] };          // même jaquette que sur la fiche du bureau (jaquette verticale, ou paysage flou, ou titre)
        var img = new Viewbox { Width = 267, Height = 400, Stretch = Stretch.Uniform, Child = coverCc };
        left.Children.Add(new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = img, Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(2),
            Effect = new DropShadowEffect { Color = accent, BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6 } });
        BuildLaunchers();
        left.Children.Add(launchRow);
        // informations : temps de jeu (avec ses sources) puis développeur, éditeur, sortie, note, genres, plateformes
        try { var (pt, pd) = main.PlayTimeInfo(game); playTotal.Text = pt; playDetail.Text = string.Join("\n", (pd ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("Sources", StringComparison.OrdinalIgnoreCase)).Take(2)); } catch { playTotal.Text = "—"; }          // on garde « depuis » et « dernière partie » : pas la ligne des sources
        var infoPanel = new StackPanel();
        infoPanel.Children.Add(new TextBlock { Text = "TEMPS DE JEU", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Muted });
        infoPanel.Children.Add(playTotal); infoPanel.Children.Add(playDetail); infoPanel.Children.Add(infoPills); infoPanel.Children.Add(info);
        left.Children.Add(Card("INFORMATIONS", infoPanel, new Thickness(0, 18, 0, 6)));
        var editRow = new StackPanel { Orientation = Orientation.Horizontal };
        editRow.Children.Add(new TextBlock { Text = "✎", FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        var editBtn = new Border { CornerRadius = new CornerRadius(22), Width = 44, Height = 44, Margin = new Thickness(0, 4, 0, 0), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Child = editRow, ToolTip = "Éditer les métadonnées (Y)",
            Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1) };
        editBtn.MouseLeftButtonUp += (_, _) => EditMeta();
        Register(editBtn);
        editBtn.Width = 38; editBtn.Height = 38; editBtn.Margin = new Thickness(4, 0, 0, 8); editBtn.HorizontalAlignment = HorizontalAlignment.Left; editBtn.VerticalAlignment = VerticalAlignment.Center;          // ✎ rangé au bout des pastilles, à côté du titre
        // (la bande-annonce se lance avec V, ou depuis la liste des médias de la fiche)
        SetColumn(left, 0); Children.Add(left);

        // ----- colonne droite : tout le détail, défilant
        var t = new TextBlock { Text = game.Name, FontSize = 46, FontWeight = FontWeights.Black, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.8 } };
        body.Children.Add(t);
        var pills = new WrapPanel { Margin = new Thickness(0, 4, 0, 14) };
        var year = (game.Released ?? "").Length >= 4 ? game.Released.Substring(0, 4) : "";
        if (year != "") pills.Children.Add(Pill(year));
        foreach (var g in game.Genres.Take(4)) pills.Children.Add(Pill(Fr.Genre(g)));
        if (game.Rating.GetValueOrDefault() > 0) pills.Children.Add(Pill($"IGDB {game.Rating * 20:0}", Color.FromArgb(0x70, 234, 179, 8)));
        if (!string.IsNullOrEmpty(game.Status)) { Color sc; try { sc = (Color)ColorConverter.ConvertFromString(Statuts.Color(game.Status)); } catch { sc = Colors.Gray; } pills.Children.Add(Pill(Statuts.Label(game.Status), Color.FromArgb(0x90, sc.R, sc.G, sc.B))); }
        pills.Children.Add(editBtn);
        body.Children.Add(pills);

        BuildGuides();
        body.Children.Add(Card("À PROPOS DE CE JEU", desc));
        body.Children.Add(Card("CAPTURES ET VIDÉOS", mediaBox));
        extrasCardEl = Card("EXTRAS DU JEU", extrasBox); extrasCardEl.Visibility = Visibility.Collapsed; body.Children.Add(extrasCardEl);
        achCardEl = Card("MES SUCCÈS ET TROPHÉES", achBox); body.Children.Add(achCardEl);
        body.Children.Add(Card("DURÉE POUR FINIR LE JEU", ttbBox));
        body.Children.Add(Card("SOLUCE ET GUIDES", guidesBox));
        body.Children.Add(Card("JEUX SIMILAIRES", gamesBox));
        scroll.Content = body;
        var right = new Grid { Margin = new Thickness(20, 70, 50, 20) };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        videoHost.Child = videoGrid;
        right.Children.Add(videoHost);              // lecteur au-dessus du défilement (une vidéo WebView2 ne se découpe pas dans un ScrollViewer)
        SetRow(scroll, 1); right.Children.Add(scroll);
        SetColumn(right, 1); Children.Add(right);

        var hint = new TextBlock { Text = (owner as BigPictureWindow)?.SheetHint() ?? "↵ / A  valider    ·    ◀ ▶ ▲ ▼ / stick  se déplacer    ·    stick droit  défiler    ·    V / X  vidéo    ·    Y  éditer les métadonnées    ·    Échap / B  retour", FontSize = 14, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(70, 0, 0, 0) };
        var hintBar = new Border { Height = 46, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromRgb(8, 10, 16)), Child = hint };          // barre opaque : cache la barre d'aide de l'accueil derrière la fiche
        SetColumnSpan(hintBar, 2); Children.Add(hintBar);

        Action onPs3Exit = () => { try { achBox.Children.Clear(); LoadAch(); } catch { } };          // jeu RPCS3 fermé : trophées relus
        Loaded += (_, _) => { _ = LoadAsync(); _ = LoadTtbAsync(); _ = LoadExtrasBadgeAsync(); LoadAch(); BuildGames(); main.Ps3Exited += onPs3Exit; };
        Unloaded += (_, _) => { cts.Cancel(); StopInline(); main.Ps3Exited -= onPs3Exit; };
    }

    /// <summary>Ouvre la fenêtre d'édition (curseur à la manette actif, clavier à l'écran disponible) puis rafraîchit la fiche.</summary>
    public void EditMeta()
    {
        try
        {
            var text = desc.Text ?? "";
            if (text.StartsWith("Chargement")) text = MetaOverrides.Get(game.Id)?.Description ?? "";
            main.EnsurePadMouse();
            var win = new EditMetaWindow(owner, main, game, text, m => { main.SaveMeta(game, m, null, false); Dispatcher.BeginInvoke(new Action(() => Edited?.Invoke())); });
            win.ShowDialog();
        }
        catch (Exception ex) { main.LogAdd("Éditer (Big Picture) : " + ex.Message); }
    }

    /// <summary>Bloc arrondi de la fiche, comme sur la fiche du bureau : un titre discret puis le contenu.</summary>
    static Border Card(string title, UIElement content, Thickness? margin = null)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Muted, Margin = new Thickness(0, 0, 0, 10) });
        sp.Children.Add(content);
        return new Border { Child = sp, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 16, 22, 16), Margin = margin ?? new Thickness(0, 0, 0, 14),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x15, 0x19, 0x22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)), BorderThickness = new Thickness(1) };
    }

    static TextBlock Section(string s) => new() { Text = s, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Muted, Margin = new Thickness(2, 24, 0, 8) };

    static Border Pill(string text, Color? bg = null) => new()
    {
        CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 4, 13, 4), Margin = new Thickness(0, 0, 8, 6),
        Background = new SolidColorBrush(bg ?? Color.FromArgb(0x45, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold }
    };

    // ---------------------------------------------------------------- plateformes PC avec logo et bouton JOUER
    void BuildLaunchers()
    {
        main.ApplyLaunch(game);
        var list = new List<(string Store, string Name, Action Run)>();
        if (game.SteamLaunchId > 0) { int id = game.SteamLaunchId; list.Add(("Steam", game.Vr && game.VrOnly ? "Steam VR" : "Steam", () => MainWindow.LaunchSteamQuiet(id, game.Vr && game.VrOnly))); }
        if (!string.IsNullOrEmpty(game.EpicLaunchUri)) { var u = game.EpicLaunchUri; list.Add(("Epic Games", "Epic Games (Legendary)", () => MainWindow.OpenUrl(u))); }
        foreach (var o in game.ExtraLaunch)
        {
            var oo = o;
            var st = o.Store == "Perso" ? main.PersoStore(game, o.Target) : o.Store;      // cible choisie à la main : logo et nom de la boutique d'où elle vient
            list.Add((st, st == "Rockstar" ? "Rockstar Games" : st == "Stove" ? "STOVE" : st, () => oo.Launch()));
        }
        if (main.Ps3EntryOf(game) != null && main.Rpcs3Ready) list.Add(("RPCS3", "RPCS3", () => { var err = main.LaunchPs3(game); if (err != null) main.SetStatusText("✖ " + err); }));
        if (main.EmuEntryOf(game) is { } ee) list.Add((MainWindow.EmuLogoName(ee.Console), MainWindow.EmuAppName(ee.Console), () => { var err = main.LaunchEmu(game); if (err != null) main.SetStatusText("✖ " + err); }));
        if (game.Vr && !game.VrOnly && game.SteamLaunchId > 0) list.Add(("Steam", "Steam VR", () => main.LaunchVr(game)));
        bool install = false;
        if (list.Count == 0 && game.SteamApp > 0 && !main.CollectionsData.Collections.Any(c => MainWindow.FamilyOf(c.Name) == "PC" && c.Name.Contains("Steam", StringComparison.OrdinalIgnoreCase) && c.Games.Any(x => x.Id == game.Id)))
        {
            list.Add(("Steam", "Steam", () => InstallVia("Steam")));          // jeu de ma bibliothèque Steam, même sans collection
            install = true;
        }
        if (list.Count == 0)
        {
            // pas installé : un bouton INSTALLER par plateforme PC où tu possèdes le jeu
            var stores = main.CollectionsData.Collections.Where(c => c.Games.Any(x => x.Id == game.Id)).Select(c => c.Name.Trim())
                .Where(n => MainWindow.FamilyOf(n) == "PC").Distinct().ToList();
            foreach (var st in stores)
            {
                var sn = st;
                list.Add((sn, sn, () => InstallVia(sn)));
            }
            install = list.Count > 0;
        }
        if (list.Count == 0)
        {
            launchRow.Children.Add(new TextBlock { Text = "Pas lançable depuis cet ordinateur.\nImporte ce jeu depuis Paramètres si tu l'as installé.", FontSize = 13, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var (store, name, run) in list)
        {
            launchers.Add(install ? run : () => { main.MarkPlayed(game); run(); });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var logo = PlatformIcons.Create(store, 34, Brushes.White); logo.Margin = new Thickness(0, 0, 14, 0); logo.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(logo);
            row.Children.Add(new TextBlock { Text = (install ? "INSTALLER via " : "JOUER via ") + name, FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            var b = new Border { CornerRadius = new CornerRadius(34), Padding = new Thickness(22, 16, 22, 16), Margin = new Thickness(0, 0, 0, 12), Cursor = Cursors.Hand, Child = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = launchers.Count == 1
                    ? new LinearGradientBrush(accent, Color.FromRgb((byte)(accent.R * 0.5), (byte)(accent.G * 0.5), (byte)(accent.B * 0.5)), 0)
                    : new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1) };
            var r = run;
            b.MouseLeftButtonUp += (_, _) => r();
            Register(b);
            launchRow.Children.Add(b);
        }
    }

    /// <summary>Lance l'installation : Steam directement (steam://install), les autres launchers s'ouvrent sur leur bibliothèque.</summary>
    void InstallVia(string store)
    {
        var n = store.ToLowerInvariant();
        main.EnableExternalPad(180);          // la fenêtre de la plateforme se pilote à la manette
        try
        {
            if (n.Contains("steam")) main.InstallInSteam(game, owner);
            else if (n.Contains("epic")) { if (!main.LegendaryInstall(game)) MainWindow.OpenUrl("com.epicgames.launcher://store"); }
            else if (n.Contains("ubisoft")) { var ubi = LauncherLocal.UbisoftId(game.Name, null); MainWindow.OpenUrl(ubi != null ? "uplay://install/" + ubi : "uplay://"); }
            else if (n.StartsWith("ea")) MainWindow.OpenUrl("origin2://library");
            else if (n.Contains("gog")) { if (!main.GogInstall(game)) MainWindow.OpenUrl("goggalaxy://"); }
            else if (n.Contains("rockstar")) main.RockInstall(game);                 // fiche du jeu dans le launcher + « Installer »
            else if (n.Replace(" ", "").Contains("indiegala")) main.IndieInstall(game);
            else if (n.Contains("stove")) main.StoveInstall(game);                   // client STOVE : fiche du jeu + « Install Game »
            else if (n.Contains("amazon")) { if (!main.NileInstall(game)) MainWindow.OpenUrl("amazon-games://"); }
            else if (n.Contains("microsoft") || n.Contains("xbox")) main.InstallXbox(game);          // Xbox PC : installation lancée par Sanctuary
        }
        catch { }
    }

    /// <summary>Soluces et guides : mêmes liens que sur la fiche du bureau, navigables à la manette.</summary>
    void BuildGuides()
    {
        string q = Uri.EscapeDataString(game.Name);
        string G(string extra, string site) => "https://www.google.com/search?q=" + Uri.EscapeDataString(game.Name + " " + extra + " site:" + site);
        void Add(string label, string url)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 9, 16, 9), Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold } };
            b.MouseLeftButtonUp += (_, _) => MainWindow.OpenUrl(url);
            guidesBox.Children.Add(b); Register(b);
        }
        Add("Jeuxvideo.com", G("soluce", "jeuxvideo.com"));
        Add("Gamekult", G("guide", "gamekult.com"));
        Add("GameFAQs", "https://gamefaqs.gamespot.com/search?game=" + q);
        Add("IGN Guides", "https://www.ign.com/search?q=" + Uri.EscapeDataString(game.Name + " walkthrough"));
        Add("PowerPyx", G("guide", "powerpyx.com"));
        Add("Fandom Wiki", "https://www.fandom.com/?s=" + q);
        Add("▶  YouTube", "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(game.Name + " walkthrough"));
    }

    readonly StackPanel extrasBox = new();
    Border extrasCardEl;

    /// <summary>Carte « DLC, extensions et patchs » sous la durée pour finir le jeu (cachée s'il n'y a rien).</summary>
    async Task LoadExtrasBadgeAsync()
    {
        try
        {
            var (text, tip, links) = await main.ExtrasBadgeAsync(game);
            if (text == null) return;
            extrasBox.Children.Add(MainWindow.ExtrasPills(text, 20, main.ExtrasClicks(game, tip, links), el => Register(el)));
            if (extrasCardEl != null) extrasCardEl.Visibility = Visibility.Visible;
        }
        catch { }
    }

    /// <summary>Durée pour finir le jeu (IGDB) : histoire, histoire + extras, 100 %.</summary>
    static readonly Dictionary<int, (int Fast, int Normal, int Full)?> ttbMem = new();
    async Task LoadTtbAsync()
    {
        try
        {
            ttbBox.Children.Add(new TextBlock { Text = "Recherche de la durée…", Foreground = Muted });
            var r = await main.Igdb.TimeToBeatAsync(game.Id);
            if (r == null) lock (ttbMem) { if (ttbMem.TryGetValue(game.Id, out var m)) r = m; }          // durée déjà trouvée ailleurs (HowLongToBeat, RAWG) : gardée en mémoire
            if (r == null) r = await HltbClient.LookupAsync(game.Name);          // pas chez IGDB : HowLongToBeat
            if (r == null) { var rp = await HltbClient.RawgPlaytimeAsync(game.Name, main.Cfg.RawgKey); if (rp != null) r = (0, rp.Value, 0); }
            if (r != null) lock (ttbMem) ttbMem[game.Id] = r;
            ttbBox.Children.Clear();
            if (r == null) { ttbBox.Children.Add(new TextBlock { Text = "Pas de durée connue pour ce jeu.", Foreground = Muted }); return; }
            static string F(int sec) => sec <= 0 ? "—" : sec < 3600 ? $"{Math.Max(1, sec / 60)} min" : $"{Math.Round(sec / 3600.0 * 2) / 2:0.#} h";
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            void Tile(string value, string label)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 0, 40, 0) };
                sp.Children.Add(new TextBlock { Text = value, FontSize = 30, FontWeight = FontWeights.Black });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 14, Foreground = Muted });
                row.Children.Add(sp);
            }
            if (r.Value.Fast > 0) Tile(F(r.Value.Fast), "Histoire principale");          // durée inconnue : la case n'est pas affichée
            if (r.Value.Normal > 0) Tile(F(r.Value.Normal), "Histoire + extras");
            if (r.Value.Full > 0) Tile(F(r.Value.Full), "100 % (complétiste)");
            if (row.Children.Count == 0) { ttbBox.Children.Add(new TextBlock { Text = "Pas de durée connue pour ce jeu.", Foreground = Muted }); return; }
            ttbBox.Children.Add(row);
        }
        catch { try { ttbBox.Children.Clear(); } catch { } }
    }

    // ---------------------------------------------------------------- navigation à la manette / au clavier
    readonly List<FrameworkElement> nav = new();
    int cur = -1;

    void Register(FrameworkElement el) { if (!nav.Contains(el)) nav.Add(el); }

    void Unregister(FrameworkElement el)
    {
        int i = nav.IndexOf(el);
        if (i < 0) return;
        if (i == cur) { Highlight(el, false); cur = -1; } else if (i < cur) cur--;
        nav.RemoveAt(i);
    }

    static void Highlight(FrameworkElement el, bool on)
    {
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = on ? new ScaleTransform(1.1, 1.1) : Transform.Identity;
        el.Effect = on ? new DropShadowEffect { Color = Colors.White, BlurRadius = 20, ShadowDepth = 0, Opacity = 0.95 } : null;
        Panel.SetZIndex(el, on ? 5 : 0);
    }

    void SetFocus(int i)
    {
        if (i < 0 || i >= nav.Count) return;
        if (cur >= 0 && cur < nav.Count) Highlight(nav[cur], false);
        if (cur != i) BigSound.Move();
        cur = i;
        var el = nav[i];
        Highlight(el, true);
        el.BringIntoView();
        if (el.Tag is string t) achDetail.Text = t;
    }

    Point Center(FrameworkElement el)
    {
        try { return el.TransformToAncestor(this).Transform(new Point(el.ActualWidth / 2, el.ActualHeight / 2)); }
        catch { return new Point(double.MaxValue / 4, double.MaxValue / 4); }
    }

    /// <summary>Déplace la sélection vers l'élément le plus proche dans la direction demandée.</summary>
    public void Nav(int dx, int dy)
    {
        var list = nav.Where(e => e.IsVisible && e.ActualWidth > 0).ToList();
        if (list.Count == 0) return;
        if (cur < 0 || cur >= nav.Count || !nav[cur].IsVisible) { SetFocus(nav.IndexOf(list[0])); return; }
        var from = Center(nav[cur]);
        FrameworkElement best = null; double bestScore = double.MaxValue;
        foreach (var e in list)
        {
            if (e == nav[cur]) continue;
            var c = Center(e);
            double vx = c.X - from.X, vy = c.Y - from.Y;
            if (dx > 0 && vx <= 6) continue; if (dx < 0 && vx >= -6) continue;
            if (dy > 0 && vy <= 6) continue; if (dy < 0 && vy >= -6) continue;
            double score = dx != 0 ? Math.Abs(vx) + 3 * Math.Abs(vy) : Math.Abs(vy) + 3 * Math.Abs(vx);
            if (score < bestScore) { bestScore = score; best = e; }
        }
        if (best != null) SetFocus(nav.IndexOf(best));
    }

    /// <summary>Valide l'élément sélectionné (équivaut à un clic) ; sans sélection : JOUER.</summary>
    public void Activate()
    {
        if (cur < 0 || cur >= nav.Count) { PlayMain(); return; }
        var el = nav[cur];
        el.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = el });
    }

    public void PlayMain() { if (launchers.Count > 0) launchers[0](); }
    public void ScrollBy(double d) => scroll.ScrollToVerticalOffset(scroll.VerticalOffset + d);
    static string YtId(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:v=|youtu\.be/|/embed/)([\w-]{11})");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Lit la vidéo directement dans la fiche (comme sur Steam), sans VLC ni autre fenêtre.</summary>
    async void PlayInline(IgdbClient.MediaItem m)
    {
        videoHost.Visibility = Visibility.Visible;
        VideoStarted?.Invoke();
        try
        {
            var id = YtId(m.Url);
            if (id != null)
            {
                if (videoMe != null) { videoMe.Stop(); videoMe.Visibility = Visibility.Collapsed; }
                if (videoWv == null)
                {
                    videoWv = new Microsoft.Web.WebView2.Wpf.WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black, IsHitTestVisible = false, Focusable = false };
                    videoGrid.Children.Add(videoWv);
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
                    videoGrid.Children.Add(videoMe);
                }
                videoMe.Visibility = Visibility.Visible;
                videoMe.Source = new Uri(m.Url);
                videoMe.Play();
            }
        }
        catch (Exception ex)
        {
            main.LogAdd("Vidéo : " + ex.Message);
            StopInline();
            MainWindow.OpenUrl(MainWindow.VideoOnlyUrl(m.Url));
        }
    }

    /// <summary>Arrête la vidéo de la fiche ; renvoie vrai s'il y en avait une d'affichée (le retour sert alors à la fermer).</summary>
    public bool StopInline()
    {
        bool was = videoHost.Visibility == Visibility.Visible;
        try { videoWv?.CoreWebView2?.Navigate("about:blank"); } catch { }
        try { videoMe?.Stop(); } catch { }
        videoHost.Visibility = Visibility.Collapsed;
        if (was) VideoStopped?.Invoke();
        return was;
    }

    public void PlayVideo()
    {
        var v = media.FirstOrDefault(m => m.IsVideo);
        if (v == null) return;
        new MediaWindow(owner, game.Name, media, media.IndexOf(v)) { ForceFull = true }.Show();
    }

    // ---------------------------------------------------------------- infos, description, médias
    async Task LoadAsync()
    {
        JsonNode d = null;
        var ov = MetaOverrides.Get(game.Id);
        bool mine = !string.IsNullOrWhiteSpace(ov?.Description);          // description écrite à la main : affichée tout de suite, sans attendre IGDB ni traduction
        if (mine) desc.Text = ov.Description;
        if (game.Id > 0)
        {
            try { d = await main.Igdb.GameAsync(game.Id); } catch { }
        }
        var rows = new List<(string L, string V)>();          // fiche épurée : seulement plateformes, développeur, éditeur (année, genres, note, durée sont déjà ailleurs)
        try
        {
            var gn = MainWindow.NormName(game.Name);
            var cols = main.CollectionsData.Collections.Where(c => c.Games.Any(x => x.Id == game.Id) || (MainWindow.FamilyOf(c.Name) == "Émulation" && gn.Length > 2 && c.Games.Any(x => MainWindow.NormName(x.Name) == gn)))
                .Select(c => MainWindow.EmuChipName(c.Shown)).Distinct().ToList();
            if (cols.Count > 0) rows.Add(("PLATEFORMES", string.Join(", ", cols)));
        }
        catch { }
        infoPills.Children.Clear();
        string Names(JsonNode n) => string.Join(", ", (n as JsonArray ?? new JsonArray()).Select(x => IgdbClient.S(x?["name"])).Where(x => x != null));
        if (d != null)
        {
            var dev = Names(d["developers"]); var pub = Names(d["publishers"]);
            if (dev.Length > 0) rows.Add(("DÉVELOPPEUR", dev));
            if (pub.Length > 0) rows.Add(("ÉDITEUR", pub));
            int mc = IgdbClient.I(d["metacritic"]);
            if (mc > 0) infoPills.Children.Add(InfoPill($"Metacritic {mc}", new SolidColorBrush(mc >= 75 ? Color.FromRgb(102, 204, 51) : mc >= 50 ? Color.FromRgb(255, 204, 51) : Color.FromRgb(255, 68, 68))));
        }
        info.Inlines.Clear();
        if (rows.Count == 0) info.Inlines.Add(new System.Windows.Documents.Run("Aucune information supplémentaire.") { Foreground = Muted, FontSize = 13 });
        for (int ri = 0; ri < rows.Count; ri++)
        {
            if (ri > 0) info.Inlines.Add(new System.Windows.Documents.LineBreak());
            info.Inlines.Add(new System.Windows.Documents.Run(rows[ri].L) { Foreground = Muted, FontSize = 11, FontWeight = FontWeights.Bold });
            info.Inlines.Add(new System.Windows.Documents.LineBreak());
            info.Inlines.Add(new System.Windows.Documents.Run(rows[ri].V) { FontSize = 15 });
        }

        var text = ov?.Description ?? IgdbClient.S(d?["description_raw"]);
        bool fromWeb = false;
        if (string.IsNullOrWhiteSpace(text))          // pas de description IGDB : on la cherche sur un site en français (Steam, Wikipédia)
        {
            try { text = await main.FrenchDescription(game); fromWeb = !string.IsNullOrWhiteSpace(text); } catch { }
        }
        if (string.IsNullOrWhiteSpace(text)) desc.Text = "Pas de description.";
        else if (mine || fromWeb) desc.Text = text;          // déjà en français : pas de traduction
        else
        {
            desc.Text = text;
            try
            {
                var fr = await main.Translator.TranslateAsync(game.Id, text, cts.Token);
                if (!string.IsNullOrWhiteSpace(fr)) desc.Text = fr;
            }
            catch { }
        }

        {
            try
            {
                media = await TrailerFinder.FindAsync(main, game);
                var tv = media.FirstOrDefault(m => m.IsVideo);
                
                for (int i = 0; i < media.Count && i < 14; i++)
                {
                    int idx = i; var m = media[i];
                    var g = new Grid { Width = 250, Height = 141, Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand, Background = Brushes.Black };
                    var pic = new Image { Stretch = Stretch.UniformToFill };
                    g.Children.Add(pic);
                    _ = ThumbAsync(pic, m.Thumb ?? m.Url);
                    if (m.IsVideo)
                        g.Children.Add(new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = "▶", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) } });
                    g.MouseLeftButtonUp += (_, _) =>
                    {
                        new MediaWindow(owner, game.Name, media, idx) { ForceFull = m.IsVideo }.Show();
                    };
                    mediaBox.Children.Add(g); Register(g);        // navigable à la manette
                }
                if (media.Count == 0) mediaBox.Children.Add(new TextBlock { Text = "Aucune capture ni vidéo trouvée.", Foreground = Muted });
            }
            catch { mediaBox.Children.Add(new TextBlock { Text = "Médias indisponibles.", Foreground = Muted }); }
        }
    }

    async Task ThumbAsync(Image pic, string url)
    {
        if (string.IsNullOrEmpty(url)) return;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RAWGame/1.0");
            var bytes = await http.GetByteArrayAsync(url, cts.Token);
            var bi = new BitmapImage();
            bi.BeginInit(); bi.StreamSource = new System.IO.MemoryStream(bytes); bi.DecodePixelWidth = 500; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze();
            pic.Source = bi;
        }
        catch { }
    }

    // ---------------------------------------------------------------- listes d'icônes horizontales : 15 par page, bouton « + »
    const int PageSize = 12;

    void PagedStrip<T>(Panel host, List<T> items, Func<T, UIElement> make, int page = PageSize, bool revealAll = false)
    {
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        host.Children.Add(wrap);
        int shown = 0;
        Border plus = null;
        void Collapse()
        {
            foreach (var c in wrap.Children.OfType<FrameworkElement>().ToList()) Unregister(c);
            wrap.Children.Clear(); plus = null; shown = 0;
            More();
            if (nav.Count > 0 && wrap.Children.Count > 0 && wrap.Children[0] is FrameworkElement f0) { int k = nav.IndexOf(f0); if (k >= 0) SetFocus(k); }
        }
        void More(bool focusNew = false)
        {
            if (plus != null) { wrap.Children.Remove(plus); Unregister(plus); }
            int firstNew = nav.Count;
            int take = revealAll && shown > 0 ? items.Count : page;          // « + » : une partie d'abord, puis tout le reste d'un coup si revealAll
            foreach (var it in items.Skip(shown).Take(take)) { var el = make(it); wrap.Children.Add(el); if (el is FrameworkElement fe) Register(fe); }
            shown = Math.Min(items.Count, shown + take);
            if (shown < items.Count)
            {
                plus = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top,
                    Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5),
                    ToolTip = $"Afficher {(revealAll ? items.Count - shown : Math.Min(page, items.Count - shown))} de plus ({items.Count - shown} restants)",
                    Child = new TextBlock { Text = revealAll ? "+" + (items.Count - shown) : "+", FontSize = revealAll ? 20 : 30, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                plus.MouseLeftButtonUp += (_, _) => More(true);
                wrap.Children.Add(plus); Register(plus);
            }
            else
            {
                plus = null;
                if (revealAll && items.Count > page)          // tout est affiché : une tuile « − » permet de replier
                {
                    var less = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top,
                        Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), ToolTip = "Replier",
                        Child = new TextBlock { Text = "−", FontSize = 30, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                    less.MouseLeftButtonUp += (_, _) => Collapse();
                    wrap.Children.Add(less); Register(less);
                }
            }
            if (focusNew && firstNew < nav.Count) SetFocus(firstNew);
        }
        More();
    }

    /// <summary>Jeux similaires (IGDB), 10 au maximum ; ceux qui sont dans ma bibliothèque s'ouvrent dans le Big Picture, les autres dans la fiche normale.</summary>
    async void BuildGames()
    {
        try
        {
            gamesBox.Children.Add(new TextBlock { Text = "Recherche de jeux similaires…", Foreground = Muted });
            JsonNode d = null; try { d = await main.Igdb.GameAsync(game.Id); } catch { }
            var rel = await main.Igdb.RelatedAsync(game.Id, d);
            gamesBox.Children.Clear();
            var mine = allGames().ToDictionary(x => x.Id, x => x);
            var all = rel.Where(x => x.Id != game.Id).GroupBy(x => x.Id).Select(x => x.First()).Take(10).Select(x => mine.TryGetValue(x.Id, out var m) ? m : x).ToList();
            if (all.Count == 0) { gamesBox.Children.Add(new TextBlock { Text = "Aucun jeu similaire trouvé.", Foreground = Muted }); return; }
            UIElement Mini(Game g)
            {
                main.StartCoverFor(g, CancellationToken.None);
                var im = new Image { Stretch = Stretch.UniformToFill, Source = g.Cover };
                var gg = g;
                gg.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Game.Cover)) Dispatcher.BeginInvoke(() => im.Source = gg.Cover); };
                var b = new Border { Width = 64, Height = 96, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Child = im, ToolTip = gg.Name,
                    Background = new SolidColorBrush(Color.FromRgb(40, 44, 56)), BorderThickness = new Thickness(2),
                    BorderBrush = g.Id == game.Id ? Brushes.White : Brushes.Transparent };
                b.MouseLeftButtonUp += (_, _) => goTo(gg);
                return b;
            }
            var strip = new StackPanel();
            gamesBox.Children.Add(strip);
            PagedStrip(strip, all, Mini);
            var moreTxt = new TextBlock { Text = "🔄  Voir d'autres", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var moreBtn = new Border { CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 6, 0, 0), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Child = moreTxt,
                Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1) };
            var seen = new HashSet<int>(all.Select(x => x.Id)) { game.Id };
            int offset = 0; bool busy = false;
            moreBtn.MouseLeftButtonUp += async (_, _) =>
            {
                if (busy) return;
                busy = true; moreTxt.Text = "Recherche…";
                try
                {
                    var add = new List<Game>();
                    for (int tries = 0; tries < 4 && add.Count < 10; tries++)
                    {
                        var pg = await main.Igdb.MoreSimilarAsync(game, offset, 20);
                        offset += 20;
                        if (pg.Count == 0) { offset = 0; seen.Clear(); seen.Add(game.Id); break; }          // fin de la liste : on repart du début
                        foreach (var x in pg) if (add.Count < 10 && seen.Add(x.Id)) add.Add(mine.TryGetValue(x.Id, out var m2) ? m2 : x);
                    }
                    if (add.Count > 0)
                    {
                        foreach (var x in add) main.ApplyLibStatus(x);
                        if (strip.Children.Count > 0 && strip.Children[0] is Panel oldWrap) foreach (var c in oldWrap.Children.OfType<FrameworkElement>().ToList()) Unregister(c);
                        strip.Children.Clear();
                        PagedStrip(strip, add, Mini);          // les nouveaux jeux remplacent les précédents
                    }
                }
                catch (Exception ex) { main.LogAdd("Jeux similaires (Big Picture) : " + ex.Message); }
                moreTxt.Text = "🔄  Voir d'autres"; busy = false;
            };
            Register(moreBtn);
            gamesBox.Children.Add(moreBtn);
        }
        catch { }
    }

    // ---------------------------------------------------------------- succès
    /// <summary>Jeu PS3 : la même carte que dans la liste (trophées RPCS3, barre et icônes des trophées gagnés), dans la fiche.</summary>
    async Task<bool> LoadPs3Card()
    {
        try
        {
            var pe = main.Ps3EntryOf(game); var tl = main.TrophyLinkOf(game);
            if (!((main.Rpcs3Ready && pe != null) || (tl != null && tl != "none"))) return false;
            var title = main.Ps3TrophyName(game);
            var items = await main.LoadAchItemsAsync(new AchGame { Source = "rpcs3", Name = title, Detail = "PS3" });
            main.LogAdd($"Fiche Big Picture, trophées RPCS3 : « {title} » → {items?.Count ?? 0} trophée(s) · {main.Sources.Rpcs3LastMatch}");
            if (items == null || items.Count == 0) return false;
            RenderIconCard(items, "TROPHÉES PS3");
            return true;
        }
        catch (Exception ex) { try { main.LogAdd("Fiche Big Picture, trophées RPCS3 : " + ex.Message); } catch { } return false; }
    }

    /// <summary>Carte de la fiche : intitulé, pourcentage, barre et icônes de tous les succès / trophées.</summary>
    void RenderIconCard(List<AchItem> items, string label)
    {
        int e = items.Count(x => x.Earned == true); double pc = 100.0 * e / items.Count;
        var accentBrush = new SolidColorBrush(accent);
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = $"🏆  {(label.StartsWith("TROPH") ? "Mes trophées" : "Mes succès")} : {e} / {items.Count}  ({Math.Round(pc)} %)", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        var bar = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 12), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left, Width = 700 };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) });
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 700 * Math.Clamp(pc / 100, 0, 1), Background = accentBrush });
        box.Children.Add(bar);
        achBox.Children.Clear();
        achBox.Children.Add(box);
        AchGroups(achBox, items);
    }

    static BitmapImage LoadAchIcon(string icon)
    {
        BitmapImage bi;
        try { bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 112; bi.UriSource = new Uri(icon, UriKind.RelativeOrAbsolute); bi.EndInit(); }
        catch { var bytes = System.IO.File.ReadAllBytes(new Uri(icon).LocalPath); bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 112; bi.StreamSource = new System.IO.MemoryStream(bytes); bi.EndInit(); }          // icônes locales (trophées RPCS3) : lecture directe du fichier
        return bi;
    }

    /// <summary>Succès présentés comme sur la fiche du bureau : « ✔ Débloqués (n) » puis « 🔒 Verrouillés (n) », une rangée d'icônes chacun (+N pour tout voir), détail sous la sélection.</summary>
    void AchGroups(Panel host, List<AchItem> items)
    {
            var unlocked = items.Where(i => i.Earned == true).OrderByDescending(i => i.Date).ToList();
            var locked = items.Where(i => i.Earned != true).ToList();
            Func<AchItem, FrameworkElement> cell = it =>
            {
                // présentation façon Steam : bandeau d'icônes ; le détail (titre, description, date, rareté) s'affiche dessous à la sélection
                bool ok = it.Earned == true;
                var ic = new Image { Stretch = Stretch.UniformToFill, Opacity = ok ? 1 : 0.45 };
                if (!string.IsNullOrWhiteSpace(it.Icon))
                    try
                    {
                        var bi = LoadAchIcon(it.Icon);
                        ic.Source = ok ? bi : new FormatConvertedBitmap(bi, PixelFormats.Gray8, null, 0);          // verrouillé : en niveaux de gris
                    }
                    catch { }
                var cellGrid = new Grid();
                cellGrid.Children.Add(new TextBlock { Text = "🏆", FontSize = 24, Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                cellGrid.Children.Add(ic);
                if (ok) cellGrid.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromRgb(0x22, 0xc5, 0x5e)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 3, 0), IsHitTestVisible = false,
                    Child = new TextBlock { Text = "✔", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                else cellGrid.Children.Add(new TextBlock { Text = "🔒", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 3), IsHitTestVisible = false });
                string when = ok ? (it.Date > 0 ? "Débloqué le " + DateTimeOffset.FromUnixTimeSeconds((long)it.Date).LocalDateTime.ToString("d MMM yyyy") : "Débloqué")
                                 : (it.Rarity is double rr && rr > 0 ? $"{rr:0.#} % des joueurs" : "Verrouillé");
                var b = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, ClipToBounds = true, Child = cellGrid,
                    Background = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), BorderThickness = new Thickness(2), BorderBrush = ok ? new SolidColorBrush(Color.FromArgb(0xA0, 234, 179, 8)) : new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)),
                    Tag = (ok ? "✔  " : "🔒  ") + it.Title + (string.IsNullOrWhiteSpace(it.Desc) ? "" : "  —  " + it.Desc) + "   ·   " + when + "   ·   Ⓐ : guide",
                    ToolTip = (ok ? "✔ " : "🔒 ") + it.Title + (string.IsNullOrWhiteSpace(it.Desc) ? "" : "\n" + it.Desc) + "\n" + when };
                var itRef = it;
                b.MouseLeftButtonUp += (_, _) => new AchGuideWindow(owner, game.Name, itRef.Title, itRef.Url, MainWindow.AchKind(string.Join(" ", game.Platforms ?? new List<string>()))).Show();
                return b;
            };
            // comme Steam : débloqués en haut, verrouillés en bas ; chaque groupe = une rangée, puis « +N » (tout afficher) et « − » (replier)
            if (unlocked.Count > 0)
            {
                host.Children.Add(new TextBlock { Text = $"✔ Débloqués ({unlocked.Count})", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 6) });
                PagedStrip(host, unlocked, cell, 14, true);
            }
            if (locked.Count > 0)
            {
                host.Children.Add(new TextBlock { Text = $"🔒 Verrouillés ({locked.Count})", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 6) });
                PagedStrip(host, locked, cell, 14, true);
            }
            host.Children.Add(achDetail);
    }

    /// <summary>Jeu émulé (PCSX2, DuckStation…) : même carte que pour les trophées PS3, avec les succès RetroAchievements.</summary>
    async Task<bool> LoadEmuCard()
    {
        try
        {
            var ra = main.RaEmuGame(game); if (ra == null) return false;
            var items = await main.LoadAchItemsAsync(ra);
            main.LogAdd($"Fiche Big Picture, succès RetroAchievements : « {ra.Name} » → {items?.Count ?? 0} succès");
            if (items == null || items.Count == 0) return false;
            RenderIconCard(items, "SUCCÈS");
            return true;
        }
        catch (Exception ex) { try { main.LogAdd("Fiche Big Picture, succès RetroAchievements : " + ex.Message); } catch { } return false; }
    }

    async void LoadAch()
    {
        try
        {
            if (await LoadPs3Card()) return;
            bool notRec = false; try { if (main.EmuEntryOf(game) != null) notRec = await main.RaVersionNotRecognizedAsync(game); } catch { }
            if (notRec) { if (achCardEl != null) achCardEl.Visibility = Visibility.Collapsed; return; }          // version (région) non reconnue par RetroAchievements : pas de carte de succès
            if (await LoadEmuCard()) return;
            var n = MainWindow.NormName(game.Name);
            var a = main.AchGamesFor(game).Where(x => x.Total > 0).FirstOrDefault();          // même rapprochement que la fiche du bureau (et non plus le nom exact seulement)
            bool ps3Only = false;
            if (main.Rpcs3Ready && main.Ps3EntryOf(game) is { } pe)          // jeu PS3 : toujours les trophées lus dans RPCS3 (même si une fiche « 0 / 0 » existe ailleurs)          // jeu RPCS3 : trophées lus directement dans RPCS3
            { a = new AchGame { Source = "rpcs3", Name = main.Ps3TrophyName(game), Detail = "PS3" }; ps3Only = true; }
            main.LogAdd($"Fiche Big Picture, succès : « {game.Name} » → " + (ps3Only ? "RPCS3 (« " + a?.Name + " »)" : a == null ? "rien" : "fiche « " + a.Name + " » (" + a.Source + ")") + $" · Rpcs3Ready={main.Rpcs3Ready}");
            if (a == null) a = main.RaEmuGame(game);          // jeu émulé : succès RetroAchievements cherchés par nom
            if (a == null) a = main.XboxPcAchGame(game);          // jeu Xbox PC : succès lus chez Xbox (OpenXBL)
            if (a == null) { achBox.Children.Add(new TextBlock { Text = "Aucun succès enregistré pour ce jeu (page Succès de Sanctuary).", Foreground = Muted }); return; }

            var headHost = new StackPanel();
            achBox.Children.Add(headHost);
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var headTxt = new TextBlock { Text = $"🏆  {a.Earned} / {a.Total}  ({Math.Round(a.Percent)} %)", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(headTxt);
            if (!string.IsNullOrEmpty(a.Badge)) head.Children.Add(Pill(a.Badge, Color.FromArgb(0x80, 234, 179, 8)));
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 0, 0, 12), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left, Width = 700 };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) });
            var barFill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 700 * Math.Clamp(a.Percent / 100, 0, 1), Background = new SolidColorBrush(accent) };
            bar.Children.Add(barFill);
            headHost.Children.Add(head); headHost.Children.Add(bar);

            var key = MainWindow.NormName(a.Name) + "|" + MainWindow.NormName(a.Detail ?? "");
            var file = System.IO.Path.Combine(Paths.Data, "ach_items.json");
            var items = (a.Source == "rpcs3" || a.Source == "ra") ? null : await Task.Run(() => (Json.Read<Dictionary<string, List<AchItem>>>(file) ?? new()).GetValueOrDefault(key));      // trophées RPCS3 : toujours relus (état à jour)
            if (items == null || items.Count == 0)
            {
                try
                {
                    items = await main.LoadAchItemsAsync(a);
                    main.LogAdd($"Fiche Big Picture, succès : {items?.Count ?? 0} élément(s) lus (" + main.Sources.LastSource + ")");
                    if (items != null && items.Count > 0 && a.Source != "rpcs3" && a.Source != "ra")
                        await Task.Run(() => { var c = Json.Read<Dictionary<string, List<AchItem>>>(file) ?? new(); c[key] = items; Json.Write(file, c); });
                }
                catch (Exception ex) { main.LogAdd("Fiche Big Picture, succès : " + ex.Message); }
            }
            if (items == null || items.Count == 0) { achBox.Children.Add(new TextBlock { Text = "Liste détaillée indisponible.", Foreground = Muted }); return; }

            int nEarned = items.Count(i => i.Earned == true), nTotal = items.Count;
            if (ps3Only || a.Total == 0) { double pc = 100.0 * nEarned / Math.Max(1, nTotal); headTxt.Text = $"🏆  {nEarned} / {nTotal}  ({Math.Round(pc)} %)"; barFill.Width = 700 * Math.Clamp(pc / 100, 0, 1); }
            AchGroups(achBox, items);
        }
        catch (Exception ex) { try { main.LogAdd("Fiche Big Picture, succès : " + ex.Message); } catch { } }
    }
}
