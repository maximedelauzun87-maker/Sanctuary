using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace RAWGame;

/// <summary>Mode « Big Picture » plein écran : fond du jeu en fondu avec zoom lent, couleur d'accent tirée de la jaquette, rangée de jaquettes centrée et animée, manette ou clavier.</summary>
public partial class BigPictureWindow : Window
{
    readonly MainWindow main;
    // pointeur de la Wiimote (barre de capteur) : déplace le curseur Windows, A = clic
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    readonly DispatcherTimer wiiPtr = new() { Interval = TimeSpan.FromMilliseconds(16) };
    double wiiSx = -1, wiiSy; bool wiiAWas; bool wiiUsed; string padKind = ""; bool joyHad; long joyScanAt, xiScanAt; uint xiMask;          // manette utilisée : xbox, generic, shield, wii, wiin

    /// <summary>Wiimote : − / + changent de groupe (PC ◀ ▶ Émulation), 1 / 2 changent de plateforme (LB / RB) ; croix, A, B inchangés.</summary>
    static ushort WiiToBig(ushort b)
    {
        ushort r = (ushort)(b & ~(0x30 | 0x4000 | 0x8000));
        if ((b & 0x20) != 0) r |= 0x0400;          // − → groupe précédent
        if ((b & 0x10) != 0) r |= 0x0800;          // + → groupe suivant
        if ((b & 0x4000) != 0) r |= 0x0100;        // 1 → LB (plateforme précédente)
        if ((b & 0x8000) != 0) r |= 0x0200;        // 2 → RB (plateforme suivante)
        return r;
    }

    void GroupStep(int dir)
    {
        var order = new[] { "pc", "emu" }.Where(tabGroup.Contains).ToList();
        if (order.Count < 2) return;
        int k = Math.Max(0, order.IndexOf(bgGroup));
        SetGroup(order[(k + dir + order.Count) % order.Count]);
    }

    /// <summary>Boutons en bas d'écran quand une Wiimote (avec ou sans Nunchuk) est connectée.</summary>
    void BuildWiiHints()
    {
        hints.Children.Clear();
        bool nun = WiimotePad.Nunchuk;
        HintRow(nun ? "WIIMOTE + NUNCHUK" : "WIIMOTE");
        XHint(nun ? "A · Z" : "A", Color.FromRgb(16, 185, 70), "Valider");
        XHint(nun ? "B · C" : "B", Color.FromRgb(239, 68, 68), "Retour");
        XHint("−  +", null, "◀ PC · Rétro ▶");
        XHint("1  2", null, "◀ Plateforme ▶");
        XHint(nun ? "Stick" : "✚", null, "Naviguer");
        XHint("🎯", null, "Viser = curseur · A = clic");
        XHint("⌂", null, "Quitter");
    }

    void WiimotePointerStep()
    {
        try
        {
            if (!wiiUsed || !IsActive || !IsVisible || main.GameRunningNow || !WiimotePad.TryPointer(out var nx, out var ny)) { wiiSx = -1; wiiAWas = false; return; }          // sans Wiimote : rien à faire
            var target = PointToScreen(new Point(nx * ActualWidth, ny * ActualHeight));
            if (wiiSx < 0) { wiiSx = target.X; wiiSy = target.Y; }
            wiiSx += (target.X - wiiSx) * 0.4; wiiSy += (target.Y - wiiSy) * 0.4;          // lissage : la main tremble
            SetCursorPos((int)Math.Round(wiiSx), (int)Math.Round(wiiSy));
            {
                bool a = WiimotePad.WiimoteA;
                if (a && !wiiAWas) mouse_event(0x2, 0, 0, 0, UIntPtr.Zero);          // bouton gauche enfoncé
                if (!a && wiiAWas) mouse_event(0x4, 0, 0, 0, UIntPtr.Zero);
                wiiAWas = a;
            }
        }
        catch { }
    }
    readonly ListBox shelf = new();
    readonly StackPanel tabsRow = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock title = new(), clock = new(), empty = new(), counter = new(), sub = new();
    readonly WrapPanel pills = new() { Margin = new Thickness(0, 10, 0, 0) };
    readonly TextBlock pillsAch = new() { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 14, 0, 0), Visibility = Visibility.Collapsed };

    /// <summary>Succès / trophées : texte et pourcentage à droite de la ligne de pastilles.</summary>
    string achText; Game achGame;
    void SetPillsAch(string text) { achText = text; achGame = Selected; ApplyAchPill(); }
    void ApplyAchPill()          // les succès sont une pastille de la ligne (refaite avec la ligne si elle est reconstruite)
    {
        var old = pills.Children.OfType<Border>().FirstOrDefault(x => (x.Tag as string) == "ach");
        if (old != null) pills.Children.Remove(old);
        if (achText == null || achGame == null || achGame != Selected) return;
        var b = Pill(achText); b.Tag = "ach"; pills.Children.Add(b);
    }
    static readonly Dictionary<string, (string Name, string Wiki)> ConsoleInfo = new()
    {
        ["ps1"] = ("PlayStation", "PlayStation_(console)"),
        ["ps2"] = ("PlayStation 2", "PlayStation_2"),
        ["ps3"] = ("PlayStation 3", "PlayStation_3"),
        ["psp"] = ("PSP", "PlayStation_Portable"),
        ["wii"] = ("Wii", "Wii"),
        ["wiiu"] = ("Wii U", "Wii_U"),
        ["gc"] = ("GameCube", "GameCube"),
        ["n64"] = ("Nintendo 64", "Nintendo_64"),
        ["snes"] = ("Super Nintendo", "Super_Nintendo_Entertainment_System"),
        ["md"] = ("Mega Drive", "Sega_Genesis"),
        ["sms"] = ("Master System", "Master_System"),
        ["saturn"] = ("Sega Saturn", "Sega_Saturn"),
        ["dc"] = ("Dreamcast", "Dreamcast"),
        ["nes"] = ("NES", "Nintendo_Entertainment_System"),
        ["neo"] = ("Neo Geo", "Neo_Geo_(system)"),
        ["pce"] = ("PC Engine", "TurboGrafx-16"),
        ["arcade"] = ("Arcade", "Arcade_game"),
    };
    static readonly System.Net.Http.HttpClient consoleHttp = CreateConsoleHttp();
    static System.Net.Http.HttpClient CreateConsoleHttp() { var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0 (game library)"); return h; }
    static readonly Dictionary<string, BitmapImage> consoleImgs = new();

    /// <summary>Photo de la console : lue dans le cache (%APPDATA%\Sanctuary\consoles), sinon téléchargée une fois depuis Wikipédia puis gardée.</summary>
    async void LoadConsoleImage(string key, Image target)
    {
        try
        {
            if (consoleImgs.TryGetValue(key, out var have)) { target.Source = have; return; }
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sanctuary", "consoles");
            System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, key + ".img");
            if (!System.IO.File.Exists(file) || new System.IO.FileInfo(file).Length < 1000)
            {
                var data = await Task.Run(async () =>
                {
                    var wiki = ConsoleInfo[key].Wiki;
                    // plusieurs chemins : résumé de la page (vignette, puis image d'origine), puis l'image principale de la page ; la première qui répond gagne
                    var urls = new List<string>();
                    try
                    {
                        var json = await consoleHttp.GetStringAsync("https://en.wikipedia.org/api/rest_v1/page/summary/" + wiki);
                        var node = System.Text.Json.Nodes.JsonNode.Parse(json);
                        var u1 = node?["thumbnail"]?["source"]?.GetValue<string>(); if (u1 != null) urls.Add(u1);
                        var u2 = node?["originalimage"]?["source"]?.GetValue<string>(); if (u2 != null) urls.Add(u2);
                    }
                    catch { }
                    try
                    {
                        var json = await consoleHttp.GetStringAsync("https://en.wikipedia.org/w/api.php?action=query&prop=pageimages&format=json&redirects=1&pithumbsize=600&titles=" + wiki);
                        var pages = System.Text.Json.Nodes.JsonNode.Parse(json)?["query"]?["pages"] as System.Text.Json.Nodes.JsonObject;
                        if (pages != null) foreach (var kv in pages) { var u3 = kv.Value?["thumbnail"]?["source"]?.GetValue<string>(); if (u3 != null) urls.Add(u3); }
                    }
                    catch { }
                    foreach (var url in urls)
                    {
                        try
                        {
                            var bytes = await consoleHttp.GetByteArrayAsync(url);
                            if (bytes.Length > 1000) { try { using var ms = new System.IO.MemoryStream(bytes); var test = new BitmapImage(); test.BeginInit(); test.CacheOption = BitmapCacheOption.OnLoad; test.StreamSource = ms; test.EndInit(); return bytes; } catch { } }          // l'image doit être lisible (pas un SVG ni un format inconnu)
                        }
                        catch { }
                    }
                    return null;
                });
                if (data == null) { try { main.LogAdd("Photo de console « " + key + " » introuvable sur Wikipédia (le nom seul s'affiche)"); } catch { } return; }
                System.IO.File.WriteAllBytes(file, data);
            }
            var bi = new BitmapImage();
            try { bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(file); bi.DecodePixelHeight = 260; bi.EndInit(); bi.Freeze(); }
            catch { try { System.IO.File.Delete(file); } catch { } return; }          // fichier abîmé : supprimé, il sera retéléchargé au prochain affichage
            consoleImgs[key] = bi;
            target.Source = bi;
        }
        catch { }
    }
    readonly StackPanel plats = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
    readonly Border playBtn = new(), sheetBtn = new();
    readonly TextBlock playLabel = new();
    readonly Image bgA = new(), bgB = new();
    readonly Grid bgHost = new();
    readonly Border tint = new();
    readonly StackPanel hints = new() { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
    WrapPanel hintRow;

    /// <summary>Nouvelle ligne de boutons en bas d'écran, avec une étiquette (« XBOX », « WIIMOTE »…) si plusieurs manettes sont montrées.</summary>
    void HintRow(string title)
    {
        hintRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        if (!string.IsNullOrEmpty(title))
            hintRow.Children.Add(new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0x55, 124, 92, 255)), Child = new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.Black, Foreground = Brushes.White } });
        hints.Children.Add(hintRow);
    }
    /// <summary>Ligne de boutons précédée d'une vignette mauve par manette connectée ; celle qu'on utilise est en plein, les autres atténuées.</summary>
    void HintRowPads(List<string> names)
    {
        hintRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var n in names)
        {
            bool active = names.Count == 1 || string.Equals(n, padName, StringComparison.OrdinalIgnoreCase);
            hintRow.Children.Add(new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(active ? (byte)0xAA : (byte)0x40, 124, 92, 255)),
                Child = new TextBlock { Text = n.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Black, Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(190, 194, 210)) } });
        }
        hintRow.Children.Add(new Border { Width = 6 });
        hints.Children.Add(hintRow);
    }

    readonly List<(string Name, Func<List<Game>> Items)> tabs = new();
    readonly List<Border> tabChips = new();
    readonly SolidColorBrush accentBrush = new(Color.FromRgb(124, 92, 255));
    readonly TextBlock musicBtnText = new() { Text = "🎵  Aucune musique (Paramètres)", FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
    List<Game> current = new();
    int tab;
    Color accent = Color.FromRgb(124, 92, 255);
    Game watched; System.ComponentModel.PropertyChangedEventHandler watchHandler;
    readonly DispatcherTimer pad = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    ushort lastButtons, lastNav; int holdTicks, navHold;
    MediaPlayer music; bool muted;
    ImageSource bgCurrent;
    double scrollTarget, scrollCur; bool scrolling;
    Viewbox sideBoxF; StackPanel infoF; static bool gridPref; bool gridMode, lastBoth;
    BigSheet sheet; Grid rootGrid;
    readonly StackPanel sidePanel = new() { Width = 540 };
    readonly Border trailerCard = new(), achCard = new();
    readonly MediaElement trailerPlayer = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    Microsoft.Web.WebView2.Wpf.WebView2 trailerWv; Grid trailerGrid; FrameworkElement playOverlay; bool trailerPlaying;
    readonly DispatcherTimer cursorTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    Point lastMouse;
    readonly Image trailerImg = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock trailerCap = new() { FontSize = 12, FontWeight = FontWeights.Bold };
    readonly StackPanel achInner = new();
    readonly Dictionary<int, List<IgdbClient.MediaItem>> mediaCache = new();
    Dictionary<string, List<AchItem>> achCache;
    List<IgdbClient.MediaItem> curMedia = new(); IgdbClient.MediaItem trailer; int sideVer;

    public BigPictureWindow(MainWindow main)
    {
        this.main = main;
        Title = "Sanctuary — Big Picture";
        main.Cfg.BigWindowed = false;          // toujours plein écran à l'ouverture (F11 bascule pour la session seulement)
        ApplyWindowMode();
        UseLayoutRounding = true; SnapsToDevicePixels = true; BigSound.Enabled = false;
        MainWindow.LiveTimeChanged += LiveTimeUpdate;
        Closed += (_, _) => { MainWindow.LiveTimeChanged -= LiveTimeUpdate; BigSound.Enabled = false; BigSound.MusicPlaying = false; BigSound.Close(); };
        Background = new SolidColorBrush(Color.FromRgb(6, 8, 12));
        Foreground = Brushes.White; FontFamily = new FontFamily("Bahnschrift, Segoe UI");

        BuildTabs();
        var root = new Grid(); rootGrid = root;

        // ----- fond : deux couches pour le fondu enchaîné, zoom lent, voile de couleur d'accent
        foreach (var im in new[] { bgA, bgB })
        {
            im.Stretch = Stretch.UniformToFill;
            bgHost.Children.Add(im);
        }
        bgB.Opacity = 0;
        bgHost.RenderTransformOrigin = new Point(0.5, 0.5);
        root.Children.Add(bgHost);
        trailerPlayer.MediaFailed += (_, e) => { main.LogAdd("Bande-annonce : lecture impossible (" + e.ErrorException?.Message + ")"); StopTrailer(); };
        trailerPlayer.MediaOpened += (_, _) => trailerPlayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900)));
        tint.Background = new LinearGradientBrush(new GradientStopCollection {
            new(Color.FromArgb(0x55, 124, 92, 255), 0), new(Color.FromArgb(0x00, 0, 0, 0), 0.5) }, 135);
        tint.IsHitTestVisible = false; root.Children.Add(tint);
        var scanBrush = new DrawingBrush { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 4, 4), Viewbox = new Rect(0, 0, 4, 4), ViewboxUnits = BrushMappingMode.Absolute,
            Drawing = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x34, 0, 0, 0)), null, new RectangleGeometry(new Rect(0, 0, 4, 1.5))) };
        scanBrush.Freeze();
        scanlines = new Border { IsHitTestVisible = false, Background = scanBrush, Visibility = Visibility.Collapsed };      // lignes de balayage façon écran cathodique (espace émulation)
        root.Children.Add(scanlines);
        root.Children.Add(new Border { IsHitTestVisible = false, Background = new LinearGradientBrush(new GradientStopCollection {
            new(Color.FromArgb(0xC8, 6, 8, 12), 0), new(Color.FromArgb(0x20, 6, 8, 12), 0.3), new(Color.FromArgb(0xB0, 6, 8, 12), 0.62), new(Color.FromArgb(0xFC, 6, 8, 12), 1) }, 90) });
        root.Children.Add(new Border { IsHitTestVisible = false, Background = new RadialGradientBrush(new GradientStopCollection {
            new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(0xB0, 0, 0, 0), 1) }) });

        var layout = new Grid { Margin = new Thickness(64, 30, 64, 26) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // aperçu de la liste suivante
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ----- barre du haut en verre : catégories à gauche, musique + heure à droite
        var top = new Grid();
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clock.FontSize = 26; clock.FontWeight = FontWeights.Light; clock.VerticalAlignment = VerticalAlignment.Center; clock.HorizontalAlignment = HorizontalAlignment.Right;
        var rightBox = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        searchChipText = new TextBlock { Text = "🔍  Rechercher", FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        searchChip = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 6, 14, 6), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1), MaxWidth = 300,
            Child = searchChipText, ToolTip = "Rechercher un jeu (manette : bouton Vue ⧉ ; clavier : F3 ou Ctrl+F)" };
        searchChip.MouseLeftButtonUp += (_, _) => ToggleSearch();
        filterChipText = new TextBlock { Text = "⚙  Filtres", FontSize = 14 };
        filterChip = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 6, 14, 6), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = filterChipText, ToolTip = "Filtrer par genre, boutique, année et trier (manette : clic du stick gauche L3 ; clavier : F4)" };
        filterChip.MouseLeftButtonUp += (_, _) => ToggleFilter();
        filterChip.Visibility = Visibility.Collapsed; searchChip.Visibility = Visibility.Collapsed;      // Rechercher / Filtres : retirés du haut (boutons de la manette en bas, F3 / F4 au clavier) pour laisser toute la place aux logos
        AddTopChips(rightBox); rightBox.Children.Add(filterChip); rightBox.Children.Add(searchChip); rightBox.Children.Add(padBat); rightBox.Children.Add(clock);
        Grid.SetColumn(rightBox, 2); top.Children.Add(rightBox);
        musicChip = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 6, 14, 6), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
            MaxWidth = 460, Child = musicBtnText, ToolTip = "Playlist : clique pour la liste, ◀ ▶ pour changer de musique" };
        musicChip.MouseLeftButtonUp += (_, _) => ToggleMusicList();
        musicChip.Visibility = Visibility.Collapsed;          // plus de playlist
        Grid.SetColumn(musicChip, 0); top.Children.Add(musicChip);
        var contactsCard = BuildContactsCard(); chipContacts = contactsCard; Grid.SetRow(contactsCard, 0); Grid.SetColumn(contactsCard, 0); top.Children.Add(contactsCard);          // carte Contacts en haut à gauche

        var glass = glassBar = new Border { CornerRadius = new CornerRadius(28), Padding = new Thickness(14, 4, 14, 2), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1200,
            Background = new SolidColorBrush(Color.FromArgb(0x70, 10, 12, 20)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = tabsRow } };
        glass.Margin = new Thickness(0);
        Grid.SetRow(glass, 0); Grid.SetColumn(glass, 1); top.Children.Add(glass);      // barre des plateformes centrée sur l'écran ; filtres / recherche / heure à droite
        layout.Children.Add(top);

        // ----- infos du jeu
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 6) };
        sub.FontSize = 14; sub.FontWeight = FontWeights.Bold; sub.Foreground = accentBrush; sub.Margin = new Thickness(2, 0, 0, 0);
        title.FontSize = 62; title.FontWeight = FontWeights.Black; title.TextWrapping = TextWrapping.Wrap; title.MaxHeight = 150;
        title.RenderTransform = new TranslateTransform();
        playLabel.FontSize = 21; playLabel.FontWeight = FontWeights.Black;
        playBtn.CornerRadius = new CornerRadius(30); playBtn.Padding = new Thickness(38, 11, 38, 11); playBtn.Child = playLabel; playBtn.Cursor = Cursors.Hand; playBtn.Margin = new Thickness(0, 0, 14, 0);
        playBtn.MouseLeftButtonUp += (_, _) => Activate_Selected();
        sheetBtn.CornerRadius = new CornerRadius(30); sheetBtn.Padding = new Thickness(26, 11, 26, 11); sheetBtn.Cursor = Cursors.Hand;
        sheetBtn.Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)); sheetBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)); sheetBtn.BorderThickness = new Thickness(1);
        sheetBtn.Child = new TextBlock { Text = "ℹ  Fiche", FontSize = 18, FontWeight = FontWeights.SemiBold };
        sheetBtn.MouseLeftButtonUp += (_, _) => OpenSheet();
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        btnRow.Children.Add(playBtn); btnRow.Children.Add(sheetBtn);
        DockPanel.SetDock(pillsAch, Dock.Right); var pillRow = new DockPanel(); pillRow.Children.Add(pillsAch); pillRow.Children.Add(pills); info.Children.Add(sub); info.Children.Add(title); info.Children.Add(plats); info.Children.Add(pillRow); btnRowF = btnRow; info.Children.Add(btnRow); ApplyDeckUi();      // boutons Jouer / Fiche sous le titre seulement en style Steam Deck (F8) ; sinon A ouvre la fiche
        Grid.SetRow(info, 1); layout.Children.Add(info); infoF = info;
        BuildSide();
        var sideBox = sideBoxF = new Viewbox { Child = sidePanel, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 0) };
        Grid.SetRow(sideBox, 1); layout.Children.Add(sideBox);

        // ----- rangée de jaquettes (sélection centrée, animations douces)
        shelf.Background = Brushes.Transparent; shelf.BorderThickness = new Thickness(0); shelf.Height = 400;
        shelf.Resources["AccentColor"] = accent;
        ScrollViewer.SetHorizontalScrollBarVisibility(shelf, ScrollBarVisibility.Hidden);
        ScrollViewer.SetVerticalScrollBarVisibility(shelf, ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(shelf, true);                       // requis pour la virtualisation
        VirtualizingPanel.SetIsVirtualizing(shelf, true);
        VirtualizingPanel.SetVirtualizationMode(shelf, VirtualizationMode.Standard);     // pas de recyclage : un conteneur recyclé garde son zoom / son état de sélection et fait clignoter les jaquettes
        VirtualizingPanel.SetScrollUnit(shelf, ScrollUnit.Pixel);             // défilement fluide au pixel malgré la virtualisation
        VirtualizingPanel.SetCacheLength(shelf, new VirtualizationCacheLength(8));
        VirtualizingPanel.SetCacheLengthUnit(shelf, VirtualizationCacheLengthUnit.Item);
        RenderOptions.SetBitmapScalingMode(shelf, BitmapScalingMode.LowQuality);
        shelf.ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse(
            "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><VirtualizingStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>");
        var shelfBase = (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>
  <Setter Property='Margin' Value='14,30,14,34'/>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='Bd' CornerRadius='16' BorderThickness='3' BorderBrush='Transparent' RenderTransformOrigin='0.5,0.5'>
        <Border.RenderTransform><ScaleTransform ScaleX='1' ScaleY='1'/></Border.RenderTransform>
        <ContentPresenter/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsSelected' Value='True'>
          <Setter TargetName='Bd' Property='BorderBrush' Value='White'/>
          <Trigger.EnterActions><BeginStoryboard><Storyboard>
            <DoubleAnimation Storyboard.TargetName='Bd' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='1.12' Duration='0:0:0.15'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>
            <DoubleAnimation Storyboard.TargetName='Bd' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='1.12' Duration='0:0:0.15'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>
          </Storyboard></BeginStoryboard></Trigger.EnterActions>
          <Trigger.ExitActions><BeginStoryboard><Storyboard>
            <DoubleAnimation Storyboard.TargetName='Bd' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='1' Duration='0:0:0.2'/>
            <DoubleAnimation Storyboard.TargetName='Bd' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='1' Duration='0:0:0.2'/>
          </Storyboard></BeginStoryboard></Trigger.ExitActions>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate>
  </Setter.Value></Setter>
</Style>");
        shelf.ItemContainerStyle = shelfBase;
        // la première et la dernière jaquette reçoivent un grand espace en bout de rangée : toutes, y compris les extrémités, peuvent se placer pile au centre de l'écran
        shelf.ItemContainerStyleSelector = new ShelfEnds(this, shelfBase);
        var itemTpl = new DataTemplate();
        var vb = new FrameworkElementFactory(typeof(Viewbox));
        vb.SetValue(WidthProperty, 190.0); vb.SetValue(HeightProperty, 285.0);
        var cc = new FrameworkElementFactory(typeof(ContentControl));
        cc.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding());
        cc.SetValue(ContentControl.ContentTemplateProperty, Application.Current.Resources["CoverTemplate"]);
        vb.AppendChild(cc);
        itemTpl.VisualTree = vb;
        shelf.ItemTemplate = itemTpl;
        shelf.SelectionChanged += (_, _) => { BigSound.Move(); OnSelected(); };
        shelf.PreviewMouseLeftButtonUp += (_, e) =>          // un clic sur une jaquette ouvre sa fiche dans le Big Picture
        {
            if (sheet != null || e.OriginalSource is not DependencyObject d) return;
            var item = ItemsControl.ContainerFromElement(shelf, d) as ListBoxItem;
            if (item == null) return;
            shelf.SelectedItem = item.DataContext; OpenSheet(); e.Handled = true;
        };
        Grid.SetRow(shelf, 2); layout.Children.Add(shelf);
        gridMode = false; if (gridPref) ApplyShelfMode();          // mode grille choisi lors d'une ouverture précédente

        // ----- aperçu de la liste suivante (assombri, non navigable) sous la rangée de jaquettes
        previewTitle = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 195)), Margin = new Thickness(6, 0, 0, 6) };
        previewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        previewHost = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Opacity = 0.55, IsHitTestVisible = false, Visibility = Visibility.Collapsed, ClipToBounds = true };
        previewHost.Children.Add(previewTitle); previewHost.Children.Add(previewRow);
        Grid.SetRow(previewHost, 3); layout.Children.Add(previewHost);

        // ----- pied : touches en « keycaps » + compteur
        var foot = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        counter.FontSize = 14; counter.Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 195)); counter.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(counter, Dock.Right); foot.Children.Add(counter);
        BuildHints(false);
        foot.Children.Add(hints);
        Grid.SetRow(foot, 4); layout.Children.Add(foot);
        root.Children.Add(layout);
        musicRows = new StackPanel();
        musicPop = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(40, 150, 0, 0), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(8), MinWidth = 380, MaxWidth = 560, Background = new SolidColorBrush(Color.FromArgb(0xE6, 12, 14, 24)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = musicRows } };
        Panel.SetZIndex(musicPop, 60);
        root.Children.Add(musicPop);
        BuildSearchPop(root);
        BuildFilterPop(root);

        empty.Text = "Aucun jeu PC lançable trouvé.\nImporte tes jeux depuis Paramètres."; empty.FontSize = 26; empty.TextAlignment = TextAlignment.Center;
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center;
        empty.Foreground = new SolidColorBrush(Color.FromRgb(160, 166, 185)); empty.Visibility = Visibility.Collapsed;
        root.Children.Add(empty);

        BuildIntro(root);
        BuildEntry(root);
        // Mise à l'échelle : l'interface est dessinée pour 1080 unités de haut ; sur une TV 1920x1080 en 150 % (= 720 unités) tout serait trop gros
        var scaleBox = new Viewbox { Stretch = Stretch.Uniform, Child = root };
        root.Width = 1920; root.Height = 1080;
        SizeChanged += (_, _) =>
        {
            if (ActualHeight <= 0 || ActualWidth <= 0) return;
            double w = 1080.0 * ActualWidth / ActualHeight, h = 1080;       // 16:9, 16:10, ultra-large : hauteur de référence 1080
            if (w < 1600) { w = 1600; h = 1600.0 * ActualHeight / ActualWidth; }   // écrans presque carrés / verticaux : largeur minimale, la hauteur s'adapte
            root.Width = w; root.Height = h;
        };
        Content = scaleBox;

        KeyDown += OnKey;
        // fiche ouverte : les flèches vont à la fiche AVANT que la rangée de jaquettes (ou la liste) derrière ne les reçoive
        PreviewKeyDown += (s, e) => { if (sheet != null && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) OnKey(s, e); };
        DateTime lastInstChk = DateTime.MinValue;
        Activated += async (_, _) =>          // retour dans le Big Picture après une installation : INSTALLER devient JOUER
        {
            try
            {
                if (Selected == null || Selected.LaunchVisibility == Visibility.Visible || (DateTime.Now - lastInstChk).TotalSeconds < 20) return;
                lastInstChk = DateTime.Now;
                await main.ScanLaunchers(true);
                main.ApplyLaunch(Selected);
                if (Selected.LaunchVisibility == Visibility.Visible) OnSelectedDeferred();
            }
            catch { }
        };
        Activated += (_, _) => SteamDialogPad.BigPictureCursor(true);      // curseur système invisible tant que le Big Picture est au premier plan
        Deactivated += (_, _) => { if (!SteamDialogPad.Active || XboxDialogPad.Running || SteamDialogPad.DialogOpen) SteamDialogPad.BigPictureCursor(false); };      // pendant l'ouverture de la boîte Steam, le pointeur reste caché jusqu'à son apparition
        Closed += (_, _) => SteamDialogPad.BigPictureCursor(false);
        { Action onPs3Exit = () => { try { if (Selected != null) LoadSide(Selected); } catch { } }; main.Ps3Exited += onPs3Exit; Closed += (_, _) => main.Ps3Exited -= onPs3Exit; }          // jeu RPCS3 fermé : trophées du panneau latéral relus
        // le curseur de la souris se cache après quelques secondes d'inactivité (et pendant l'usage manette / clavier)
        ForceCursor = true; Cursor = Cursors.None;
        cursorTimer.Tick += (_, _) => { cursorTimer.Stop(); Cursor = Cursors.None; ForceCursor = true; };
        // un jeu tourne : le curseur (souris, souris manette du jeu abandonware…) ne bouge plus rien dans le Big Picture
        PreviewMouseMove += (_, e) => { if (main.GameRunningNow) e.Handled = true; };
        PreviewMouseDown += (_, e) => { if (main.GameRunningNow) e.Handled = true; };
        PreviewMouseUp += (_, e) => { if (main.GameRunningNow) e.Handled = true; };
        PreviewMouseWheel += (_, e) => { if (main.GameRunningNow) e.Handled = true; };
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - lastMouse.X) + Math.Abs(p.Y - lastMouse.Y) < 4) return;
            lastMouse = p;      // le pointeur reste caché dans le Big Picture (la souris fonctionne toujours, sans curseur visible)
        };
        Loaded += (_, _) =>
        {
            // zoom très lent et continu du fond
            SelectTab(DeckStartTab(), false, true);
            UpdateClock(); clockTimer.Tick += (_, _) => UpdateClock(); clockTimer.Start();
            pad.Tick += (_, _) => PollPad(); pad.Start(); PollPad();
            wiiPtr.Tick += (_, _) => WiimotePointerStep(); wiiPtr.Start();
            Focus();
        };
        Closed += (_, _) => { StopTrailer(); cursorTimer.Stop(); pad.Stop(); wiiPtr.Stop(); clockTimer.Stop(); CompositionTarget.Rendering -= ScrollStep; try { music?.Stop(); music?.Close(); } catch { } };
    }

    /// <summary>Boutons Xbox en avant (A vert, B rouge, X bleu, Y jaune…) ; l'aide clavier s'affiche seulement si aucune manette n'est détectée.</summary>
    /// <summary>Plein écran (par défaut) ou fenêtre redimensionnable ; F11 bascule et le choix est mémorisé.</summary>
    void ApplyWindowMode()
    {
        if (main.Cfg.BigWindowed)
        {
            WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize;
            Width = 1280; Height = 760; MinWidth = 900; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else { WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; }
    }

    void ToggleWindowMode()
    {
        main.Cfg.BigWindowed = !main.Cfg.BigWindowed;
        if (!main.Cfg.BigWindowed) WindowState = WindowState.Normal;         // WPF : repasser par Normal avant de changer le style
        ApplyWindowMode();
    }

    void BuildHints(bool pad)
    {
        if (padKind.StartsWith("wii")) { BuildWiiHints(); return; }
        hints.Children.Clear();
        var connNames = main.PadNamesConnected(); padNamesShown = string.Join(" · ", connNames);
        if (connNames.Count > 0) HintRowPads(connNames); else HintRow(padName != null ? padName.ToUpperInvariant() : padKind == "generic" ? "MANETTE" : padKind == "shield" ? "SHIELD" : padKind == "xbox" ? "XBOX" : null); XboxHints();
    }

    /// <summary>Disposition des lettres de la manette : « xbox », « sony » ou « nintendo ». Forcée par le fichier manette_style.txt (dans le dossier de données) sinon devinée d'après son nom.</summary>
    string PadStyle()
    {
        (string Style, string Name) pr = MainWindow.Bt8BitDoName().Length > 0 ? ("", "") : PadProfiles.Get(padKey);          // le nom Bluetooth détecté (M30, SN30…) prime sur un ancien réglage enregistré ; réglage retenu pour cette référence de manette (Paramètres > Contrôleurs)
        if (pr.Style is "xbox" or "sony" or "nintendo" or "sega") return pr.Style;
        if (System.Text.RegularExpressions.Regex.IsMatch(padName ?? "", @"\bm30\b|mega ?drive|genesis|saturn", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "sega";          // 8BitDo M30 : manette à 6 boutons façon Sega
        var vid = (padKey ?? "").Split(':')[0].ToUpperInvariant();
        if (vid == "054C") return "sony";          // PlayStation
        if (vid is "057E" or "2DC8") return "nintendo";          // Nintendo, 8BitDo
        var n = padName ?? "";
        if (n.Contains("Dual", StringComparison.OrdinalIgnoreCase) || n.Contains("PlayStation", StringComparison.OrdinalIgnoreCase)) return "sony";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"8bitdo|sn30|m30|nintendo|switch|pro controller|joy-?con", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "nintendo";
        return "xbox";
    }

    void XboxHints()
    {
        // boutons Xbox toujours affichés en bas, manette connectée ou non
        // seulement les boutons utiles
        var style = PadStyle();
        bool sony = style == "sony";      // DualShock / DualSense : les noms des boutons PlayStation
        XHint("✚", null, "Naviguer");
        if (style == "sega")          // M30 façon Sega : boutons A B C (rangée du bas) et X Y Z (rangée du haut), Start et Mode
        {
            XHint("A", Color.FromRgb(250, 204, 21), "Ouvrir");
            XHint("B", Color.FromRgb(239, 68, 68), "Retour");
            XHint("L  R", null, "◀ Plateforme ▶");
            XHint("Mode", null, "Rechercher");
            XHint("Start", null, "Menu");
            return;
        }
        if (style == "nintendo")          // 8BitDo en X-input : les lettres imprimées sont les mêmes que sur Xbox (A valide, B revient), mais placées comme sur Nintendo
        {
            XHint("A", Color.FromRgb(239, 68, 68), "Ouvrir");
            XHint("B", Color.FromRgb(250, 204, 21), "Retour");
            XHint("L  R", null, "◀ Plateforme ▶");
            XHint("R3", null, "PC / Rétro");
            XHint("Select", null, "Rechercher");
            XHint("L3", null, "Filtres");
            XHint("ZL+ZR", null, "Grille");
            return;
        }
        if (sony)
        {
            XHint("✕", Color.FromRgb(110, 150, 255), "Ouvrir");
            XHint("○", Color.FromRgb(255, 90, 90), "Retour");
            XHint("L1  R1", null, "◀ Plateforme ▶");
            XHint("R3", null, "PC / Rétro");
            XHint("Share", null, "Rechercher");
            XHint("L3", null, "Filtres");
            XHint("L2+R2", null, "Grille");
            return;
        }
        XHint("A", Color.FromRgb(16, 185, 70), "Ouvrir");
        XHint("B", Color.FromRgb(239, 68, 68), "Retour");
        XHint("LB  RB", null, "◀ Plateforme ▶");
        XHint("R3", null, "PC / Rétro");
        XHint("⧉", null, "Rechercher");
        XHint("L3", null, "Filtres");
        XHint("LT+RT", null, "Grille");
    }

    void XHint(string glyph, Color? color, string label)
    {
        FrameworkElement icon;
        if (color is Color c)
            icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                                Child = new TextBlock { Text = glyph, FontSize = 16, FontWeight = FontWeights.Black, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        else
            icon = new Border { MinWidth = 38, Height = 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(70, 76, 92)), BorderBrush = new SolidColorBrush(Color.FromRgb(150, 156, 175)), BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = glyph, FontSize = 13, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        if (hintRow == null) HintRow(null);
        hintRow.Children.Add(icon);
        hintRow.Children.Add(new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(215, 219, 232)), Margin = new Thickness(0, 0, 26, 0), VerticalAlignment = VerticalAlignment.Center });
#pragma warning restore CS0162
    }


    // ---------------------------------------------------------------- intro de démarrage
    Grid intro; bool introOn; Image loadedLogo;

    void BuildIntro(Grid root)
    {
        introOn = true;
        intro = new Grid { Background = new SolidColorBrush(Color.FromRgb(4, 5, 9)) };
        Panel.SetZIndex(intro, 100);
        var glow = new System.Windows.Shapes.Ellipse { Width = 900, Height = 900, Opacity = 0,
            Fill = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xB0, 124, 92, 255), 0), new(Color.FromArgb(0x40, 40, 160, 255), 0.5), new(Color.FromArgb(0, 0, 0, 0), 1) }) };
        intro.Children.Add(glow);
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var letters = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var tbs = new List<TextBlock>();
        foreach (var ch in "SANCTUARY")
        {
            var t = new TextBlock { Text = ch.ToString(), FontSize = 104, FontWeight = FontWeights.Black, Margin = new Thickness(5, 0, 5, 0), Opacity = 0,
                RenderTransform = new TranslateTransform(0, 40),
                Effect = new DropShadowEffect { Color = Color.FromRgb(124, 92, 255), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.9 } };
            tbs.Add(t); letters.Children.Add(t);
        }
        var bar = new Border { Height = 4, Width = 0, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 14), CornerRadius = new CornerRadius(2),
            Background = new LinearGradientBrush(Color.FromRgb(0, 220, 130), Color.FromRgb(124, 92, 255), 0) };
        var subT = new TextBlock { Text = "B I G   P I C T U R E", FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0,
            Foreground = new SolidColorBrush(Color.FromRgb(190, 196, 215)) };
        Image logoImg = null;
        try { logoImg = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/logo.png")), Width = 120, Height = 120, Margin = new Thickness(0, 0, 0, 18), Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center }; sp.Children.Add(logoImg); } catch { }
        loadedLogo = logoImg;
        sp.Children.Add(letters); sp.Children.Add(bar); sp.Children.Add(subT);
        intro.Children.Add(sp);
        intro.Visibility = Visibility.Collapsed;      // l'intro est le petit cadre de démarrage (StartCard)
        root.Children.Add(intro);

        Loaded += (_, _) =>
        {
            Dispatcher.BeginInvoke(new Action(() => { SkipIntro(); ShowEntry(); }), System.Windows.Threading.DispatcherPriority.Background);      // écran d'entrée : Jeux PC / Jeux émulés
            var sb = new Storyboard();
            void Anim(DependencyObject target, DependencyProperty prop, double from, double to, double beginMs, double durMs, bool ease = true)
            {
                var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(durMs)) { BeginTime = TimeSpan.FromMilliseconds(beginMs) };
                if (ease) a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                Storyboard.SetTarget(a, target);
                Storyboard.SetTargetProperty(a, new PropertyPath(prop));
                sb.Children.Add(a);
            }
            Anim(glow, OpacityProperty, 0, 1, 0, 450);
            if (loadedLogo != null) Anim(loadedLogo, OpacityProperty, 0, 1, 50, 300);
            Anim(glow, WidthProperty, 500, 1000, 0, 1300);
            Anim(glow, HeightProperty, 500, 1000, 0, 1300);
            for (int i = 0; i < tbs.Count; i++) Anim(tbs[i], OpacityProperty, 0, 1, 60 + i * 45, 250);
            Anim(bar, WidthProperty, 0, 760, 450, 350);
            Anim(subT, OpacityProperty, 0, 1, 700, 300);
            Anim(intro, OpacityProperty, 1, 0, 1150, 300, false);
            sb.Completed += (_, _) => SkipIntro();
            sb.Begin();
            for (int i = 0; i < tbs.Count; i++)
            {
                var tt = (TranslateTransform)tbs[i].RenderTransform;
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(250))
                { BeginTime = TimeSpan.FromMilliseconds(60 + i * 45), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            StartMusic();
        };
    }

    // ---------------------------------------------------------------- écran d'entrée : PC / Consoles rétro (deux grandes tuiles)
    readonly List<TextBlock> entryGo = new(); readonly TextBlock entryPads = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(215, 219, 232)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 48), IsHitTestVisible = false,
        Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1, Opacity = 0.9 } };
    static string LastGroupFile => System.IO.Path.Combine(Paths.Data, "bp_dernier_espace.txt");
    static string ReadLastGroup() { try { return System.IO.File.Exists(LastGroupFile) ? System.IO.File.ReadAllText(LastGroupFile).Trim() : ""; } catch { return ""; } }
    Grid entry; bool entryOn; int entrySel; readonly List<Border> entryTiles = new(); readonly List<TextBlock> entryCounts = new();

    bool CanEntry() => tabGroup.Contains("pc") && tabGroup.Contains("emu");

    readonly List<UIElement> entryDims = new();
    static Brush TileLines(Color c, double opacity, double size, bool diagonal)
    {
        var g = new GeometryGroup();
        if (diagonal) { g.Children.Add(new LineGeometry(new Point(0, size), new Point(size, 0))); g.Children.Add(new LineGeometry(new Point(-size / 2, size / 2), new Point(size / 2, -size / 2))); g.Children.Add(new LineGeometry(new Point(size / 2, size * 1.5), new Point(size * 1.5, size / 2))); }
        else g.Children.Add(new LineGeometry(new Point(0, size - 1), new Point(size, size - 1)));
        var br = new DrawingBrush { Drawing = new GeometryDrawing(null, new Pen(new SolidColorBrush(c), diagonal ? 2 : 1), g), TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, size, size), ViewboxUnits = BrushMappingMode.Absolute, Opacity = opacity };
        return br;
    }

    void BuildEntry(Grid root)
    {
        entry = new Grid { Background = new SolidColorBrush(Color.FromRgb(4, 5, 10)), Visibility = Visibility.Collapsed, ClipToBounds = true };
        Panel.SetZIndex(entry, 90);

        // ----- moitié PC : bleu nuit et turquoise, rayures de fibre de carbone, halo néon
        var pcPanel = new Grid { Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(3, 12, 28), 0), new(Color.FromRgb(0, 70, 105), 0.55), new(Color.FromRgb(0, 190, 150), 1) }, 55) };
        pcPanel.Children.Add(new Rectangle { Fill = TileLines(Colors.White, 0.07, 26, true), IsHitTestVisible = false });
        pcPanel.Children.Add(new Ellipse { Width = 900, Height = 900, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-380, 0, 0, -480), IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(0x70, 0, 255, 200), Color.FromArgb(0, 0, 255, 200)) });
        var pcDeco = new Canvas { IsHitTestVisible = false }; pcPanel.Children.Add(pcDeco);
        var pcDim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
        pcPanel.Children.Add(pcDim); entryDims.Add(pcDim);

        // ----- moitié RÉTRO : violet / rose synthwave, soleil, grille en perspective, lignes de balayage
        var retroPanel = new Grid { Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(14, 4, 40), 0), new(Color.FromRgb(90, 15, 120), 0.6), new(Color.FromRgb(255, 60, 120), 1) }, 120) };
        var sun = new Ellipse { Width = 340, Height = 340, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Color.FromRgb(255, 225, 90), Color.FromRgb(255, 50, 130), 90) };
        var floor = new Rectangle { Fill = new SolidColorBrush(Color.FromRgb(10, 3, 28)), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        var grid = new Canvas { IsHitTestVisible = false };
        retroPanel.Children.Add(sun); retroPanel.Children.Add(floor); retroPanel.Children.Add(grid);
        var retroDeco = new Canvas { IsHitTestVisible = false }; retroPanel.Children.Add(retroDeco);
        retroPanel.Children.Add(new Rectangle { Fill = TileLines(Colors.Black, 0.35, 4, false), IsHitTestVisible = false });
        var retroDim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
        retroPanel.Children.Add(retroDim); entryDims.Add(retroDim);

        // ----- trait néon en diagonale entre les deux moitiés
        var neonLine = new System.Windows.Shapes.Line { StrokeThickness = 6, IsHitTestVisible = false,
            Stroke = new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(0, 255, 210), 0), new(Color.FromRgb(255, 70, 190), 1) }, 90),
            Effect = new DropShadowEffect { Color = Color.FromRgb(180, 120, 255), BlurRadius = 28, ShadowDepth = 0, Opacity = 1 } };

        var help = new TextBlock { Text = "◄ ►  choisir      A  valider      B  quitter", FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(200, 205, 225)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 38), IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1, Opacity = 0.9 } };

        help.Visibility = Visibility.Collapsed;          // plus de rappel des boutons en bas
        var pcTile = MakeEntryTile(0, "🖥", "PC", "STEAM · EPIC · GOG · XBOX…", Color.FromRgb(0, 255, 200),
            new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(0, 255, 200), 0), new(Color.FromRgb(40, 140, 255), 0.5), new(Color.FromRgb(170, 80, 255), 1) }, 0), new FontFamily("Bahnschrift"));          // bandeau « RGB » façon clavier gamer
        var retroTile = MakeEntryTile(1, "🕹", "RETRO", "SNES · N64 · PS2 · WII · SEGA…", Color.FromRgb(255, 90, 200),
            new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(255, 225, 60), 0), new(Color.FromRgb(255, 140, 40), 0.33), new(Color.FromRgb(255, 50, 130), 0.66), new(Color.FromRgb(150, 60, 255), 1) }, 0), new FontFamily("Consolas"));          // bandes de couleurs des années 80
        pcTile.HorizontalAlignment = HorizontalAlignment.Left; retroTile.HorizontalAlignment = HorizontalAlignment.Left;
        pcPanel.MouseLeftButtonUp += (_, _) => EntryChoose(0); pcPanel.MouseEnter += (_, _) => { entrySel = 0; RefreshEntry(); };
        retroPanel.MouseLeftButtonUp += (_, _) => EntryChoose(1); retroPanel.MouseEnter += (_, _) => { entrySel = 1; RefreshEntry(); };
        pcPanel.Cursor = Cursors.Hand; retroPanel.Cursor = Cursors.Hand;

        entry.Children.Add(retroPanel); entry.Children.Add(pcPanel); entry.Children.Add(neonLine);
        entry.Children.Add(pcTile); entry.Children.Add(retroTile); entry.Children.Add(help);
        entry.SizeChanged += (_, _) => LayoutEntry(pcPanel, retroPanel, neonLine, pcTile, retroTile, sun, floor, grid, pcDeco, retroDeco);
        root.Children.Add(entry);
        ShowEntry();      // visible dès la création de la fenêtre : la bibliothèque n'apparaît jamais avant les tuiles
    }

    /// <summary>Découpe écran en deux moitiés séparées par une diagonale (haut à droite, bas à gauche) et place les décors.</summary>
    void LayoutEntry(Grid pcPanel, Grid retroPanel, System.Windows.Shapes.Line neon, Border pcTile, Border retroTile, Ellipse sun, Rectangle floor, Canvas grid, Canvas pcDeco, Canvas retroDeco)
    {
        double W = entry.ActualWidth, H = entry.ActualHeight; if (W < 200 || H < 200) return;
        double xt = W * 0.57, xb = W * 0.43;          // abscisse de la diagonale en haut / en bas
        PathGeometry Poly(params Point[] pts) { var f = new PathFigure { StartPoint = pts[0], IsClosed = true }; for (int i = 1; i < pts.Length; i++) f.Segments.Add(new LineSegment(pts[i], true)); return new PathGeometry(new[] { f }); }
        pcPanel.Clip = Poly(new Point(0, 0), new Point(xt, 0), new Point(xb, H), new Point(0, H));
        retroPanel.Clip = Poly(new Point(xt, 0), new Point(W, 0), new Point(W, H), new Point(xb, H));
        neon.X1 = xt; neon.Y1 = 0; neon.X2 = xb; neon.Y2 = H;
        pcTile.Margin = new Thickness(W * 0.26 - pcTile.Width / 2, 0, 0, 0); retroTile.Margin = new Thickness(W * 0.74 - retroTile.Width / 2, 0, 0, 0);
        // décor rétro : soleil à l'horizon, sol sombre et grille en perspective
        double hz = H * 0.60, cx = W * 0.74;
        sun.Margin = new Thickness(cx - sun.Width / 2, hz - sun.Height * 0.72, 0, 0);
        floor.Height = H - hz;
        grid.Children.Clear();
        var neonGrid = new SolidColorBrush(Color.FromArgb(0xCC, 255, 70, 200));
        for (int i = -12; i <= 12; i++) grid.Children.Add(new System.Windows.Shapes.Line { X1 = cx + i * 24, Y1 = hz, X2 = cx + i * 190, Y2 = H, Stroke = neonGrid, StrokeThickness = 1.4 });
        for (int k = 1; k <= 9; k++) { double y = hz + (H - hz) * Math.Pow(k / 9.0, 2.0); grid.Children.Add(new System.Windows.Shapes.Line { X1 = 0, Y1 = y, X2 = W, Y2 = y, Stroke = neonGrid, StrokeThickness = 1.4 }); }
        grid.Children.Add(new System.Windows.Shapes.Line { X1 = 0, Y1 = hz, X2 = W, Y2 = hz, Stroke = new SolidColorBrush(Color.FromRgb(255, 140, 230)), StrokeThickness = 2.5 });
        BuildPcDeco(pcDeco, W, H, xt, xb); BuildRetroDeco(retroDeco, W, H, xt, xb);
    }

    static Color Hsv(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360; double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c; double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    /// <summary>Décor PC gaming : faisceaux lumineux, grand écran de jeu, clavier mécanique rétro-éclairé en dégradé RGB.</summary>
    static void BuildPcDeco(Canvas c, double W, double H, double xt, double xb)
    {
        c.Children.Clear(); c.Width = W; c.Height = H;
        for (int i = 0; i < 4; i++)          // faisceaux de lumière
        {
            double x0 = W * (0.04 + i * 0.13);
            var beam = new System.Windows.Shapes.Polygon { Fill = new LinearGradientBrush(Color.FromArgb(0x30, 120, 255, 255), Color.FromArgb(0, 120, 255, 255), 90), IsHitTestVisible = false,
                Points = new PointCollection { new Point(x0, 0), new Point(x0 + W * 0.05, 0), new Point(x0 - W * 0.12 + W * 0.05, H * 0.8), new Point(x0 - W * 0.12, H * 0.8) } };
            c.Children.Add(beam);
        }
        // écran
        double mw = W * 0.34, mh = H * 0.46, mx = W * 0.26 - mw / 2, my = H * 0.17;
        var mon = new Border { Width = mw, Height = mh, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(4), BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0, 255, 215)),
            Background = new LinearGradientBrush(Color.FromArgb(0x38, 0, 220, 255), Color.FromArgb(0x10, 120, 80, 255), 60), Effect = new DropShadowEffect { Color = Color.FromRgb(0, 255, 210), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.7 } };
        Canvas.SetLeft(mon, mx); Canvas.SetTop(mon, my); c.Children.Add(mon);
        var neck = new Border { Width = mw * 0.05, Height = H * 0.07, Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 255, 215)) }; Canvas.SetLeft(neck, W * 0.26 - neck.Width / 2); Canvas.SetTop(neck, my + mh); c.Children.Add(neck);
        var foot = new Border { Width = mw * 0.32, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 255, 215)) }; Canvas.SetLeft(foot, W * 0.26 - foot.Width / 2); Canvas.SetTop(foot, my + mh + H * 0.07); c.Children.Add(foot);
        // clavier rétro-éclairé : une teinte par colonne
        int cols = 15, rows = 4; double kw = W * 0.44 / cols, kh = H * 0.036, gap = 5, ky = H * 0.80, kx0 = W * 0.03;
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < cols; k++)
            {
                if (r == 3 && (k < 3 || k > 11)) continue;
                var col = Hsv(170 + k * 14 + r * 6, 0.85, 1.0);
                bool space = r == 3 && k == 3; double w = space ? kw * 8.6 : kw - gap; if (r == 3 && k > 3 && k <= 11) continue;
                var key = new Border { Width = Math.Max(6, w), Height = kh, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x60, col.R, col.G, col.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, col.R, col.G, col.B)), BorderThickness = new Thickness(1.2),
                    Effect = new DropShadowEffect { Color = col, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.7 } };
                Canvas.SetLeft(key, kx0 + k * kw + (r % 2) * kw * 0.25 * (r == 3 ? 0 : 1)); Canvas.SetTop(key, ky + r * (kh + gap)); c.Children.Add(key);
            }
    }

    /// <summary>Décor rétro gaming : manette à croix directionnelle, pixels qui flottent, bords d'écran de télé à tube.</summary>
    static void BuildRetroDeco(Canvas c, double W, double H, double xt, double xb)
    {
        c.Children.Clear(); c.Width = W; c.Height = H;
        var rnd = new Random(7); Color[] pal = { Color.FromRgb(255, 225, 60), Color.FromRgb(255, 120, 40), Color.FromRgb(255, 60, 140), Color.FromRgb(160, 80, 255), Color.FromRgb(0, 230, 255) };
        for (int i = 0; i < 38; i++)          // pixels qui flottent
        {
            double sz = 8 + rnd.Next(3) * 6; var col = pal[rnd.Next(pal.Length)];
            var px = new Border { Width = sz, Height = sz, Background = new SolidColorBrush(Color.FromArgb((byte)(0x50 + rnd.Next(0x50)), col.R, col.G, col.B)), Effect = new DropShadowEffect { Color = col, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.7 } };
            Canvas.SetLeft(px, W * 0.46 + rnd.NextDouble() * W * 0.54); Canvas.SetTop(px, rnd.NextDouble() * H * 0.55); c.Children.Add(px);
        }
        // manette : corps, croix, deux boutons, start / select
        double gw = W * 0.34, gh = gw * 0.46, gx = W * 0.74 - gw / 2, gy = H * 0.19;
        var edge = new SolidColorBrush(Color.FromArgb(0xA0, 255, 130, 230)); var fillB = new SolidColorBrush(Color.FromArgb(0x26, 255, 90, 200));
        var body = new Border { Width = gw, Height = gh, CornerRadius = new CornerRadius(gh * 0.22), BorderThickness = new Thickness(4), BorderBrush = edge, Background = fillB, Effect = new DropShadowEffect { Color = Color.FromRgb(255, 70, 190), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.8 } };
        Canvas.SetLeft(body, gx); Canvas.SetTop(body, gy); c.Children.Add(body);
        double dx = gx + gw * 0.2, dy = gy + gh * 0.5, ar = gh * 0.2;
        var h1 = new Border { Width = ar * 2.6, Height = ar * 0.9, Background = edge, CornerRadius = new CornerRadius(3) }; Canvas.SetLeft(h1, dx - ar * 1.3); Canvas.SetTop(h1, dy - ar * 0.45); c.Children.Add(h1);
        var v1 = new Border { Width = ar * 0.9, Height = ar * 2.6, Background = edge, CornerRadius = new CornerRadius(3) }; Canvas.SetLeft(v1, dx - ar * 0.45); Canvas.SetTop(v1, dy - ar * 1.3); c.Children.Add(v1);
        double bx = gx + gw * 0.76, br = gh * 0.14;
        foreach (var (ox, oy, col) in new[] { (-br * 1.3, br * 0.8, Color.FromRgb(255, 225, 60)), (br * 1.3, -br * 0.8, Color.FromRgb(255, 60, 140)) })
        {
            var btn = new System.Windows.Shapes.Ellipse { Width = br * 2, Height = br * 2, Fill = new SolidColorBrush(Color.FromArgb(0x70, col.R, col.G, col.B)), Stroke = new SolidColorBrush(Color.FromArgb(0xD0, col.R, col.G, col.B)), StrokeThickness = 3 };
            Canvas.SetLeft(btn, bx + ox - br); Canvas.SetTop(btn, dy + oy - br); c.Children.Add(btn);
        }
        for (int i = 0; i < 2; i++) { var pill = new Border { Width = gw * 0.1, Height = 8, CornerRadius = new CornerRadius(4), Background = edge }; Canvas.SetLeft(pill, gx + gw * (0.40 + i * 0.13)); Canvas.SetTop(pill, dy + gh * 0.12); c.Children.Add(pill); }
    }

    Border MakeEntryTile(int idx, string icon, string name, string sub, Color glow, Brush bar, FontFamily font)
    {
        var cnt = new TextBlock { FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0), FontFamily = new FontFamily("Consolas, Bahnschrift") };
        entryCounts.Add(cnt);
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = icon, FontSize = 120, HorizontalAlignment = HorizontalAlignment.Center, Effect = new DropShadowEffect { Color = glow, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.9 } });
        sp.Children.Add(new TextBlock { Text = name, FontSize = 84, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, FontStyle = FontStyles.Italic, FontFamily = font, Margin = new Thickness(0, -6, 0, 0),
            Effect = new DropShadowEffect { Color = glow, BlurRadius = 26, ShadowDepth = 0, Opacity = 1 } });
        sp.Children.Add(new TextBlock { Text = "G A M I N G", FontSize = 34, FontWeight = FontWeights.Black, FontFamily = font, Foreground = new SolidColorBrush(glow), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 0),
            Effect = new DropShadowEffect { Color = glow, BlurRadius = 18, ShadowDepth = 0, Opacity = 1 } });
        var go = new TextBlock { Text = "A   ENTRER", FontSize = 20, FontWeight = FontWeights.Black, FontFamily = font, Foreground = new SolidColorBrush(glow), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0), Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect { Color = glow, BlurRadius = 16, ShadowDepth = 0, Opacity = 1 } };
        entryGo.Add(go);
        sp.Children.Add(new Border { Height = 6, Width = 300, CornerRadius = new CornerRadius(3), Background = bar, Margin = new Thickness(0, 10, 0, 6), HorizontalAlignment = HorizontalAlignment.Center, Effect = new DropShadowEffect { Color = glow, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.9 } });
        // (plus de liste de plateformes ni de nombre de jeux sous le titre)
        var t = new Border { Width = 560, Height = 440, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1), Tag = glow, Child = sp, IsHitTestVisible = false };
        entryTiles.Add(t);
        return t;
    }

    void RefreshEntry()
    {
        for (int i = 0; i < entryTiles.Count; i++)
        {
            bool on = entrySel == i;
            var st = (ScaleTransform)entryTiles[i].RenderTransform;
            st.ScaleX = st.ScaleY = on ? 1.1 : 0.9;
            entryTiles[i].Opacity = on ? 1 : 0.45;
            if (i < entryGo.Count) entryGo[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (i < entryDims.Count) entryDims[i].Visibility = on ? Visibility.Collapsed : Visibility.Visible;          // la moitié non choisie est assombrie
        }
    }

    void ShowEntry()
    {
        if (!CanEntry() || entryOn) return;
        try
        {
            int nPc = LibGames().Count, nEmu = EmuGames().Count;
            entryCounts[0].Text = nPc + (nPc > 1 ? " jeux" : " jeu");
            entryCounts[1].Text = nEmu + (nEmu > 1 ? " jeux" : " jeu");
        }
        catch { }
        if (musicOpen) CloseMusicList();
        var lastG = ReadLastGroup(); entrySel = lastG == "emu" ? 1 : lastG == "pc" ? 0 : bgGroup == "emu" ? 1 : 0; RefreshEntry();          // l'espace choisi la dernière fois est présélectionné
        entry.Visibility = Visibility.Visible; entryOn = true;
    }

    void EntryChoose(int i)
    {
        if (!entryOn) return;
        entryOn = false; entry.Visibility = Visibility.Collapsed; BigSound.Move();
        try { System.IO.File.WriteAllText(LastGroupFile, i == 0 ? "pc" : "emu"); } catch { }
        SetGroup(i == 0 ? "pc" : "emu");
        Focus();
    }

    void EntryMove(int dx, int dy)
    {
        int s = entrySel;
        if (dx != 0) s = Math.Clamp(s + dx, 0, 1);
        if (s != entrySel) { entrySel = s; BigSound.Move(); RefreshEntry(); }
    }

    void EntryKey(Key k)
    {
        switch (k)
        {
            case Key.Left: EntryMove(-1, 0); break;
            case Key.Right: EntryMove(1, 0); break;
            case Key.Up: EntryMove(0, -1); break;
            case Key.Down: EntryMove(0, 1); break;
            case Key.Enter: case Key.Space: EntryChoose(entrySel); break;
            case Key.Escape: Close(); break;
        }
    }

    void EntryPad(ushort pressed)
    {
        if ((pressed & 0x4) != 0 || (pressed & 0x100) != 0 || (pressed & 0x400) != 0) EntryMove(-1, 0);
        if ((pressed & 0x8) != 0 || (pressed & 0x200) != 0 || (pressed & 0x800) != 0) EntryMove(1, 0);
        if ((pressed & 0x1) != 0) EntryMove(0, -1);
        if ((pressed & 0x2) != 0) EntryMove(0, 1);
        if ((pressed & 0x1000) != 0) EntryChoose(entrySel);
        if ((pressed & 0x2000) != 0) Close();
    }

    // ---------------------------------------------------------------- musique
    List<string> playlist = new(); int track;
    Border filterChip, filterPop; TextBlock filterChipText; StackPanel filterRowsPanel; bool filterOn; int fRow; string fGenre = "", fStore = "", fDecade = ""; int fSort; List<string> fGenres = new(), fStores = new(), fDecades = new(); List<TextBlock> fValueTexts = new(); Dictionary<int, List<string>> storeOf;
    Border searchChip, searchPop; TextBlock searchChipText, searchQueryText; string searchQ = ""; bool searchOn; int kbR, kbC; readonly List<List<Border>> kbCells = new();
    Border musicChip, musicPop; StackPanel musicRows; bool musicOpen; int musicCur;

    bool musicStarted;
    void UpdateSoundFlag() => BigSound.MusicPlaying = musicStarted && !musicPaused && !muted;

    void EnsureMusic()
    {
        if (music != null) return;
        music = new MediaPlayer { Volume = 0.65, IsMuted = muted };
        music.MediaEnded += (_, _) => { track = (track + 1) % playlist.Count; PlayTrack(); };
        music.MediaFailed += (_, _) => { if (playlist.Count > 1) { track = (track + 1) % playlist.Count; PlayTrack(); } };
    }

    /// <summary>Charge la playlist mais ne lance PAS la musique : elle démarre avec Y sur la pastille, ou en choisissant une musique dans la liste.</summary>
    void StartMusic()
    {
        playlist = new(); return;          // plus de musique dans le logiciel
        try
        {
            playlist = (main.Cfg.BigMusic ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Where(System.IO.File.Exists).ToList();
            if (playlist.Count == 0) return;
            track = 0; musicStarted = false;
            musicBtnText.Text = $"🎵  {playlist.Count} musique{(playlist.Count > 1 ? "s" : "")}  —  ▲ puis Y pour lancer";
        }
        catch { }
    }

    System.Media.SoundPlayer jingle;


    void PlayTrack()
    {
        if (playlist.Count == 0) return;
        EnsureMusic(); musicStarted = true;
        music.Open(new Uri(playlist[track]));
        music.Play();
        musicPaused = false; UpdateSoundFlag();
        musicBtnText.Text = $"🎵  {track + 1}/{playlist.Count}  " + System.IO.Path.GetFileNameWithoutExtension(playlist[track]);
        if (musicOpen) RefreshMusicList();
    }

    // ----- playlist : liste en haut à gauche, changement de musique à la manette (zone 3)
    void PlayIndex(int i)
    {
        if (playlist.Count == 0) return;
        track = ((i % playlist.Count) + playlist.Count) % playlist.Count;
        PlayTrack();
    }

    void ToggleMusicList()
    {
        if (playlist.Count == 0) return;
        musicOpen = !musicOpen;
        if (musicOpen) { musicCur = track; RefreshMusicList(); }
        musicPop.Visibility = musicOpen ? Visibility.Visible : Visibility.Collapsed;
        BigSound.Move();
    }

    // ----- recherche : clavier à l'écran pour la manette, saisie normale au clavier
    static readonly string[][] KbRows =
    {
        new[] { "A", "B", "C", "D", "E", "F", "G", "H", "I" },
        new[] { "J", "K", "L", "M", "N", "O", "P", "Q", "R" },
        new[] { "S", "T", "U", "V", "W", "X", "Y", "Z", "'" },
        new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
        new[] { "ESPACE", "⌫", "EFFACER", "OK" },
    };

    // ----- filtres : genre, boutique, année, tri (se combinent avec l'onglet et la recherche)
    static readonly string[] SortNames = { "Par défaut", "A → Z", "Sortie : récents d'abord", "Mieux notés", "Récemment joués" };

    /// <summary>Une ligne de filtre supplémentaire (les mêmes critères que le panneau de filtres de la bibliothèque) : un seul choix à la fois, on le change avec ◀ ▶.</summary>
    class BpRow
    {
        public string Name; public Func<Game, IEnumerable<string>> Vals; public List<(string V, string L)> Opts; public string Cur = "";
        public string LabelOf(string v) => v.Length == 0 ? "Tous" : Opts.FirstOrDefault(o => o.V == v).L ?? v;
    }
    List<BpRow> bpRows;
    Func<Game, int?> bpTime;
    int SortRow => 4 + bpRows.Count;
    int ResetRow => 5 + bpRows.Count;
    Grid fRootGrid;

    static IEnumerable<string> BpNames(string s) => (s ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 1).Distinct();

    List<BpRow> MakeBpRows()
    {
        (string, string)[] modes = { ("2", "Solo"), ("4", "Multijoueur"), ("8", "Coopération"), ("16", "Écran partagé"), ("32", "Massivement multijoueur"), ("64", "Battle royale"), ("none", "Non renseigné") };
        return new List<BpRow>
        {
            new BpRow { Name = "Modes de jeu", Opts = modes.ToList(), Vals = g => g.ModesBits == 0 ? new[] { "none" } : modes.Take(6).Where(m => (g.ModesBits & int.Parse(m.Item1)) != 0).Select(m => m.Item1) },
            new BpRow { Name = "Joueurs", Opts = new List<(string, string)> { ("1", "1 joueur"), ("2", "2 joueurs"), ("4", "3 à 4 joueurs"), ("8", "Plus de 4 joueurs"), ("0", "Non renseigné") }, Vals = g => new[] { FilterSpec.BucketOf(g).ToString() } },
            new BpRow { Name = "À plusieurs", Opts = new List<(string, string)> { ("2", "Jouable à 2"), ("3", "Jouable à 3"), ("4", "Jouable à 4") },
                Vals = g => { var l = new List<string>(); if (g.PlayersMax >= 2) l.Add("2"); if (g.PlayersMax >= 3) l.Add("3"); if (g.PlayersMax >= 4) l.Add("4"); return l; } },
            new BpRow { Name = "Temps de jeu", Opts = new List<(string, string)> { ("0", "Jamais joué"), ("1", "Moins d'1 h"), ("2", "1 à 10 h"), ("3", "10 à 50 h"), ("4", "Plus de 50 h") }, Vals = g => bpTime(g) is int b ? new[] { b.ToString() } : new string[0] },
            new BpRow { Name = "Note IGDB", Opts = new List<(string, string)> { ("90", "90 et plus"), ("80", "80 à 89"), ("70", "70 à 79"), ("60", "60 à 69"), ("50", "50 à 59"), ("0", "Moins de 50"), ("none", "Sans note") },
                Vals = g => { int sc = (int)Math.Round(g.Rating.GetValueOrDefault() * 20); return new[] { sc <= 0 ? "none" : sc >= 90 ? "90" : sc >= 80 ? "80" : sc >= 70 ? "70" : sc >= 60 ? "60" : sc >= 50 ? "50" : "0" }; } },
            new BpRow { Name = "Développeur", Opts = new List<(string, string)>(), Vals = g => BpNames(g.Developers) },
            new BpRow { Name = "Éditeur", Opts = new List<(string, string)>(), Vals = g => BpNames(g.Publishers) },
            new BpRow { Name = "Ajouté", Opts = new List<(string, string)> { ("7", "Cette semaine"), ("30", "Ce mois-ci"), ("365", "Cette année") }, Vals = g =>
                {
                    if (g.Added <= 0) return new string[0];
                    double d = (Fr.Now - g.Added) / 86400.0; var l = new List<string>();
                    if (d <= 7) l.Add("7"); if (d <= 30) l.Add("30"); if (d <= 365) l.Add("365");
                    return l;
                } },
        };
    }

    int FilterCount() => (fGenre.Length > 0 ? 1 : 0) + (fStore.Length > 0 ? 1 : 0) + (fDecade.Length > 0 ? 1 : 0) + (fSort > 0 ? 1 : 0) + (bpRows == null ? 0 : bpRows.Count(r => r.Cur.Length > 0));

    static string DecadeOf(Game g) => g.Released != null && g.Released.Length >= 4 && int.TryParse(g.Released.Substring(0, 4), out var y) && y > 1950 ? (y / 10 * 10) + "s" : null;

    List<string> StoresOfGame(Game g)
    {
        if (storeOf == null)
        {
            storeOf = new();
            foreach (var c in main.CollectionsData.Collections.Where(c => PcStores.Contains(c.Name.Trim(), StringComparer.OrdinalIgnoreCase)))
                foreach (var x in c.Games) { if (!storeOf.TryGetValue(x.Id, out var l)) storeOf[x.Id] = l = new(); l.Add(c.Name.Trim()); }
        }
        return storeOf.TryGetValue(g.Id, out var r) ? r : new List<string>();
    }

    List<Game> ApplyFilters(List<Game> l)
    {
        if (FilterCount() == 0) return l;
        IEnumerable<Game> q = l;
        if (fGenre.Length > 0) q = q.Where(g => g.Genres.Any(x => string.Equals(x, fGenre, StringComparison.OrdinalIgnoreCase)));
        if (fStore.Length > 0) q = q.Where(g => StoresOfGame(g).Contains(fStore, StringComparer.OrdinalIgnoreCase));
        if (fDecade.Length > 0) q = q.Where(g => DecadeOf(g) == fDecade);
        if (bpRows != null) foreach (var br in bpRows.Where(r => r.Cur.Length > 0)) { var cur = br.Cur; var vf = br.Vals; q = q.Where(g => vf(g).Contains(cur)); }
        var lp = main.Cfg.LastPlayed ?? new();
        q = fSort switch
        {
            1 => q.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => q.OrderByDescending(g => g.Released ?? ""),
            3 => q.OrderByDescending(g => g.Rating ?? 0),
            4 => q.OrderByDescending(g => lp.TryGetValue(g.Id.ToString(), out var t) ? t : 0),
            _ => q,
        };
        return q.ToList();
    }

    void BuildFilterPop(Grid root)
    {
        filterRowsPanel = new StackPanel();
        filterRowsPanel.Children.Add(new TextBlock { Text = "⚙  Filtres", FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(6, 0, 6, 12) });
        bpRows ??= MakeBpRows(); bpTime = g => main.TimeBucketOf(g); fRootGrid = root;
        var names = new List<string> { "Affichage", "Genre", "Boutique", "Année" }; names.AddRange(bpRows.Select(r => r.Name)); names.Add("Trier par"); names.Add("Réinitialiser");
        for (int i = 0; i < names.Count; i++)
        {
            int ri = i;
            var val = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var dock = new DockPanel();
            var nm = new TextBlock { Text = names[i], FontSize = 20, Foreground = new SolidColorBrush(Color.FromRgb(190, 196, 215)), Width = 190, VerticalAlignment = VerticalAlignment.Center };
            dock.Children.Add(nm); dock.Children.Add(val);
            var row = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 2, 0, 2), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255)), Child = dock, Tag = val };
            row.MouseLeftButtonUp += (_, e) => { fRow = ri; FilterChange(e.GetPosition(row).X < row.ActualWidth / 2 ? -1 : 1); };
            filterRowsPanel.Children.Add(row);
        }
        filterRowsPanel.Children.Add(new TextBlock { Text = "▲▼ choisir    ◀ ▶ changer    A : réinitialiser    B / L3 : fermer", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });
        filterPop = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 100, 40, 30), CornerRadius = new CornerRadius(18), Padding = new Thickness(22, 18, 22, 16),
            Width = 600, Background = new SolidColorBrush(Color.FromArgb(0xF0, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), BorderThickness = new Thickness(1), Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = filterRowsPanel } };
        Panel.SetZIndex(filterPop, 70);
        root.Children.Add(filterPop);
    }

    void RefreshFilterUi()
    {
        for (int i = 0; i < 6 + bpRows.Count; i++)
        {
            var row = (Border)filterRowsPanel.Children[i + 1];
            row.BorderBrush = i == fRow && filterOn ? Brushes.White : Brushes.Transparent;
            if (i == fRow && filterOn) row.BringIntoView();
            var val = (TextBlock)row.Tag;
            val.Text = i switch
            {
                0 => "◀  " + (ViewTabs().Contains(tab) ? tabs[tab].Name : "—") + "  ▶",
                1 => "◀  " + (fGenre.Length > 0 ? fGenre : "Tous") + "  ▶",
                2 => "◀  " + (fStore.Length > 0 ? fStore : "Toutes") + "  ▶",
                3 => "◀  " + (fDecade.Length > 0 ? fDecade : "Toutes") + "  ▶",
                _ when i >= 4 && i < SortRow => "◀  " + bpRows[i - 4].LabelOf(bpRows[i - 4].Cur) + "  ▶",
                _ when i == SortRow => "◀  " + SortNames[fSort] + "  ▶",
                _ => "↺",
            };
        }
        int n = FilterCount();
        filterChipText.Text = n > 0 ? $"⚙  Filtres ({n})" : "⚙  Filtres";
    }

    void ToggleFilter()
    {
        if (filterOn) { CloseFilter(); return; }
        CloseMusicList(); if (searchOn) CloseSearch();
        var pool = LibGames();
        storeOf = null;
        fGenres = pool.SelectMany(g => g.Genres).Where(x => !string.IsNullOrWhiteSpace(x)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Select(x => x.Key).ToList();
        fStores = PcStores.Where(s => pool.Any(g => StoresOfGame(g).Contains(s, StringComparer.OrdinalIgnoreCase))).ToList();
        fDecades = pool.Select(DecadeOf).Where(x => x != null).Distinct().OrderByDescending(x => x).ToList();
        foreach (var br in bpRows.Where(r => r.Name is "Développeur" or "Éditeur"))          // les studios les plus présents dans la bibliothèque
            br.Opts = pool.SelectMany(g => br.Vals(g)).GroupBy(x => x).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Take(60).Select(x => (x.Key, x.Key)).ToList();
        main.EnsureTimeBuckets();
        filterPop.MaxHeight = Math.Max(400, fRootGrid.ActualHeight - 130);
        filterOn = true; fRow = 0;
        filterPop.Visibility = Visibility.Visible;
        BigSound.Move();
        RefreshFilterUi();
    }

    void CloseFilter() { filterOn = false; filterPop.Visibility = Visibility.Collapsed; RefreshFilterUi(); BigSound.Move(); }

    static string Cycle(List<string> opts, string cur, int d)
    {
        var all = new List<string> { "" }; all.AddRange(opts);
        int i = all.FindIndex(x => string.Equals(x, cur, StringComparison.OrdinalIgnoreCase)); if (i < 0) i = 0;
        return all[((i + d) % all.Count + all.Count) % all.Count];
    }

    void FilterChange(int d)
    {
        if (fRow == 0)          // Affichage : Tous / Récents / Installés / Non installés
        {
            var vs = ViewTabs();
            if (vs.Count > 0)
            {
                int cur = vs.IndexOf(tab);
                SelectTab(vs[cur < 0 ? (d > 0 ? 0 : vs.Count - 1) : ((cur + d) % vs.Count + vs.Count) % vs.Count], true, true);
            }
            BigSound.Move(); RefreshFilterUi(); return;
        }
        if (fRow >= 4 && fRow < SortRow) { var br = bpRows[fRow - 4]; br.Cur = Cycle(br.Opts.Select(o => o.V).ToList(), br.Cur, d); }
        else switch (fRow)
        {
            case 1: fGenre = Cycle(fGenres, fGenre, d); break;
            case 2: fStore = Cycle(fStores, fStore, d); break;
            case 3: fDecade = Cycle(fDecades, fDecade, d); break;
            default:
                if (fRow == SortRow) fSort = ((fSort + d) % SortNames.Length + SortNames.Length) % SortNames.Length;
                else { fGenre = fStore = fDecade = ""; fSort = 0; foreach (var r in bpRows) r.Cur = ""; }
                break;
        }
        BigSound.Move();
        RefreshFilterUi();
        SelectTab(tab, true);
        if (fRow >= 4 && fRow < SortRow && bpRows[fRow - 4].Name == "À plusieurs" && bpRows[fRow - 4].Cur.Length > 0) _ = FillPlayersAsync();
    }

    int fillGen;

    /// <summary>Filtre « À plusieurs » : cherche (une fois, à la demande) le nombre de joueurs des jeux d'émulation qui ne l'ont pas encore, puis rafraîchit la liste.</summary>
    async Task FillPlayersAsync()
    {
        int my = ++fillGen;
        try
        {
            var games = tabs[tab].Items().Where(g => g.PlayersMax == 0 && !g.PlayersChecked).ToList();
            int done = 0;
            foreach (var g in games)
            {
                if (my != fillGen) return;
                string ck = null, rom = null;
                try { ck = main.EmuConsoleOf(g); rom = main.EmuEntryOf(g)?.Path; } catch { }
                if (ck == null) continue;          // jeux de la bibliothèque : déjà renseignés en tâche de fond
                try
                {
                    if (!ApplyCachedEmuInfo(g) && main.Igdb.HasIgdb)
                    {
                        var r = await main.Igdb.InfoByNameAsync(g.Name);
                        var it = new EmuInfoCache.Item { Found = r != null };
                        if (r != null)
                        {
                            var v = r.Value; it.Released = v.Released; it.Genres = v.Genres; it.Rating = v.Rating; it.Bits = v.Bits; it.Max = v.Max;
                            if (string.IsNullOrEmpty(g.Released) && v.Released != null) g.Released = v.Released;
                            if ((g.Genres == null || g.Genres.Count == 0) && v.Genres.Count > 0) g.Genres = v.Genres;
                            if (v.Bits != 0) g.ModesBits = v.Bits;
                            if (v.Max > 0) g.PlayersMax = v.Max;
                        }
                        EmuInfoCache.Set(g.Name, it);
                    }
                    if (g.PlayersMax == 0) { int n = await PlayersLookup.MaxAsync(g.Name, ck, rom); if (n > 0) g.PlayersMax = n; }
                }
                catch { }
                g.PlayersChecked = true;
                if (++done % 8 == 0 && my == fillGen) SelectTab(tab, true);
                await Task.Delay(150);
            }
            if (my == fillGen && done > 0) SelectTab(tab, true);
        }
        catch { }
    }

    static readonly HashSet<string> ViewTabNames = new() { "Tous", "Récents", "Installés", "Non installés" };

    /// <summary>Onglets « d'affichage » (Tous, Récents, Installés, Non installés) de l'espace choisi : ils se règlent dans les filtres, la barre du haut ne garde que les logos des plateformes.</summary>
    List<int> ViewTabs()
    {
        var l = new List<int>();
        for (int i = 0; i < tabs.Count && i < tabGroup.Count; i++) if (tabGroup[i] == bgGroup && ViewTabNames.Contains(tabs[i].Name)) l.Add(i);
        return l;
    }

    void FilterMove(int d) { fRow = Math.Clamp(fRow + d, 0, ResetRow); BigSound.Move(); RefreshFilterUi(); }

    List<Game> searchPool;

    List<Game> SearchResults()
    {
        var toks = searchQ.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(MainWindow.NormName).Where(t => t.Length > 0).ToList();
        var first = toks.Count > 0 ? toks[0] : "";
        return (searchPool ??= GroupPool()).Where(g => { var n = MainWindow.NormName(g.Name); var dv = MainWindow.NormName((g.Developers ?? "") + " " + (g.Publishers ?? "")); return toks.All(t => n.Contains(t) || dv.Contains(t)); })      // nom du jeu ou du développeur

            .OrderBy(g => MainWindow.NormName(g.Name).StartsWith(first) ? 0 : 1).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    void BuildSearchPop(Grid root)
    {
        searchQueryText = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(6, 0, 6, 12), TextTrimming = TextTrimming.CharacterEllipsis };
        var panel = new StackPanel();
        panel.Children.Add(searchQueryText);
        for (int r = 0; r < KbRows.Length; r++)
        {
            var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var cells = new List<Border>();
            for (int c = 0; c < KbRows[r].Length; c++)
            {
                int rr = r, cc = c; var key = KbRows[r][c];
                var cell = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(3), MinWidth = key.Length > 1 ? 120 : 62, Height = 52, Cursor = Cursors.Hand, BorderThickness = new Thickness(3),
                    Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderBrush = Brushes.Transparent,
                    Child = new TextBlock { Text = key, FontSize = key.Length > 1 ? 16 : 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                cell.MouseLeftButtonUp += (_, _) => { kbR = rr; kbC = cc; PressKey(); };
                cells.Add(cell); rowPanel.Children.Add(cell);
            }
            kbCells.Add(cells); panel.Children.Add(rowPanel);
        }
        panel.Children.Add(new TextBlock { Text = "A : taper    X : effacer une lettre    Y : espace    B : fermer    Vue : fermer    Menu : valider", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
        searchPop = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 150, 0, 0), CornerRadius = new CornerRadius(18), Padding = new Thickness(22, 18, 22, 16),
            MinWidth = 760, Background = new SolidColorBrush(Color.FromArgb(0xF0, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), BorderThickness = new Thickness(1), Child = panel };
        Panel.SetZIndex(searchPop, 70);
        root.Children.Add(searchPop);
        UpdateSearchUi();
        PreviewTextInput += (_, e) =>
        {
            if (!searchOn) return;
            foreach (var ch in e.Text) if (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '\'' || ch == '-' || ch == ':') SetQuery(searchQ + ch);
            e.Handled = true;
        };
    }

    void SetQuery(string q)
    {
        q = q.TrimStart();
        if (q.Length > 40) q = q.Substring(0, 40);
        searchQ = q;
        UpdateSearchUi();
        SelectTab(tab, true);
    }

    void UpdateSearchUi()
    {
        if (searchQueryText == null) return;
        searchQueryText.Text = "🔍  " + searchQ + (searchOn ? "▏" : "");
        searchChipText.Text = searchQ.Length > 0 ? "🔍  " + searchQ + "  ✕" : "🔍  Rechercher";
        for (int r = 0; r < kbCells.Count; r++)
            for (int c = 0; c < kbCells[r].Count; c++)
                kbCells[r][c].BorderBrush = searchOn && r == kbR && c == kbC ? Brushes.White : Brushes.Transparent;
    }

    void ToggleSearch()
    {
        if (searchOn) { CloseSearch(); return; }
        searchPool = GroupPool();                  // calculée une fois : la saisie reste fluide
        CloseMusicList();
        searchOn = true; kbR = 0; kbC = 0;
        searchPop.Visibility = Visibility.Visible;
        BigSound.Move();
        UpdateSearchUi();
    }

    void CloseSearch() { searchOn = false; searchPop.Visibility = Visibility.Collapsed; UpdateSearchUi(); BigSound.Move(); }

    void ClearSearch() { if (searchQ.Length == 0) return; searchQ = ""; UpdateSearchUi(); SelectTab(tab, true); }

    void PressKey()
    {
        var k = KbRows[kbR][kbC];
        BigSound.Move();
        switch (k)
        {
            case "ESPACE": SetQuery(searchQ + " "); break;
            case "⌫": if (searchQ.Length > 0) SetQuery(searchQ.Substring(0, searchQ.Length - 1)); break;
            case "EFFACER": SetQuery(""); break;
            case "OK": CloseSearch(); break;
            default: SetQuery(searchQ + k.ToLowerInvariant()); break;
        }
    }

    void KbMove(int dx, int dy)
    {
        kbR = Math.Clamp(kbR + dy, 0, KbRows.Length - 1);
        kbC = Math.Clamp(kbC + dx, 0, KbRows[kbR].Length - 1);
        BigSound.Move();
        UpdateSearchUi();
    }

    bool musicPaused;
    void TogglePause()
    {
        if (playlist.Count == 0) return;
        if (!musicStarted || music == null) { PlayTrack(); return; }          // première fois : on lance la musique
        musicPaused = !musicPaused;
        if (musicPaused) music.Pause(); else music.Play();
        UpdateSoundFlag();
        musicBtnText.Text = (musicPaused ? "⏸  " : "🎵  ") + $"{track + 1}/{playlist.Count}  " + System.IO.Path.GetFileNameWithoutExtension(playlist[track]);
        BigSound.Move();
    }

    void CloseMusicList() { musicOpen = false; musicPop.Visibility = Visibility.Collapsed; }

    void MusicMove(int d)
    {
        if (playlist.Count == 0) return;
        musicCur = Math.Clamp(musicCur + d, 0, playlist.Count - 1);
        BigSound.Move();
        RefreshMusicList();
    }

    void RefreshMusicList()
    {
        musicRows.Children.Clear();
        for (int i = 0; i < playlist.Count; i++)
        {
            int idx = i;
            bool playing = i == track, cur = i == musicCur;
            var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand,
                Background = cur ? new SolidColorBrush(Color.FromArgb(0x60, 124, 92, 255)) : Brushes.Transparent,
                BorderBrush = cur ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(2),
                Child = new TextBlock { Text = (playing ? "▶  " : "     ") + System.IO.Path.GetFileNameWithoutExtension(playlist[i]), FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = playing ? FontWeights.Bold : FontWeights.Normal, Foreground = playing ? Brushes.White : new SolidColorBrush(Color.FromRgb(200, 205, 222)) } };
            row.MouseLeftButtonUp += (_, _) => { musicCur = idx; PlayIndex(idx); };
            musicRows.Children.Add(row);
            if (cur) row.Loaded += (_, _) => row.BringIntoView();
        }
    }


    void ToggleMute()
    {
        if (music == null) return;
        muted = !muted;
        music.IsMuted = muted; UpdateSoundFlag();
    }

    void SkipIntro()
    {
        if (!introOn) return;
        introOn = false; BigSound.Enabled = true;
        intro.Visibility = Visibility.Collapsed;
        Focus();
        CenterSelected();
    }

    void UpdateClock() { clock.Text = DateTime.Now.ToString("HH:mm"); UpdateBatteries(); if (chipDealsTxt != null) RefreshDealChip(); RefreshContactsCard(); }

    // ---------------------------------------------------------------- catégories
    /// <summary>Tous mes jeux PC : installés (lançables) et pas encore installés (présents dans une collection d'une plateforme PC).</summary>
    List<Game> LibGames()
    {
        List<Game> all; lock (main.Lib.Lock) all = main.Lib.Games.Values.Where(g => g.Status != "toplay" && !g.Hidden).ToList();
        foreach (var g in all) main.ApplyLibStatus(g);
        var cols = main.CollectionsData.Collections;
        var pcIds = cols.Where(c => MainWindow.FamilyOf(c.Name) == "PC").SelectMany(c => c.Games.Select(x => x.Id)).ToHashSet();
        var otherIds = cols.Where(c => MainWindow.FamilyOf(c.Name) != "PC").SelectMany(c => c.Games.Select(x => x.Id)).ToHashSet();
        bool IsPcPlatform(Game g) => g.Platforms.Any(p => p != null && (p.Contains("PC", StringComparison.OrdinalIgnoreCase) || p.Contains("Windows", StringComparison.OrdinalIgnoreCase)));
        // jeu PC = lançable, ou dans une collection PC, ou marqué PC sur IGDB sans être rangé dans une collection console
        var pcList = all.Where(g => g.LaunchVisibility == Visibility.Visible || pcIds.Contains(g.Id) || (IsPcPlatform(g) && !otherIds.Contains(g.Id))).ToList();
        var emuList = EmuGames(all); var emuIds = emuList.Select(g => g.Id).ToHashSet();
        var emuNames = emuList.Select(g => MainWindow.NormName(Emulators.CleanName(g.Name))).ToHashSet();
        pcList.RemoveAll(g => emuIds.Contains(g.Id) || (emuNames.Contains(MainWindow.NormName(Emulators.CleanName(g.Name))) && main.EmuConsoleOf(g) != null));      // les jeux d'émulation ont leurs propres onglets (même sous une autre fiche du même nom)
        return pcList;
    }

    /// <summary>Jeux d'émulation (collection RPCS3 et liste lue dans RPCS3), même ceux qui ne sont pas dans la bibliothèque.</summary>
    List<Game> EmuGames(List<Game> all = null) => main.EmuDetectedGames();      // jeux d'émulation : RPCS3 + ROM détectées

    void BuildTabs()
    {
        List<Game> Sorted(IEnumerable<Game> l) => l.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        tabs.Add(("Tous", () => Sorted(LibGames())));
        tabs.Add(("Récents", () =>
        {
            var lp = main.Cfg.LastPlayed ?? new();
            return LibGames().Where(g => lp.ContainsKey(g.Id.ToString())).OrderByDescending(g => lp[g.Id.ToString()]).Take(30).ToList();
        }));
        tabs.Add(("Installés", () => Sorted(LibGames().Where(g => g.LaunchVisibility == Visibility.Visible))));
        tabs.Add(("Non installés", () => Sorted(LibGames().Where(g => g.LaunchVisibility != Visibility.Visible))));
        foreach (var store in PcStores)
        {
            var colName = store;
            tabs.Add((colName, () =>
            {
                var col = main.CollectionsData.Collections.FirstOrDefault(c => string.Equals(c.Name.Trim(), colName, StringComparison.OrdinalIgnoreCase));
                if (col == null) return new List<Game>();
                if (colName == "Xbox PC")          // mes jeux Xbox, même hors bibliothèque ; seulement ceux jouables sur PC (installés, ou version PC chez IGDB)
                {
                    var mineXb = LibGames().ToDictionary(x => x.Id, x => x);
                    _ = main.XboxPcCheckAsync();          // en arrière-plan : version PC chez Microsoft ? (résultat gardé pour la prochaine ouverture)
                    return Sorted(col.Games.Where(x => !x.Hidden).Select(x => mineXb.TryGetValue(x.Id, out var m) ? m : x)
                        .Where(g => g.LaunchVisibility == Visibility.Visible || main.XboxPcPlayable(g) == true));          // installé, ou version PC confirmée par Microsoft ; jeux console seulement ou pas encore vérifiés : cachés
                }
                var ids = col.Games.Select(x => x.Id).ToHashSet();
                return Sorted(LibGames().Where(g => ids.Contains(g.Id)));
            }));
        }
        emuAll = () => Sorted(EmuGames());
        emuRecent = () =>
        {
            var lp = main.Cfg.LastPlayed ?? new();
            return EmuGames().Where(g => lp.ContainsKey(g.Id.ToString())).OrderByDescending(g => lp[g.Id.ToString()]).GroupBy(g => MainWindow.NormName(Emulators.CleanName(g.Name))).Select(gp => gp.First()).Take(30).ToList();
        };
        tabs.Add(("Tous", emuAll)); tabs.Add(("Récents", emuRecent));      // espace émulation : ses propres « Tous » et « Récents »
        foreach (var (cname, ckey) in new[] { ("NES", "nes"), ("SNES", "snes"), ("N64", "n64"), ("GameCube", "gc"), ("Wii", "wii"), ("Wii U", "wiiu"), ("PS1", "ps1"), ("PS2", "ps2"), ("PS3", "ps3"), ("Master System", "sms"), ("Mega Drive", "md"), ("Saturn", "saturn"), ("Dreamcast", "dc"), ("PC Engine", "pce"), ("Neo Geo", "neo"), ("Arcade", "arcade") })
        {
            var k = ckey;
            tabs.Add((cname, () => Sorted(EmuGames().Where(g => main.EmuConsoleOf(g) == k))));
        }
        tabs.Add(("Recompilation", () =>
        {
            var col = main.CollectionsData.Collections.FirstOrDefault(c => string.Equals(c.Name.Trim(), "Recompilation", StringComparison.OrdinalIgnoreCase));
            if (col == null) return new List<Game>();
            var ids = col.Games.Select(x => x.Id).ToHashSet();
            return Sorted(LibGames().Where(g => ids.Contains(g.Id)));
        }));
        tabs.RemoveAll(t => { try { return (t.Items == emuAll || t.Items == emuRecent || (t.Name != "Tous" && t.Name != "Récents")) && t.Items().Count == 0; } catch { return false; } });   // pas de catégorie vide
        string prevBrand = null;
        for (int i = 0; i < tabs.Count; i++)
        {
            int idx = i;
            UIElement tabContent = TabContent(tabs[i].Name);
            if (EmuTabNames.Contains(tabs[i].Name))          // consoles émulées : titre de la marque au-dessus de la première console de chaque marque, filet vertical entre deux marques
            {
                var brandName = MainWindow.EmuBrand(tabs[i].Name);
                bool firstOfBrand = brandName != prevBrand; bool afterOther = firstOfBrand && prevBrand != null; prevBrand = brandName;
                var brandCol = new StackPanel();
                brandCol.Children.Add(new TextBlock { Text = firstOfBrand ? brandName.ToUpperInvariant() : " ", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), Margin = new Thickness(2, 0, 0, 3) });
                brandCol.Children.Add(tabContent);
                var brandHost = new StackPanel { Orientation = Orientation.Horizontal };
                if (afterOther) brandHost.Children.Add(new Border { Width = 2, Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), Margin = new Thickness(-6, 4, 16, 4) });
                brandHost.Children.Add(brandCol);
                tabContent = brandHost;
            }
            var chip = new Border { Padding = new Thickness(6, 7, 6, 7), Margin = new Thickness(0, 0, 18, 0), Cursor = Cursors.Hand, BorderThickness = new Thickness(0, 0, 0, 3), BorderBrush = Brushes.Transparent,
                Child = tabContent };
            chip.MouseLeftButtonUp += (_, _) => SelectTab(idx);
            tabChips.Add(chip); tabsRow.Children.Add(chip);
        }
        // deux groupes : Jeux PC / Émulation (R3 ou G pour passer de l'un à l'autre)
        tabGroup.Clear();
        foreach (var t in tabs) tabGroup.Add(EmuTabNames.Contains(t.Name) || t.Items == emuAll || t.Items == emuRecent ? "emu" : "pc");
        bool hasEmu = tabGroup.Contains("emu");
        if (!hasEmu && bgGroup == "emu") bgGroup = "pc";
        groupChips.Clear();
        int pos = 0;
        // plus de pastilles Tous / PC / Émulation : le groupe se choisit sur l'écran d'entrée (B) ou avec G / R3
        RefreshGroupUi();
    }

    Func<List<Game>> emuAll, emuRecent;
    readonly List<string> tabGroup = new();
    readonly List<(string Key, Border Chip)> groupChips = new();
    string bgGroup = "pc";      // deux espaces bien séparés : "pc" (jeux PC) et "emu" (jeux émulés)
    List<Game> GroupPool() => bgGroup == "emu" ? EmuGames() : LibGames();
    static readonly HashSet<string> EmuTabNames = new() { "PS1", "PS2", "PS3", "Wii", "Wii U", "GameCube", "SNES", "N64", "Dreamcast", "Saturn", "Mega Drive", "Master System", "NES", "PC Engine", "Neo Geo" };

    void RefreshGroupUi()
    {
        for (int k = 0; k < tabChips.Count && k < tabGroup.Count; k++) tabChips[k].Visibility = tabGroup[k] == bgGroup && !ViewTabNames.Contains(tabs[k].Name) ? Visibility.Visible : Visibility.Collapsed;      // seuls les logos des plateformes restent en haut
        retro = bgGroup == "emu";      // espace émulation : style rétrogaming (néons, lignes de balayage, police de borne d'arcade)
        if (scanlines != null) scanlines.Visibility = retro ? Visibility.Visible : Visibility.Collapsed;
        if (rootGrid != null)
        {
            var ff = new FontFamily(retro ? "Consolas, Courier New" : "Bahnschrift, Segoe UI");
            title.FontFamily = ff; sub.FontFamily = ff;
            title.FontSize = retro ? 56 : 62;
            SetAccent(accent);
        }
        foreach (var (gk, chip) in groupChips) { bool on = gk == bgGroup; chip.Background = on ? accentBrush : new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)); chip.Opacity = on ? 1 : 0.75; }
    }

    void SetGroup(string g)
    {
        if (g == bgGroup || !tabGroup.Contains(g)) return;
        bgGroup = g; searchPool = null; RefreshGroupUi();
        SelectTab(tabGroup.IndexOf(g), false, true);
    }

    void ToggleGroup() { var order = new[] { "pc", "emu" }.Where(tabGroup.Contains).ToList(); if (order.Count > 1) SetGroup(order[(order.IndexOf(bgGroup) + 1) % order.Count]); }

    static readonly string[] PcStores = { "Steam", "Epic Games (Legendary)", "Ubisoft Connect", "EA App", "GOG", "Amazon Games (Nile)", "Rockstar Games", "STOVE", "IndieGala", "Xbox PC", "Abandonware" };

    /// <summary>Texte de la catégorie ; les plateformes PC (Steam, Epic…) ont leur logo devant.</summary>
    static UIElement TabContent(string name)
    {
        var tb = new TextBlock { Text = name, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        if (!PcStores.Contains(name) && !EmuTabNames.Contains(name) && name != "Recompilation") return tb;
        // plateformes : le logo seul (le nom reste en infobulle) ; l'onglet PS3 montre le logo RPCS3
        var emuName = PlatformTile.EmulatorOf(name);
        var logo = PlatformTile.LogoBox(name, 88, 32, Brushes.White); logo.Margin = new Thickness(4, 0, 4, 0); logo.VerticalAlignment = VerticalAlignment.Center; logo.ToolTip = emuName != null ? name + " · " + emuName : name;          // logo de la console dans une boîte de taille unique ; l'émulateur est dans l'infobulle
        if (name == "Recompilation") logo.ToolTip = "Recompilation";
        return logo;          // logo seul, sans nom
    }

    void SelectTab(int i, bool keepSearch = false, bool exact = false)
    {
        if (!keepSearch && searchQ.Length > 0) { searchQ = ""; UpdateSearchUi(); }
        int ni = (i + tabs.Count) % tabs.Count;
        if (!exact && tabGroup.Count == tabs.Count && tabGroup.Contains(bgGroup))
        {
            int dir = i >= tab ? 1 : -1;
            for (int guard = 0; guard < tabs.Count && tabGroup[ni] != bgGroup; guard++) ni = (ni + dir + tabs.Count) % tabs.Count;      // on reste dans le groupe choisi
        }
        tab = ni;
        for (int k = 0; k < tabChips.Count; k++)
        {
            bool on = k == tab;
            tabChips[k].BorderBrush = on ? accentBrush : Brushes.Transparent;
            tabChips[k].Opacity = on ? 1 : 0.55;
            if (on) tabChips[k].BringIntoView();
        }
        current = ApplyFilters(searchQ.Length > 0 ? SearchResults() : tabs[tab].Items());
        empty.Text = FilterCount() > 0 && current.Count == 0 ? "Aucun jeu ne correspond aux filtres.\nOuvre les filtres (L3) pour les modifier." : searchQ.Length > 0 ? "Aucun jeu ne correspond à « " + searchQ + " »." : tabs[tab].Name == "Récents" ? "Aucun jeu lancé récemment.\nLes jeux que tu lances apparaissent ici." : "Aucun jeu PC lançable trouvé.\nImporte tes jeux depuis Paramètres.";
        shelf.ItemsSource = current;
        empty.Visibility = current.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        title.Text = ""; sub.Text = ""; pills.Children.Clear(); plats.Children.Clear(); playBtn.Visibility = Visibility.Collapsed; sheetBtn.Visibility = Visibility.Collapsed; counter.Text = "";
        SetBackground(null);
        scrollCur = 0; scrollTarget = 0;
        if (current.Count > 0) shelf.SelectedIndex = 0;
        LoadCovers(0);
        UpdatePreview();
        Dispatcher.BeginInvoke(new Action(() => { var sv = FindScroll(shelf); sv?.ScrollToHorizontalOffset(0); scrollCur = 0; CenterSelected(); }), DispatcherPriority.Loaded);
    }

    StackPanel previewHost, previewRow; TextBlock previewTitle; int previewVer;

    /// <summary>Petite rangée assombrie sous l'étagère : les premières jaquettes de la liste suivante (celle qu'on atteint avec la gâchette droite).</summary>
    void UpdatePreview()
    {
        try
        {
            if (previewHost == null) return;
            if (gridMode || searchQ.Length > 0 || tabs.Count < 2) { previewVer++; previewHost.Visibility = Visibility.Collapsed; return; }
            int ni = (tab + 1) % tabs.Count;
            if (tabGroup.Count == tabs.Count && tabGroup.Contains(bgGroup))
                for (int g0 = 0; g0 < tabs.Count && tabGroup[ni] != bgGroup; g0++) ni = (ni + 1) % tabs.Count;
            if (ni == tab) { previewVer++; previewHost.Visibility = Visibility.Collapsed; return; }
            int ver = ++previewVer; string name = tabs[ni].Name; var items = tabs[ni].Items;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ver != previewVer) return;
                List<Game> l; try { l = ApplyFilters(items()).Take(16).ToList(); } catch { l = new(); }
                previewRow.Children.Clear();
                if (l.Count == 0) { previewHost.Visibility = Visibility.Collapsed; return; }
                previewTitle.Text = "SUIVANT  ·  " + name.ToUpperInvariant();
                foreach (var pg in l)
                {
                    main.StartCoverFor(pg, CancellationToken.None);
                    var img = new Image { Width = 74, Height = 104, Stretch = Stretch.UniformToFill };
                    img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Cover") { Source = pg });
                    previewRow.Children.Add(new Border { Width = 74, Height = 104, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 10, 0), Background = new SolidColorBrush(Color.FromRgb(22, 26, 38)), Child = img });
                }
                previewHost.Visibility = Visibility.Visible;
            }), DispatcherPriority.ApplicationIdle);
        }
        catch { }
    }

    StackPanel btnRowF;

    /// <summary>Onglet de départ : en style Steam Deck, « Récents » (le dernier jeu joué en premier), sinon le premier onglet.</summary>
    int DeckStartTab()
    {
        try
        {
            if (!main.Cfg.BigDeck) return 0;
            foreach (var i in ViewTabs()) if (tabs[i].Name == "Récents" && tabs[i].Items().Count > 0) return i;
        }
        catch { }
        return 0;
    }

    /// <summary>Boutons JOUER / Fiche sous le titre, en plus gros, seulement en style Steam Deck.</summary>
    void ApplyDeckUi()
    {
        if (btnRowF == null) return;
        bool deck = main.Cfg.BigDeck;
        btnRowF.Visibility = deck ? Visibility.Visible : Visibility.Collapsed;
        playLabel.FontSize = deck ? 26 : 21;
        playBtn.Padding = deck ? new Thickness(56, 14, 56, 14) : new Thickness(38, 11, 38, 11);
        if (!deck && zone == 1) { zone = 0; }
    }

    void ToggleDeck()
    {
        main.Cfg.BigDeck = !main.Cfg.BigDeck; main.Cfg.Save();
        ApplyDeckUi(); ApplyZone();
        PadToast(main.Cfg.BigDeck ? "Style Steam Deck : activé" : "Style Steam Deck : désactivé");
        SelectTab(DeckStartTab(), false, true);
    }

    void LoadCovers(int center)
    {
        for (int i = Math.Max(0, center - 8); i < Math.Min(current.Count, center + 18); i++)
            main.StartCoverFor(current[i], CancellationToken.None);
    }

    // ---------------------------------------------------------------- fond, couleur d'accent, défilement
    // grand visuel du jeu sélectionné en haut de l'écran (image paysage seulement : une jaquette étirée serait laide) ; la bande-annonce et les panneaux se posent par-dessus
    bool bgFrontB; ImageSource bgShown;
    void SetBackground(ImageSource src)
    {
        bgCurrent = src;
        try
        {
            if (ReferenceEquals(src, bgShown)) return;
            bgShown = src;
            var front = bgFrontB ? bgB : bgA; var back = bgFrontB ? bgA : bgB;
            var dur = TimeSpan.FromMilliseconds(500);
            front.BeginAnimation(OpacityProperty, new DoubleAnimation(front.Opacity, 0, dur));
            if (src == null) return;
            back.Source = src;
            back.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
            bgFrontB = !bgFrontB;
        }
        catch { }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, object> domCache = new();
    static Color Dominant(BitmapSource src)
    {
        if (domCache.TryGetValue(src, out var cached)) return (Color)cached;      // déjà calculée : aucun recalcul en revenant sur un jeu
        var res = DominantCalc(src);
        try { domCache.Add(src, res); } catch { }
        return res;
    }

    static Color DominantCalc(BitmapSource src)
    {
        try
        {
            var t = new TransformedBitmap(src, new ScaleTransform(24.0 / src.PixelWidth, 24.0 / src.PixelHeight));
            var fc = new FormatConvertedBitmap(t, PixelFormats.Bgra32, null, 0);
            int w = fc.PixelWidth, h = fc.PixelHeight;
            var px = new byte[w * h * 4];
            fc.CopyPixels(px, w * 4, 0);
            double sr = 0, sg = 0, sb = 0, sw = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                double sat = mx <= 0 ? 0 : (mx - mn) / mx;
                double wgt = Math.Pow(sat * mx, 2) + 0.0001;
                sr += r * wgt; sg += g * wgt; sb += b * wgt; sw += wgt;
            }
            double R = sr / sw, G = sg / sw, B = sb / sw;
            // on la rend vive et lumineuse pour qu'elle ressorte sur le fond sombre
            double max = Math.Max(R, Math.Max(G, B)); if (max < 0.01) return Color.FromRgb(124, 92, 255);
            double k = 0.95 / max; R *= k; G *= k; B *= k;
            double avg = (R + G + B) / 3, boost = 1.35;
            R = Math.Clamp(avg + (R - avg) * boost, 0, 1); G = Math.Clamp(avg + (G - avg) * boost, 0, 1); B = Math.Clamp(avg + (B - avg) * boost, 0, 1);
            return Color.FromRgb((byte)(R * 255), (byte)(G * 255), (byte)(B * 255));
        }
        catch { return Color.FromRgb(124, 92, 255); }
    }

    Border scanlines; bool retro;
    Color RetroColor()
    {
        string n = tab >= 0 && tab < tabs.Count ? tabs[tab].Name : "";
        return n == "PS1" ? Color.FromRgb(0, 230, 255) : n == "PS2" ? Color.FromRgb(90, 130, 255) : n == "Wii" ? Color.FromRgb(60, 220, 255) : n == "Wii U" ? Color.FromRgb(0, 170, 235) : n == "GameCube" ? Color.FromRgb(160, 110, 255) : Color.FromRgb(255, 60, 200);      // néons : une couleur par console
    }

    void SetAccent(Color c)
    {
        if (retro) c = RetroColor();
        var anim = new ColorAnimation(c, TimeSpan.FromMilliseconds(500));
        accentBrush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        accent = c;
        shelf.Resources["AccentColor"] = c;
        tint.Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x60, c.R, c.G, c.B), 0), new(Color.FromArgb(0, c.R, c.G, c.B), 0.55) }, 135);
        var dark = Color.FromRgb((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55));
        playBtn.Background = new LinearGradientBrush(c, dark, 0);
        playLabel.Foreground = (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) > 150 ? Brushes.Black : Brushes.White;
    }

    static ScrollViewer FindScroll(DependencyObject d)
    {
        if (d == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is ScrollViewer sv) return sv;
            var r = FindScroll(c); if (r != null) return r;
        }
        return null;
    }

    /// <summary>Mode grille : toutes les jaquettes en lignes qui défilent verticalement (touche T ou LT + RT sur la manette) ; sinon la rangée centrée habituelle.</summary>
    void ToggleGrid() { gridPref = !gridPref; ApplyShelfMode(); BigSound.Move(); }

    void ApplyShelfMode()
    {
        if (gridMode == gridPref) return;
        gridMode = gridPref;
        var keep = Selected;
        if (gridMode)
        {
            shelf.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualWrapPanel)));          // grille virtualisée : seules les jaquettes visibles existent
            ScrollViewer.SetCanContentScroll(shelf, true); VirtualizingPanel.SetIsVirtualizing(shelf, true);
            VirtualWrapPanel.RangeChanged -= GridRange; VirtualWrapPanel.RangeChanged += GridRange;
            ScrollViewer.SetHorizontalScrollBarVisibility(shelf, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(shelf, ScrollBarVisibility.Hidden);
            shelf.Height = double.NaN; shelf.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(shelf, 1); Grid.SetRowSpan(shelf, 2); sideBoxF.Visibility = Visibility.Collapsed;
            infoF.Visibility = Visibility.Collapsed; bgA.Visibility = bgB.Visibility = Visibility.Collapsed;      // grille : plus de titre ni de fond de jeu derrière les jaquettes
        }
        else
        {
            shelf.ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse("<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><VirtualizingStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>");
            ScrollViewer.SetCanContentScroll(shelf, true); VirtualizingPanel.SetIsVirtualizing(shelf, true);
            ScrollViewer.SetHorizontalScrollBarVisibility(shelf, ScrollBarVisibility.Hidden);
            ScrollViewer.SetVerticalScrollBarVisibility(shelf, ScrollBarVisibility.Disabled);
            shelf.Height = 400;
            Grid.SetRow(shelf, 2); Grid.SetRowSpan(shelf, 1); sideBoxF.Visibility = Visibility.Visible;
            infoF.Visibility = Visibility.Visible; bgA.Visibility = bgB.Visibility = Visibility.Visible;
        }
        UpdatePreview();
        scrollCur = 0; scrollTarget = 0;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (keep != null && current != null && current.Contains(keep)) shelf.SelectedItem = keep;
            LoadCovers(Math.Max(0, shelf.SelectedIndex)); CenterSelected();
        }), DispatcherPriority.Loaded);
    }

    /// <summary>Jaquettes réellement visibles dans la grille : on ne charge que celles-là.</summary>
    void GridRange(int first, int last)
    {
        if (!gridMode || current == null) return;
        for (int i = Math.Max(0, first); i <= last && i < current.Count; i++) main.StartCoverFor(current[i], CancellationToken.None);
    }

    /// <summary>Nombre de jaquettes par ligne en mode grille.</summary>
    int GridCols()
    {
        var sv = FindScroll(shelf);
        if (sv == null || sv.ViewportWidth < 10) return 6;
        return Math.Max(1, (int)(sv.ViewportWidth / VirtualWrapPanel.ItemW));
    }

    /// <summary>Fait glisser doucement la rangée pour garder la jaquette sélectionnée au centre.</summary>
    sealed class ShelfEnds : StyleSelector
    {
        readonly BigPictureWindow w; readonly Style baseStyle; Style first, last, only; double built;
        public ShelfEnds(BigPictureWindow win, Style b) { w = win; baseStyle = b; }
        public override Style SelectStyle(object item, DependencyObject container)
        {
            if (w.gridMode || w.current.Count == 0) return baseStyle;
            double vp = w.shelf.ActualWidth > 200 ? w.shelf.ActualWidth : SystemParameters.PrimaryScreenWidth;
            double pad = Math.Max(14, vp / 2 - 98);      // 190 px de jaquette + 3 de cadre, centre à 98 px du bord
            if (Math.Abs(pad - built) > 1)
            {
                built = pad;
                first = new Style(typeof(ListBoxItem), baseStyle); first.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(pad, 30, 14, 34)));
                last = new Style(typeof(ListBoxItem), baseStyle); last.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(14, 30, pad, 34)));
                only = new Style(typeof(ListBoxItem), baseStyle); only.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(pad, 30, pad, 34)));
            }
            bool isFirst = ReferenceEquals(item, w.current[0]), isLast = ReferenceEquals(item, w.current[w.current.Count - 1]);
            return isFirst && isLast ? only : isFirst ? first : isLast ? last : baseStyle;
        }
    }

    void CenterSelected()
    {
        if (introOn || Selected == null) return;
        var sv = FindScroll(shelf);
        if (sv == null) return;
        var item = shelf.ItemContainerGenerator.ContainerFromItem(Selected) as FrameworkElement;
        if (item == null) { try { shelf.ScrollIntoView(Selected); } catch { } }          // jaquette pas encore créée (virtualisation)
        if (item == null || !item.IsLoaded) { Dispatcher.BeginInvoke(new Action(CenterSelected), DispatcherPriority.Background); return; }
        if (gridMode) { try { item.BringIntoView(new Rect(-20, -40, item.ActualWidth + 40, item.ActualHeight + 80)); } catch { } return; }
        try
        {
            var p = item.TransformToAncestor(sv).Transform(new Point(0, 0));
            scrollCur = sv.HorizontalOffset;
            scrollTarget = Math.Max(0, scrollCur + p.X + item.ActualWidth / 2 - sv.ViewportWidth / 2);
            if (!scrolling) { scrolling = true; CompositionTarget.Rendering += ScrollStep; }
        }
        catch { }
    }

    void ScrollStep(object s, EventArgs e)
    {
        var sv = FindScroll(shelf);
        if (sv == null) { CompositionTarget.Rendering -= ScrollStep; scrolling = false; return; }
        scrollCur += (scrollTarget - scrollCur) * 0.34;
        if (Math.Abs(scrollTarget - scrollCur) < 0.5) { scrollCur = scrollTarget; CompositionTarget.Rendering -= ScrollStep; scrolling = false; }
        sv.ScrollToHorizontalOffset(scrollCur);
    }

    // ---------------------------------------------------------------- sélection
    internal bool SheetOpen => sheet != null;

    Game Selected => shelf.SelectedItem as Game;

    Border timePill; Game timeGame;
    void LiveTimeUpdate(int id)
    {
        try
        {
            if (timeGame == null || timeGame.Id != id) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var t = main.PlayTimeText(timeGame); if (t == null) return;
                if (timePill != null && timePill.Child is TextBlock tb) tb.Text = "⏱ " + t;
                else if (timePill == null) { timePill = Pill("⏱ " + t); pills.Children.Add(timePill); }
            }));
        }
        catch { }
    }

    Border Pill(string text, Color? bg = null, Brush fg = null) => new Border
    {
        CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 4, 13, 4), Margin = new Thickness(0, 0, 8, 6),
        Background = new SolidColorBrush(bg ?? Color.FromArgb(0x45, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = fg ?? Brushes.White }
    };

    void BuildSide()
    {
        var g = new Grid { Height = 360 };
        trailerGrid = g;
        g.Children.Add(trailerImg);
        g.Children.Add(trailerPlayer);
        g.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xC0, 0, 0, 0), 90), IsHitTestVisible = false, Tag = "shade" });
        var overlay = new Border { Width = 70, Height = 70, CornerRadius = new CornerRadius(35), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), BorderBrush = Brushes.White, BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "▶", FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) } };
        playOverlay = overlay; g.Children.Add(overlay);
        trailerCap.Text = "BANDE-ANNONCE   ·   V"; trailerCap.Margin = new Thickness(14, 0, 0, 10); trailerCap.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(trailerCap);
        trailerCard.Child = g; trailerCard.Height = 360; trailerCard.CornerRadius = new CornerRadius(16); trailerCard.ClipToBounds = true; trailerCard.Cursor = Cursors.Hand;
        trailerCard.Background = Brushes.Black; trailerCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)); trailerCard.BorderThickness = new Thickness(1);
        trailerCard.Visibility = Visibility.Collapsed;
        g.SizeChanged += (_, e) => g.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 15, 15);
        trailerCard.MouseLeftButtonUp += (_, _) => PlayTrailer();

        achCard.Child = achInner; achCard.CornerRadius = new CornerRadius(16); achCard.Padding = new Thickness(18, 14, 18, 12); achCard.Margin = new Thickness(0, 14, 0, 0);
        achCard.Background = new SolidColorBrush(Color.FromArgb(0x70, 10, 12, 20)); achCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)); achCard.BorderThickness = new Thickness(1);
        achCard.Visibility = Visibility.Collapsed;
        sidePanel.Children.Add(achCard);
        Task.Run(() => Json.Read<Dictionary<string, List<AchItem>>>(System.IO.Path.Combine(Paths.Data, "ach_items.json")) ?? new()).ContinueWith(t => { achCache = t.Result; Dispatcher.BeginInvoke(() => { if (Selected != null) LoadSide(Selected); }); });
    }

    static string YoutubeId(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:v=|youtu\.be/|/embed/)([\w-]{11})");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Lance la bande-annonce directement dans le Big Picture (la musique se met en pause) ; un second appui l'arrête.</summary>
    bool trailerAuto;

    async void PlayTrailer(bool auto = false)
    {
        if (trailer == null) return;
        if (!auto)
        {
            // vidéo en plein écran dans la visionneuse (fermable avec B / Échap / Fermer) ; la musique reprend à la fermeture
            try { music?.Pause(); } catch { }
            var vw = new MediaWindow(this, Selected?.Name ?? "", curMedia, Math.Max(0, curMedia.IndexOf(trailer))) { ForceFull = true };
            vw.Closed += (_, _) => { try { if (!muted) music?.Play(); } catch { } Focus(); };
            vw.Show();
            return;
        }
        if (trailerPlaying)
        {
            StopTrailer();
            if (!auto && trailerAuto) { trailerAuto = false; PlayTrailer(false); }      // V pendant la lecture automatique : relance avec le son
            else trailerAuto = false;
            return;
        }
        trailerAuto = auto;
        trailerPlaying = true;
        if (!auto) { try { music?.Pause(); } catch { } }       // lecture automatique : muette, la musique continue
        playOverlay.Visibility = Visibility.Collapsed;
        trailerCap.Text = auto ? "■  MUETTE   ·   V pour le son" : "■  ARRÊTER   ·   V";
        try
        {
            if (IgdbClient.IsYoutube(trailer.Url))
            {
                var id = YoutubeId(trailer.Url);
                if (id == null) { StopTrailer(); return; }
                if (trailerWv == null)
                {
                    trailerWv = new Microsoft.Web.WebView2.Wpf.WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black, IsHitTestVisible = false, Focusable = false };
                    trailerGrid.Children.Insert(2, trailerWv);
                    var folder = System.IO.Path.Combine(Paths.Data, "webview");
                    System.IO.Directory.CreateDirectory(folder);
                    var env = await WebEnv.GetAsync();
                    await trailerWv.EnsureCoreWebView2Async(env);
                }
                if (!trailerPlaying) return;
                trailerWv.Visibility = Visibility.Visible;
                YoutubePlayer.Play(trailerWv.CoreWebView2, id, mute: auto, controls: false, loop: true);
            }
            else
            {
                trailerPlayer.BeginAnimation(OpacityProperty, null); trailerPlayer.Opacity = 0;      // fondu à l'ouverture de la vidéo
                trailerPlayer.IsMuted = auto;
                trailerPlayer.Visibility = Visibility.Visible;
                trailerPlayer.Source = new Uri(trailer.Url);
                trailerPlayer.Play();
            }
        }
        catch (Exception ex)
        {
            main.LogAdd("Bande-annonce : " + ex.Message);
            StopTrailer();
            MainWindow.OpenUrl(MainWindow.VideoOnlyUrl(trailer.Url));      // à défaut (WebView2 absent) : navigateur
        }
        Focus();
    }

    void StopTrailer()
    {
        if (!trailerPlaying && trailerPlayer.Visibility != Visibility.Visible && (trailerWv == null || trailerWv.Visibility != Visibility.Visible)) return;
        trailerPlaying = false;
        try { trailerPlayer.Stop(); trailerPlayer.Source = null; trailerPlayer.Visibility = Visibility.Collapsed; } catch { }
        try { if (trailerWv != null) { trailerWv.CoreWebView2?.Navigate("about:blank"); trailerWv.Visibility = Visibility.Collapsed; } } catch { }
        playOverlay.Visibility = Visibility.Visible;
        trailerCap.Text = "BANDE-ANNONCE   ·   V";
        try { if (!muted) music?.Play(); } catch { }
    }

    void LoadSide(Game g)
    {
        int v = ++sideVer;
        StopTrailer();
        trailer = null; trailerCard.Visibility = Visibility.Collapsed; achCard.Visibility = Visibility.Collapsed; achInner.Children.Clear(); pillsAch.Visibility = Visibility.Collapsed; achText = null; achGame = null;

        // succès
        try
        {
            var n = MainWindow.NormName(g.Name);
            var a = main.AchGamesFor(g).Where(x => x.Total > 0).OrderByDescending(x => x.Earned).FirstOrDefault();          // même rapprochement que la fiche du jeu
            if (a == null && main.RaEmuGame(g) != null) _ = LoadEmuAchAsync(g, v);                                // jeu émulé (PS1, PS2…) : succès RetroAchievements lus puis affichés
            if (a != null && a.Total > 0)
            {
                SetPillsAch($"🏆 {a.Earned} / {a.Total}");
            }
        }
        catch { }
        // trophées PS3 : carte lue dans RPCS3 (barre + derniers trophées gagnés)
        try { if (main.Rpcs3Ready && main.Ps3EntryOf(g) != null) _ = LoadPs3TrophiesAsync(g, v); } catch { }

        _ = LoadTrailerAsync(g, v);      // vidéos IGDB (puis Steam / recherche par nom à défaut)
    }

    readonly Dictionary<int, (List<AchItem> Items, long At)> emuAchSeen = new();          // liste lue + instant de lecture (relue après 45 s)
    /// <summary>Jeu émulé (PCSX2, DuckStation…) : barre de progression des succès RetroAchievements, comme pour les autres jeux.</summary>
    async Task LoadEmuAchAsync(Game g, int v)
    {
        try
        {
            List<AchItem> items = null;
            if (emuAchSeen.TryGetValue(g.Id, out var seen) && Environment.TickCount64 - seen.At < 45000) items = seen.Items;
            if (items == null)
            {
                await Task.Delay(450);          // on attend que la sélection se stabilise (défilement dans la liste)
                if (v != sideVer) return;
                var ra = main.RaEmuGame(g); if (ra == null) return;
                bool notRec = false; try { notRec = await main.RaVersionNotRecognizedAsync(g); } catch { }
                if (notRec || v != sideVer) return;          // version (région) non reconnue par RetroAchievements : pas de succès affichés
                items = await main.LoadAchItemsAsync(ra);
                if (items == null || items.Count == 0) return;
                emuAchSeen[g.Id] = (items, Environment.TickCount64);
            }
            if (v != sideVer) return;
            var r = (Earned: items.Count(x => x.Earned == true), Total: items.Count);
            double pc = 100.0 * r.Earned / Math.Max(1, r.Total);
            achInner.Children.Clear();
            SetPillsAch($"🏆 {r.Earned} / {r.Total}");
        }
        catch { }
    }

    /// <summary>Trophées PS3 lus dans RPCS3 : résumé, barre et icônes des derniers trophées gagnés.</summary>
    async Task LoadPs3TrophiesAsync(Game g, int v)
    {
        try
        {
            var title = main.Ps3TrophyName(g);
            var items = await main.LoadAchItemsAsync(new AchGame { Source = "rpcs3", Name = title, Detail = "PS3" });
            if (v != sideVer || items == null || items.Count == 0) return;
            int e = items.Count(x => x.Earned == true); double pc = 100.0 * e / items.Count;
            achInner.Children.Clear();
            SetPillsAch($"🏆 {e} / {items.Count}");
            var icons = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var it in items.Where(x => x.Earned == true).OrderByDescending(x => x.Date).Take(10))
            {
                try
                {
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 80;
                    bi.UriSource = new Uri(it.Icon, UriKind.RelativeOrAbsolute); bi.EndInit();
                    icons.Children.Add(new Image { Source = bi, Width = 38, Height = 38, Margin = new Thickness(0, 0, 6, 6), ToolTip = it.Title });
                }
                catch { }
            }
            if (icons.Children.Count > 0) { achInner.Children.Add(icons); achCard.Visibility = Visibility.Visible; }
        }
        catch { }
    }

    /// <summary>Cherche les vidéos du jeu (IGDB en premier) et affiche la bande-annonce dans le panneau de droite.</summary>
    async Task LoadTrailerAsync(Game g, int v)
    {
        try
        {
            var media = await TrailerFinder.FindAsync(main, g);
            if (v != sideVer) return;                              // l'utilisateur est déjà sur un autre jeu
            curMedia = media;
            var tv = media.FirstOrDefault(m => m.IsVideo);
            if (tv == null) return;
            trailer = tv;
            trailerImg.Source = MediaWindow.Thumb(tv.Thumb ?? tv.Url, 640);
            trailerCap.Text = "BANDE-ANNONCE   ·   V";
            trailerCard.Visibility = Visibility.Visible;
        }
        catch { }
    }

    void OnSelected()
    {
        var g = Selected;
        if (g == null) return;
        CenterSelected();
        LoadCovers(shelf.SelectedIndex);
        counter.Text = $"{shelf.SelectedIndex + 1} / {current.Count}";
        title.Text = g.Name;
        sub.Text = tabs[tab].Name.ToUpperInvariant();

        // petite entrée du titre : fondu + glissement (sautée quand on défile vite : le titre avec son ombre est coûteux à redessiner à chaque pas)
        long nowSel = Environment.TickCount64; bool fast = nowSel - lastSelAt < 200; lastSelAt = nowSel;
        if (fast)
        {
            title.BeginAnimation(OpacityProperty, null); title.Opacity = 1;
            ((TranslateTransform)title.RenderTransform).BeginAnimation(TranslateTransform.XProperty, null); ((TranslateTransform)title.RenderTransform).X = 0;
        }
        else
        {
            title.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)));
            ((TranslateTransform)title.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-28, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        // le reste (pastilles, logos, couleur d'accent, succès, vidéo…) attend que le défilement se calme : en tournant vite, plus de petits blocages
        if (selTimer == null) { selTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; selTimer.Tick += (_, _) => { selTimer.Stop(); OnSelectedDeferred(); }; }
        selTimer.Stop(); selTimer.Start();
    }

    System.Windows.Threading.DispatcherTimer selTimer; long lastSelAt;

    /// <summary>Pastille « nombre de joueurs » d'après les données IGDB déjà connues ; null s'il n'y en a pas.</summary>
    Border PlayersPill(Game g)
    {
        string t = null;
        if (g.PlayersMax == 1) t = "👤 1";
        else if (g.PlayersMax > 1) t = "👥 1-" + g.PlayersMax;
        else if ((g.ModesBits & (4 | 8 | 16 | 32)) == 0 && (g.ModesBits & 2) != 0) t = "👤 1";
        else if ((g.ModesBits & (4 | 8 | 16 | 32)) != 0) t = "👥 1-2";          // multijoueur sans maximum connu : 2 par défaut
        t ??= g.PlayersChecked ? "👥 ?" : "👥 …";          // toujours une pastille : « ? » si inconnu, « … » pendant la recherche
        var b = Pill(t); b.Tag = "players"; return b;
    }

    /// <summary>Position juste après les pastilles d'information (année, genres, joueurs, région).</summary>
    int InfoEnd()
    {
        int i = 0;
        while (i < pills.Children.Count && pills.Children[i] is Border x && x.Tag is string tg && (tg == "year" || tg == "genre" || tg == "players" || tg == "region")) i++;
        return i;
    }

    void ReplacePlayersPill(Game g)
    {
        var old = pills.Children.OfType<Border>().FirstOrDefault(x => (x.Tag as string) == "players");
        if (old != null) pills.Children.Remove(old);
        var np = PlayersPill(g);
        int at = 0;
        while (at < pills.Children.Count && pills.Children[at] is Border x && x.Tag is string tg && (tg == "year" || tg == "genre")) at++;
        pills.Children.Insert(at, np);
    }

    static readonly Dictionary<int, string> ttbPills = new();

    async Task AddDurationPillAsync(Game g)
    {
        try
        {
            string txt;
            lock (ttbPills) ttbPills.TryGetValue(g.Id, out txt);
            if (txt == null)
            {
                (int Fast, int Normal, int Full)? r = null;
                try { if (main.Igdb.HasIgdb) r = await main.Igdb.TimeToBeatAsync(g.Id); } catch { }
                if (r != null && r.Value.Fast > 1440000) r = null;
                if (r == null) { try { r = await HltbClient.LookupAsync(g.Name); } catch { } }
                int sec = r == null ? 0 : (r.Value.Normal > 0 ? r.Value.Normal : r.Value.Fast > 0 ? r.Value.Fast : r.Value.Full);
                txt = sec <= 0 ? "" : sec < 3600 ? "🏁 " + Math.Max(1, sec / 60) + " min" : "🏁 " + (Math.Round(sec / 3600.0 * 2) / 2).ToString("0.#") + " h";
                lock (ttbPills) ttbPills[g.Id] = txt;
            }
            if (txt.Length == 0 || Selected != g || pills.Children.OfType<Border>().Any(x => (x.Tag as string) == "ttb")) return;
            var b = Pill(txt); b.Tag = "ttb"; pills.Children.Insert(Math.Min(InfoEnd(), pills.Children.Count), b);
        }
        catch { }
    }

    async Task FetchPlayersAsync(Game g, int idx)
    {
        try
        {
            if (main.Igdb.HasIgdb && g.PlayersMax == 0 && !g.ModesChecked)
            {
                var res = await main.Igdb.ModesOfAsync(new[] { g.Id });
                g.ModesChecked = true;
                if (res.TryGetValue(g.Id, out var md)) { if (md.Bits != 0) g.ModesBits = md.Bits; if (md.Max > 0) g.PlayersMax = md.Max; }
            }
            if (g.PlayersMax == 0)          // IGDB n'a pas de nombre : Wikidata, puis la base libretro pour les jeux d'émulateur
            {
                string ck2 = null, rom = null;
                try { if (retro) ck2 = main.EmuConsoleOf(g); rom = main.EmuEntryOf(g)?.Path; } catch { }
                int n = await PlayersLookup.MaxAsync(g.Name, ck2, rom);
                if (n > 0) g.PlayersMax = n;
            }
            g.PlayersChecked = true;
            try { main.LogAdd($"Joueurs « {g.Name} » : max {g.PlayersMax}, modes {g.ModesBits}"); } catch { }
            if (Selected != g) return;
            ReplacePlayersPill(g);
        }
        catch { g.PlayersChecked = true; try { if (Selected == g) ReplacePlayersPill(g); } catch { } }
    }

    readonly HashSet<string> emuInfoTried = new();

    /// <summary>Infos déjà trouvées lors d'un lancement précédent : appliquées tout de suite. Renvoie vrai si le jeu est connu du cache (trouvé, ou introuvable récemment) : inutile de redemander à IGDB.</summary>
    static bool ApplyCachedEmuInfo(Game g)
    {
        try
        {
            var c = EmuInfoCache.Get(g.Name);
            if (c == null) return false;
            if (c.Found)
            {
                if (string.IsNullOrEmpty(g.Released) && c.Released != null) g.Released = c.Released;
                if ((g.Genres == null || g.Genres.Count == 0) && c.Genres.Count > 0) g.Genres = new List<string>(c.Genres);
                if (g.Rating.GetValueOrDefault() <= 0 && c.Rating != null) g.Rating = c.Rating;
                if (c.Bits != 0) g.ModesBits = c.Bits;
                if (c.Max > 0 && g.PlayersMax == 0) g.PlayersMax = c.Max;
                g.ModesChecked = true;
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>Jeu d'émulateur sans date ni genre : IGDB est interrogé par le nom, puis la ligne de pastilles est refaite.</summary>
    async Task FetchEmuInfoAsync(Game g)
    {
        try
        {
            var r = await main.Igdb.InfoByNameAsync(g.Name);
            if (r != null)
            {
                var v = r.Value;
                if (string.IsNullOrEmpty(g.Released) && v.Released != null) g.Released = v.Released;
                if ((g.Genres == null || g.Genres.Count == 0) && v.Genres.Count > 0) g.Genres = v.Genres;
                if (g.Rating.GetValueOrDefault() <= 0 && v.Rating != null) g.Rating = v.Rating;
                if (v.Bits != 0) g.ModesBits = v.Bits;
                if (v.Max > 0) g.PlayersMax = v.Max;
                g.ModesChecked = true;
            }
            try
            {
                var it = new EmuInfoCache.Item { Found = r != null };
                if (r != null) { it.Released = r.Value.Released; it.Genres = r.Value.Genres; it.Rating = r.Value.Rating; it.Bits = r.Value.Bits; it.Max = r.Value.Max; }
                EmuInfoCache.Set(g.Name, it);
            }
            catch { }
            try { main.LogAdd($"Infos « {g.Name} » : " + (r == null ? "introuvable chez IGDB" : $"{r.Value.Released}, {string.Join("/", r.Value.Genres)}, joueurs {r.Value.Max}")); } catch { }
            if (Selected == g) OnSelectedDeferred();
        }
        catch { }
    }

    void OnSelectedDeferred()
    {
        var g = Selected;
        if (g == null) return;
        pills.Children.Clear();
        string ck = null; try { if (retro) ck = main.EmuConsoleOf(g); } catch { }
        bool cachedInfo = false;
        if (string.IsNullOrEmpty(g.Released) && (g.Genres == null || g.Genres.Count == 0)) cachedInfo = ApplyCachedEmuInfo(g);
        if (!cachedInfo && string.IsNullOrEmpty(g.Released) && (g.Genres == null || g.Genres.Count == 0) && main.Igdb.HasIgdb && emuInfoTried.Add(g.Name ?? "")) _ = FetchEmuInfoAsync(g);
        var year = (g.Released ?? "").Length >= 4 ? g.Released.Substring(0, 4) : "";
        if (year != "") { var yb = Pill(year); yb.Tag = "year"; pills.Children.Add(yb); }
        foreach (var gn in g.Genres.Take(2)) { var gb = Pill(Fr.Genre(gn)); gb.Tag = "genre"; pills.Children.Add(gb); }
        var pp = PlayersPill(g); if (pp != null) pills.Children.Add(pp);          // « 1 », « 1-2 », « 1-4 »
        if (ck != null) { try { var rg = main.EmuRegionOf(g); if (rg != null) { var rb = Pill("🌍 " + rg); rb.Tag = "region"; pills.Children.Add(rb); } } catch { } }
        if (g.PlayersMax == 0 && !g.PlayersChecked) _ = FetchPlayersAsync(g, 0);          // jeux d'émulation (pas dans la bibliothèque) : le nombre de joueurs est demandé à IGDB à l'affichage
        if (g.MyRating > 0) pills.Children.Add(Pill("★ " + g.MyRating + " / 5", Color.FromArgb(0x70, 234, 179, 8), Brushes.White));
        else if (g.Rating.GetValueOrDefault() > 0) pills.Children.Add(Pill($"IGDB {g.Rating * 20:0}", Color.FromArgb(0x70, 234, 179, 8)));
        if (!string.IsNullOrEmpty(g.Status))
        {
            Color sc; try { sc = (Color)ColorConverter.ConvertFromString(Statuts.Color(g.Status)); } catch { sc = Colors.Gray; }
            pills.Children.Add(Pill(Statuts.Label(g.Status), Color.FromArgb(0x90, sc.R, sc.G, sc.B)));
        }
        timePill = null; timeGame = g;
        var ptxt = main.PlayTimeText(g); if (ptxt != null) { timePill = Pill("⏱ " + ptxt); pills.Children.Add(timePill); }
        try { var dl = main.DealFor(g); if (dl != null) { var db = Pill("💸 " + dl.Value.Sale + (dl.Value.Savings > 0 ? "  −" + dl.Value.Savings + " %" : "")); db.Tag = "deal"; pills.Children.Add(db); } } catch { }
        ApplyAchPill();
        _ = AddDurationPillAsync(g);          // durée pour finir le jeu (IGDB, puis HowLongToBeat), ajoutée quand elle est connue
        plats.Children.Clear();
        if (ck != null && ConsoleInfo.TryGetValue(ck, out var ci))
        {
            // espace émulation : la photo de la console (PS1 / PS2 / PS3 / Wii) et son nom tiennent lieu de plateforme
            var img = new Image { Height = 96, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.LowQuality);
            plats.Children.Add(img); LoadConsoleImage(ck, img);
            plats.Children.Add(new TextBlock { Text = ci.Name.ToUpperInvariant(), FontSize = 24, FontWeight = FontWeights.Black, FontFamily = new FontFamily("Consolas, Courier New"), Foreground = accentBrush, VerticalAlignment = VerticalAlignment.Center });
        }
        else foreach (var p in g.PlatKeys) { var ic = PlatformIcons.Create(p, 26, Brushes.White); ic.Margin = new Thickness(0, 0, 14, 0); plats.Children.Add(ic); }
        plats.Margin = new Thickness(2, 10, 0, 0); plats.Visibility = Visibility.Collapsed;          // plus de plateformes écrites sous le titre

        bool play = g.LaunchVisibility == Visibility.Visible || (main.Ps3EntryOf(g) != null && main.Rpcs3Ready) || main.EmuEntryOf(g) != null;
        playBtn.Visibility = Visibility.Visible; sheetBtn.Visibility = Visibility.Visible;
        playLabel.Text = play ? "▶   JOUER" : (main.InXboxCloud(g) ? "☁   JOUER VIA LE CLOUD" : "⬇   INSTALLER");

        ApplyArt(g);
        LoadSide(g);
        if (watched != null && watchHandler != null) watched.PropertyChanged -= watchHandler;
        watched = g;
        watchHandler = (_, e) =>
        {
            if (Selected == g && (e.PropertyName == nameof(Game.Cover) || e.PropertyName == nameof(Game.Landscape)))
                Dispatcher.BeginInvoke(() => ApplyArt(g));
        };
        g.PropertyChanged += watchHandler;
    }

    /// <summary>La jaquette d'un jeu vient de changer sur le bureau : les cartes du Big Picture déjà affichées repartent de zéro et reprennent la nouvelle image.</summary>
    internal void CoverChanged(int id)
    {
        try
        {
            var seen = new HashSet<Game>();
            foreach (var x in current.ToList())
            {
                if (x == null || x.Id != id || !seen.Add(x)) continue;
                x.Cover = null; x.Landscape = null; x.CoverChecked = false;
                MetaOverrides.Apply(x);
                main.StartCoverFor(x, CancellationToken.None);
            }
            var sel = Selected;
            if (sel != null && sel.Id == id) ApplyArt(sel);
        }
        catch { }
    }

    void ApplyArt(Game g)
    {
        SetBackground((ImageSource)g.Landscape);
        if (g.Cover != null) SetAccent(Dominant(g.Cover));
        else if (g.Landscape != null) SetAccent(Dominant(g.Landscape));
    }

    void Activate_Selected()
    {
        var g = Selected;
        if (g == null) return;
        if (main.LaunchGame(g)) return;
        if (main.InXboxCloud(g)) { main.EnableExternalPad(180); main.PlayXboxCloud(g); return; }
        if (main.InXboxPc(g)) { main.InstallXbox(g); return; }          // Xbox PC sans cloud : page d'installation dans l'app Xbox          // Xbox PC non installé : streaming Xbox Cloud Gaming
        // pas installé : si le jeu n'est possédé que sur Steam, on l'installe directement dans Steam ; sinon la fiche propose une plateforme par bouton
        var pcStores = main.CollectionsData.Collections.Where(c => c.Games.Any(x => x.Id == g.Id)).Select(c => c.Name.Trim())
            .Where(n => MainWindow.FamilyOf(n) == "PC").Distinct().ToList();
        bool steamOnly = pcStores.Count == 0 ? g.SteamApp > 0 : pcStores.All(n => n.Contains("Steam", StringComparison.OrdinalIgnoreCase));
        if (steamOnly && (g.SteamApp > 0 || pcStores.Count > 0)) main.InstallInSteam(g, this);
        else if (pcStores.Count > 0 && pcStores.All(n => n.Contains("Epic", StringComparison.OrdinalIgnoreCase)) && main.LegendaryInstall(g)) { }      // seulement sur Epic : Legendary
        else if (pcStores.Count > 0 && pcStores.All(n => n.Contains("Amazon", StringComparison.OrdinalIgnoreCase)) && main.NileInstall(g)) { }          // seulement sur Amazon : Nile
        else if (pcStores.Count > 0 && pcStores.All(n => n.Contains("GOG", StringComparison.OrdinalIgnoreCase)) && main.GogInstall(g)) { }              // seulement sur GOG : gogdl
        else OpenSheet();
    }

    void OpenSheet(Game over = null)
    {
        var g = over ?? Selected;
        if (g == null || sheet != null) return;
        StopTrailer();
        sheet = new BigSheet(main, this, g, accent, CloseSheet,
            () => LibGames().OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            gg =>
            {
                CloseSheet();
                int ix = current.FindIndex(x => x.Id == gg.Id);
                if (ix < 0) { SelectTab(0); ix = current.FindIndex(x => x.Id == gg.Id); }
                if (ix >= 0) { shelf.SelectedIndex = ix; OpenSheet(); }
                else OpenSheet(gg);          // jeu similaire hors bibliothèque : sa fiche s'ouvre quand même dans le Big Picture (manette)
            });
        sheet.Edited = () => { var id = sheet?.GameId ?? 0; CloseSheet(); SelectTab(tab, true); int ix = current.FindIndex(x => x.Id == id); if (ix >= 0) shelf.SelectedIndex = ix; OpenSheet(); };
        sheet.VideoStarted = () => { try { music?.Pause(); } catch { } };
        sheet.VideoStopped = () => { try { if (!muted) music?.Play(); } catch { } };
        Panel.SetZIndex(sheet, 50);
        rootGrid.Children.Add(sheet);
        shelf.Focusable = false; Keyboard.ClearFocus(); Focus();      // la rangée derrière ne garde pas le focus clavier
    }

    /// <summary>Retour dans la fiche : ferme d'abord la vidéo en cours, sinon la fiche.</summary>
    void SheetBack() { if (sheet != null && sheet.StopInline()) return; CloseSheet(); }

    void CloseSheet()
    {
        if (sheet == null) return;
        rootGrid.Children.Remove(sheet); sheet = null;
        shelf.Focusable = true;
        Focus();
    }

    // ---------------------------------------------------------------- clavier / manette
    // ---- navigation manette/clavier entre les zones : rangée de jaquettes (0), boutons Jouer / Fiche (1), catégories (2)
    int zone, btnIx; Border glassBar;
    static readonly Brush FocusBrush = Brushes.White;
    Brush sheetBorderBase;

    void ApplyZone()
    {
        BigSound.Move();
        sheetBorderBase ??= sheetBtn.BorderBrush;
        if (musicChip != null) { musicChip.BorderBrush = zone == 3 ? FocusBrush : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)); musicChip.BorderThickness = new Thickness(zone == 3 ? 3 : 1); }
        bool b = zone == 1;
        playBtn.BorderBrush = b && btnIx == 0 ? FocusBrush : Brushes.Transparent; playBtn.BorderThickness = new Thickness(3);
        sheetBtn.BorderBrush = b && btnIx == 1 ? FocusBrush : sheetBorderBase; sheetBtn.BorderThickness = new Thickness(b && btnIx == 1 ? 3 : 1);
        ApplyChipFocus();
        if (glassBar != null)
        {
            glassBar.BorderBrush = zone == 2 ? FocusBrush : new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255));
            glassBar.BorderThickness = new Thickness(zone == 2 ? 3 : 1);
        }
    }

    void PadDir(int dx, int dy)
    {
        if (musicOpen) { if (dy != 0) MusicMove(dy); return; }          // liste de musiques ouverte : haut / bas choisissent
        if (gridMode && zone == 0 && dy != 0 && current.Count > 0 && sheet == null)
        {
            int cols = GridCols(), t = shelf.SelectedIndex + dy * cols;
            if (t >= 0 && t < current.Count) { shelf.SelectedIndex = t; return; }
            if (dy > 0) { shelf.SelectedIndex = current.Count - 1; return; }          // dernière ligne : on va à la dernière jaquette
        }
        if (dy != 0)
        {
            int maxZ = playlist.Count > 0 ? 3 : 2;
            if (zone == 4) { if (dy > 0) zone = maxZ; ApplyZone(); return; }          // coin du haut (contacts, notifications, captures, bureau) : bas = retour aux catégories
            if (zone == maxZ && dy < 0) { zone = 4; ApplyZone(); return; }          // haut depuis les catégories : on monte aux pastilles du coin
            zone = Math.Clamp(zone - dy, 0, maxZ);
            if (zone == 1 && !main.Cfg.BigDeck) zone = Math.Clamp(zone - dy, 0, maxZ);          // la zone des boutons n'existe qu'en style Steam Deck : sinon on la saute
            ApplyZone(); return;
        }
        if (zone == 4) { chipIx = Math.Clamp(chipIx + dx, 0, TopPadChips().Count - 1); ApplyZone(); return; }
        if (zone == 3) { PlayIndex(track + dx); return; }               // ◀ ▶ : musique précédente / suivante
        if (zone == 0) Move(dx);
        else if (zone == 1) { btnIx = Math.Clamp(btnIx + dx, 0, 1); ApplyZone(); }
        else SelectTab(tab + dx);
    }

    void ActivateZone()
    {
        if (musicOpen) { PlayIndex(musicCur); return; }
        if (zone == 4) { ActivateTopChip(); return; }
        if (zone == 3) { ToggleMusicList(); return; }
        if (zone == 0) OpenSheet();                          // jaquette : on entre d'abord dans la fiche du jeu (Jouer / Installer s'y trouvent)
        else if (zone == 1 && btnIx == 0) Activate_Selected();
        else if (zone == 1) OpenSheet();
        else { zone = 0; ApplyZone(); }
    }

    void Move(int d)
    {
        if (current.Count == 0) return;
        shelf.SelectedIndex = Math.Clamp(shelf.SelectedIndex + d, 0, current.Count - 1);
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (SteamDialogPad.Active) { e.Handled = true; return; }      // boîte « Installer » ouverte (ou à peine fermée) : un Échap venu d'un logiciel de manette ne doit pas fermer le Big Picture
        if (introOn) { SkipIntro(); e.Handled = true; return; }
        if (entryOn) { EntryKey(e.Key); e.Handled = true; return; }
        if (capsOn && sheet == null)
        {
            switch (e.Key)
            {
                case Key.Escape: case Key.F7: CapsBack(); break;
                case Key.Left: CapsMove(-1, 0); break;
                case Key.Right: CapsMove(1, 0); break;
                case Key.Up: CapsMove(0, -1); break;
                case Key.Down: CapsMove(0, 1); break;
                case Key.Enter: CapsActivate(); break;
                case Key.Delete: CapsDelete(); break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (contactsOn && sheet == null)
        {
            switch (e.Key)
            {
                case Key.Escape: case Key.F6: CloseContactsPanel(); break;
                case Key.Up: ContactsMove(-1); break;
                case Key.Down: ContactsMove(1); break;
                case Key.Enter: ContactsActivate(); break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (filterOn && sheet == null)
        {
            switch (e.Key)
            {
                case Key.Escape: case Key.Enter: case Key.F4: CloseFilter(); break;
                case Key.Up: FilterMove(-1); break;
                case Key.Down: FilterMove(1); break;
                case Key.Left: FilterChange(-1); break;
                case Key.Right: FilterChange(1); break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (sheet == null && e.Key == Key.F4) { ToggleFilter(); e.Handled = true; return; }
        if (sheet == null && e.Key == Key.F6) { OpenChipContacts(); e.Handled = true; return; }
        if (sheet == null && e.Key == Key.F7) { OpenChipCaptures(); e.Handled = true; return; }
        if (searchOn && sheet == null)
        {
            switch (e.Key)
            {
                case Key.Escape: searchQ = ""; CloseSearch(); SelectTab(tab, true); break;
                case Key.Enter: CloseSearch(); break;
                case Key.Back: if (searchQ.Length > 0) SetQuery(searchQ.Substring(0, searchQ.Length - 1)); break;
                case Key.F3: CloseSearch(); break;
                case Key.Left: KbMove(-1, 0); break;
                case Key.Right: KbMove(1, 0); break;
                case Key.Up: KbMove(0, -1); break;
                case Key.Down: KbMove(0, 1); break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (sheet == null && (e.Key == Key.F3 || (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0))) { ToggleSearch(); e.Handled = true; return; }
        if (trailerPlaying && !trailerAuto && sheet == null && (e.Key == Key.Escape || e.Key == Key.Back)) { StopTrailer(); e.Handled = true; return; }
        if (sheet != null)
        {
            switch (e.Key)
            {
                case Key.Escape: case Key.Back: case Key.I: SheetBack(); break;
                case Key.Enter: case Key.Space: sheet.Activate(); break;
                case Key.Left: sheet.Nav(-1, 0); break;
                case Key.Right: sheet.Nav(1, 0); break;
                case Key.Up: sheet.Nav(0, -1); break;
                case Key.Down: sheet.Nav(0, 1); break;
                case Key.PageUp: sheet.ScrollBy(-500); break;
                case Key.PageDown: sheet.ScrollBy(500); break;
                case Key.V: sheet.PlayVideo(); break;
                case Key.M: ToggleMute(); break;
                default: return;
            }
            e.Handled = true; return;
        }
        switch (e.Key)
        {
            case Key.Escape: if (musicOpen) CloseMusicList(); else if (CanEntry()) ShowEntry(); else Close(); break;
            case Key.P: ToggleMusicList(); break;
            case Key.Space when zone == 3 && !musicOpen: TogglePause(); break;
            case Key.Left: PadDir(-1, 0); break;
            case Key.Right: PadDir(1, 0); break;
            case Key.Up: PadDir(0, -1); break;
            case Key.Down: PadDir(0, 1); break;
            case Key.Home: Move(-100000); break;
            case Key.End: Move(100000); break;
            case Key.Enter: case Key.Space: ActivateZone(); break;
            case Key.I: OpenSheet(); break;
            case Key.V: PlayTrailer(); break;
            case Key.M: ToggleMute(); break;
            case Key.Q: case Key.PageUp: SelectTab(tab - 1); break;
            case Key.G: ToggleGroup(); break;
            case Key.T: ToggleGrid(); break;
            case Key.F11: ToggleWindowMode(); break;
            case Key.F8: ToggleDeck(); break;
            case Key.E: case Key.PageDown: case Key.Tab: SelectTab(tab + 1); break;
            default: return;
        }
        e.Handled = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XInputGetState14(uint user, out XState state);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint XInputGetState910(uint user, out XState state);
    [StructLayout(LayoutKind.Sequential)] struct XBattery { public byte Type; public byte Level; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint XBat14(uint user, byte devType, out XBattery info);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint XBat910(uint user, byte devType, out XBattery info);
    int batTick = 1000, focusTick; uint padUser; uint padUserShown = 99;
    bool useOld;
    string padName, padKey;
    bool padWas; string padNamesShown = "", padLblPrev;

    /// <summary>Nom de la manette utilisée (pour la notification de changement).</summary>
    string PadLabel() => padKind == "wiin" ? "Wiimote + Nunchuk" : padKind == "wii" ? "Wiimote" : padName ?? (padKind == "shield" ? "Manette SHIELD" : "Manette");

    /// <summary>Courte notification centrée en bas (2 s) quand on change de manette.</summary>
    void PadToast(string text)
    {
        try
        {
            if (fRootGrid == null) return;
            var t = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(22, 9, 22, 9), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 96), IsHitTestVisible = false,
                Background = new SolidColorBrush(Color.FromArgb(0xDD, 20, 24, 36)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
            Panel.SetZIndex(t, 90); fRootGrid.Children.Add(t);
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(1700) };
            fade.Completed += (_, _) => fRootGrid.Children.Remove(t);
            t.BeginAnimation(OpacityProperty, fade);
        }
        catch { }
    }

    uint XInputGetState(uint user, out XState st)
    {
        try { return useOld ? XInputGetState910(user, out st) : XInputGetState14(user, out st); }
        catch (DllNotFoundException) { if (useOld) throw; useOld = true; return XInputGetState910(user, out st); }
    }

    // ---- repli pour les manettes génériques (Ace Gamer, 8BitDo en mode D…) vues par Windows comme un joystick classique
    [StructLayout(LayoutKind.Sequential)] struct JoyEx { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, POV, Res1, Res2; }
    [DllImport("winmm.dll")] static extern uint joyGetPosEx(uint id, ref JoyEx info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct JoyCaps
    {
        public ushort Mid, Pid; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint XMin, XMax, YMin, YMax, ZMin, ZMax, NumButtons, PeriodMin, PeriodMax, RMin, RMax, UMin, UMax, VMin, VMax, Caps, MaxAxes, NumAxes, MaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string OemVxD;
    }
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint joyGetDevCapsW(UIntPtr id, out JoyCaps caps, uint size);
    static bool IsShield(uint id)
    {
        try { return joyGetDevCapsW((UIntPtr)id, out var c, (uint)Marshal.SizeOf<JoyCaps>()) == 0 && c.Mid == 0x0955; }      // 0x0955 = NVIDIA (manette SHIELD)
        catch { return false; }
    }

    bool JoyFallback(out XState st)
    {
        st = default;
        for (uint id = 0; id < 8; id++)
        {
            var ji = new JoyEx { Size = (uint)Marshal.SizeOf<JoyEx>(), Flags = 0xFF };
            try { if (joyGetPosEx(id, ref ji) != 0) continue; } catch { return false; }
            ushort b = 0; uint bt = ji.Buttons;
            if (IsShield(id))
            {
                // manette NVIDIA SHIELD (Bluetooth / USB) : boutons dans l'ordre Xbox A B X Y LB RB Vue Menu L3 R3
                if ((bt & 1) != 0) b |= 0x1000; if ((bt & 2) != 0) b |= 0x2000; if ((bt & 4) != 0) b |= 0x4000; if ((bt & 8) != 0) b |= 0x8000;
                if ((bt & 16) != 0) b |= 0x100; if ((bt & 32) != 0) b |= 0x200;
                if ((bt & 64) != 0) b |= 0x20; if ((bt & 128) != 0) b |= 0x10; if ((bt & 256) != 0) b |= 0x40; if ((bt & 512) != 0) b |= 0x80;
                if (ji.U > 50000 || (bt & 1024) != 0) st.LT = 255; if (ji.V > 50000 || (bt & 2048) != 0) st.RT = 255;      // gâchettes analogiques (axes U / V)
                uint sp = ji.POV & 0xFFFF;
                if (sp != 0xFFFF && sp <= 36000)
                {
                    if (sp >= 31500 || sp <= 4500) b |= 0x1;
                    if (sp >= 4500 && sp <= 13500) b |= 0x8;
                    if (sp >= 13500 && sp <= 22500) b |= 0x2;
                    if (sp >= 22500 && sp <= 31500) b |= 0x4;
                }
                st.LX = (short)Math.Clamp((int)ji.X - 32767, -32767, 32767);
                st.LY = (short)Math.Clamp(32767 - (int)ji.Y, -32767, 32767);
                st.RX = (short)Math.Clamp((int)ji.Z - 32767, -32767, 32767);
                st.RY = (short)Math.Clamp(32767 - (int)ji.R, -32767, 32767);
                st.Buttons = b;
                return true;
            }
            // disposition la plus courante : 1 X, 2 A, 3 B, 4 Y, 5 LB, 6 RB, 7 LT, 8 RT, 9 Vue, 10 Menu, 11 L3, 12 R3
            if ((bt & 1) != 0) b |= 0x4000; if ((bt & 2) != 0) b |= 0x1000; if ((bt & 4) != 0) b |= 0x2000; if ((bt & 8) != 0) b |= 0x8000;
            if ((bt & 16) != 0) b |= 0x100; if ((bt & 32) != 0) b |= 0x200;
            if ((bt & 64) != 0) st.LT = 255; if ((bt & 128) != 0) st.RT = 255;
            if ((bt & 256) != 0) b |= 0x20; if ((bt & 512) != 0) b |= 0x10; if ((bt & 1024) != 0) b |= 0x40; if ((bt & 2048) != 0) b |= 0x80;
            uint pov = ji.POV & 0xFFFF;
            if (pov != 0xFFFF && pov <= 36000)
            {
                if (pov >= 31500 || pov <= 4500) b |= 0x1;
                if (pov >= 4500 && pov <= 13500) b |= 0x8;
                if (pov >= 13500 && pov <= 22500) b |= 0x2;
                if (pov >= 22500 && pov <= 31500) b |= 0x4;
            }
            st.LX = (short)Math.Clamp((int)ji.X - 32767, -32767, 32767);
            st.LY = (short)Math.Clamp(32767 - (int)ji.Y, -32767, 32767);
            st.Buttons = b;
            return true;
        }
        return false;
    }

    void PollPad()
    {
        if (SteamDialogPad.Active) return;      // la manette pilote la boîte « Installer » de Steam
        if (main.AnyEmulatorRunning()) { lastButtons = 0; return; }      // jeu d'émulation en cours : la manette est à l'émulateur, le Big Picture ne bouge plus derrière
        try
        {
            // n'importe laquelle des 4 manettes : celle qui est utilisée en ce moment pilote le Big Picture (sinon la dernière utilisée)
            XState st = default; bool found = false, active = false;
            XState first = default, keep = default; uint firstU = 0; bool haveFirst = false, haveKeep = false;
            long xiNow = Environment.TickCount64; bool xiRescan = xiNow >= xiScanAt; if (xiRescan) xiScanAt = xiNow + 2000;          // les emplacements vides coûtent cher : on ne les interroge que toutes les 2 s
            for (uint u = 0; u < 4; u++)
            {
                if (!xiRescan && (xiMask & (1u << (int)u)) == 0) continue;
                if (XInputGetState(u, out var cs) != 0) { xiMask &= ~(1u << (int)u); continue; }
                xiMask |= 1u << (int)u;
                if (!haveFirst) { first = cs; firstU = u; haveFirst = true; }
                if (u == padUser) { keep = cs; haveKeep = true; }
                bool act = cs.Buttons != 0 || cs.LT > 120 || cs.RT > 120 || Math.Abs((int)cs.LX) > 14000 || Math.Abs((int)cs.LY) > 14000 || Math.Abs((int)cs.RX) > 12000 || Math.Abs((int)cs.RY) > 12000;
                if (!active && act) { st = cs; padUser = u; active = true; found = true; }
            }
            if (!active) { if (haveKeep) { st = keep; found = true; } else if (haveFirst) { st = first; padUser = firstU; found = true; } }
            string kind = found ? "xbox" : "";
            if (!found && WiimotePad.TryGet(out var wb, out _)) { if (WiimotePad.PointerActive && !WiimotePad.ZHeld) wb = (ushort)(wb & ~0x1000); wiiUsed = true; kind = WiimotePad.Nunchuk ? "wiin" : "wii"; wb = WiiToBig(wb); st = default; st.Buttons = wb; found = true; }          // pointeur actif : A sert de clic (WiimotePointerStep), pas de validation en double      // Wiimote (Bluetooth)      // manette « DirectInput » (génériques, sans-fil…) : convertie en boutons Xbox
            bool joyScan = joyHad || Environment.TickCount64 >= joyScanAt;          // sans manette générique : on ne les cherche que deux fois par seconde (moins de travail à chaque tic)
            if (!found && joyScan && JoyFallback(out st)) { found = true; kind = "generic"; }
            if (!found && joyScan && RawPad.TryGet(out var rb, out var rlx, out var rly, out var rrx, out var rry, out var rlt, out var rrt))      // manette HID moderne (NVIDIA SHIELD...)
            { st = default; st.Buttons = rb; st.LX = rlx; st.LY = rly; st.RX = rrx; st.RY = rry; st.LT = rlt; st.RT = rrt; found = true; kind = "shield"; }
            if (!found && joyScan && ShieldBridge.TryGetState(out var sb, out var slt, out var srt, out var slx, out var sly, out var srx, out var sry)) { st = default; st.Buttons = sb; st.LT = slt; st.RT = srt; st.LX = slx; st.LY = sly; st.RX = srx; st.RY = sry; found = true;  kind = "shield"; }      // manette SHIELD lue directement (sans ViGEmBus)
            if (found && (kind == "generic" || kind == "shield")) joyHad = true; else { joyHad = false; joyScanAt = Environment.TickCount64 + 500; }
            if (found && kind == "xbox" && padUser != padUserShown) padWas = !found;          // une autre manette prend la main : boutons et nom suivent celle qu'on utilise
            if (found != padWas || kind != padKind)
            {
                padWas = found; padKind = kind;
                padUserShown = padUser; int xiCnt = 0, xiRank = 0; for (int q = 0; q < 4; q++) if ((xiMask & (1u << q)) != 0) { if (q < (int)padUser) xiRank++; xiCnt++; }
                padName = found && kind is "xbox" or "generic" or "shield" ? main.FirstPadModel(xiRank, xiCnt) : null;      // modèle de la manette utilisée (affiché en bas)
                padKey = found ? main.FirstPadKey(xiRank, xiCnt) : null; if (found && kind is "xbox" or "generic" or "shield") { var nm = MainWindow.Bt8BitDoName().Length > 0 ? "" : PadProfiles.Get(padKey).Name; if (nm.Length > 0) padName = nm; }      // référence + nom retenus dans Paramètres > Contrôleurs
                BuildHints(found);
                string padLbl = PadLabel();
                if (found && padLblPrev != null && padLblPrev != padLbl) PadToast("🎮  " + padLbl);          // une autre manette prend la main : courte notification
                padLblPrev = found ? padLbl : padLblPrev;
            }
            if (found && xiRescan && !padKind.StartsWith("wii") && string.Join(" · ", main.PadNamesConnected()) != padNamesShown) BuildHints(found);          // une autre manette vient d'être branchée ou éteinte : la vignette mauve est mise à jour
            if (!found) { lastButtons = 0; return; }
            if (!IsActive)
            {
                lastButtons = st.Buttons;
                if (++focusTick % 10 == 0 && main.BpShouldTakeFocus()) { Activate(); Focus(); SteamDialogPad.ForceForeground(new System.Windows.Interop.WindowInteropHelper(this).Handle); }      // plus aucun jeu au premier plan : on reprend la main
                return;
            }
            ushort b = st.Buttons;
            if (sheet == null) { if (st.LX < -14000) b |= 0x4; else if (st.LX > 14000) b |= 0x8; }
            if (sheet == null) { if (st.LY > 14000) b |= 0x1; else if (st.LY < -14000) b |= 0x2; }
            bool both = st.LT > 120 && st.RT > 120;                              // LT + RT ensemble : rangée / grille
            if (both && !lastBoth && sheet == null && !introOn) ToggleGrid();
            lastBoth = both;
            if (st.LT > 120 && !both) b |= 0x100; if (st.RT > 120 && !both) b |= 0x200;           // gâchettes = LB / RB
            ushort pressed = (ushort)(b & ~lastButtons);
            if (!introOn)
            {
                if ((b & 0x300) == 0x300 && (pressed & 0x300) != 0 && !both) { lastButtons = b; if (contactsOn) CloseContactsPanel(); else ToggleContactsPanel(); return; }          // LB + RB ensemble : contacts, depuis n'importe quel écran
                if (contactsOn)          // liste des contacts ouverte : ▲▼ choisir, A écrire, B / Menu fermer (prioritaire sur tout le reste)
                {
                    ushort cb = b; if (st.LY > 14000) cb |= 0x1; else if (st.LY < -14000) cb |= 0x2;
                    ushort cp = (ushort)(cb & ~cLastNav); cLastNav = cb;
                    lastButtons = b;
                    if ((cp & 0x1) != 0) ContactsMove(-1);
                    if ((cp & 0x2) != 0) ContactsMove(1);
                    if ((pressed & 0x1000) != 0) ContactsActivate();
                    if ((pressed & 0x2000) != 0 || (pressed & 0x10) != 0) CloseContactsPanel();
                    return;
                }
            }
            if (introOn) { if (pressed != 0) SkipIntro(); lastButtons = b; return; }
            if (entryOn) { lastButtons = b; EntryPad(pressed); return; }
            if (sheet != null)
            {
                // stick gauche / croix : on se déplace d'un élément à l'autre ; stick droit : on fait défiler
                ushort nb = (ushort)(b & 0xF);
                if (st.LX < -14000) nb |= 0x4; else if (st.LX > 14000) nb |= 0x8;
                if (st.LY > 14000) nb |= 0x1; else if (st.LY < -14000) nb |= 0x2;
                ushort npressed = (ushort)(nb & ~lastNav);
                bool nrep = false;
                if (nb != 0 && nb == lastNav) { navHold++; nrep = navHold > 8 && navHold % 3 == 0; } else navHold = 0;
                lastNav = nb;
                ushort act = (ushort)(npressed | (nrep ? nb : 0));
                if ((act & 0x4) != 0) sheet.Nav(-1, 0);
                if ((act & 0x8) != 0) sheet.Nav(1, 0);
                if ((act & 0x1) != 0) sheet.Nav(0, -1);
                if ((act & 0x2) != 0) sheet.Nav(0, 1);
                if (Math.Abs((int)st.RY) > 12000) sheet.ScrollBy(-st.RY / 32767.0 * 40);
                lastButtons = b;
                if ((pressed & 0x1000) != 0) sheet.Activate();
                if ((pressed & 0x2000) != 0) SheetBack();
                if ((pressed & 0x8000) != 0) sheet.EditMeta();             // Y : éditer les métadonnées
                if ((pressed & 0x4000) != 0) sheet.PlayVideo();
                return;
            }
            bool repeat = false;
            if ((b & 0xC) != 0 && b == lastButtons) { holdTicks++; repeat = holdTicks > 5 && (holdTicks < 12 ? holdTicks % 2 == 0 : true); } else holdTicks = 0;          // maintenu : répétition de plus en plus rapide
            lastButtons = b;
            if ((b & 0x30) != 0 && (Math.Abs((int)st.RX) > 20000 || Math.Abs((int)st.RY) > 20000)) return;      // Menu + stick droit poussé : changement d'écran (géré par Sanctuary), rien d'autre ici
            if (capsOn)          // captures ouvertes : ◀▶▲▼ choisir, A agrandir, X supprimer, B retour
            {
                if ((pressed & 0x4) != 0 || (repeat && (b & 0x4) != 0)) CapsMove(-1, 0);
                if ((pressed & 0x8) != 0 || (repeat && (b & 0x8) != 0)) CapsMove(1, 0);
                if ((pressed & 0x1) != 0 || (repeat && (b & 0x1) != 0)) CapsMove(0, -1);
                if ((pressed & 0x2) != 0 || (repeat && (b & 0x2) != 0)) CapsMove(0, 1);
                if ((pressed & 0x1000) != 0) CapsActivate();
                if ((pressed & 0x4000) != 0) CapsDelete();
                if ((pressed & 0x2000) != 0 || (pressed & 0x10) != 0) CapsBack();
                return;
            }
            if (contactsOn)          // liste des contacts ouverte : ▲▼ choisir, A écrire, B / Menu fermer
            {
                if ((pressed & 0x1) != 0 || (repeat && (b & 0x1) != 0)) ContactsMove(-1);
                if ((pressed & 0x2) != 0 || (repeat && (b & 0x2) != 0)) ContactsMove(1);
                if ((pressed & 0x1000) != 0) ContactsActivate();
                if ((pressed & 0x2000) != 0 || (pressed & 0x10) != 0) CloseContactsPanel();
                return;
            }
            if ((pressed & 0x20) != 0) { if (filterOn) CloseFilter(); ToggleSearch(); return; }          // Vue : rechercher
            if ((pressed & 0x40) != 0) { ToggleFilter(); return; }                                      // L3 : filtres
            if (filterOn)
            {
                if ((pressed & 0x4) != 0 || (repeat && (b & 0x4) != 0)) FilterChange(-1);
                if ((pressed & 0x8) != 0 || (repeat && (b & 0x8) != 0)) FilterChange(1);
                if ((pressed & 0x1) != 0) FilterMove(-1);
                if ((pressed & 0x2) != 0) FilterMove(1);
                if ((pressed & 0x1000) != 0) { fRow = ResetRow; FilterChange(1); }                              // A : réinitialiser
                if ((pressed & 0x2000) != 0 || (pressed & 0x10) != 0) CloseFilter();                      // B / Menu : fermer
                return;
            }
            if (searchOn)
            {
                if ((pressed & 0x4) != 0 || (repeat && (b & 0x4) != 0)) KbMove(-1, 0);
                if ((pressed & 0x8) != 0 || (repeat && (b & 0x8) != 0)) KbMove(1, 0);
                if ((pressed & 0x1) != 0) KbMove(0, -1);
                if ((pressed & 0x2) != 0) KbMove(0, 1);
                if ((pressed & 0x1000) != 0) PressKey();
                if ((pressed & 0x4000) != 0 && searchQ.Length > 0) SetQuery(searchQ.Substring(0, searchQ.Length - 1));      // X : effacer une lettre
                if ((pressed & 0x8000) != 0) SetQuery(searchQ + " ");                                                         // Y : espace
                if ((pressed & 0x2000) != 0 || (pressed & 0x10) != 0) CloseSearch();                                         // B / Menu : fermer et voir les résultats
                return;
            }
            if ((pressed & 0x4) != 0 || (repeat && (b & 0x4) != 0)) PadDir(-1, 0);
            if ((pressed & 0x8) != 0 || (repeat && (b & 0x8) != 0)) PadDir(1, 0);
            if ((pressed & 0x1) != 0) PadDir(0, -1);
            if ((pressed & 0x2) != 0) PadDir(0, 1);
            if ((pressed & 0x1000) != 0) ActivateZone();     // A
            if ((pressed & 0x2000) != 0) { if (musicOpen) CloseMusicList(); else if (trailerPlaying && !trailerAuto) StopTrailer(); else if (searchQ.Length > 0) ClearSearch(); else if (zone != 0) { zone = 0; ApplyZone(); } else if (CanEntry()) ShowEntry(); else Close(); }   // B : arrête la bande-annonce, sinon quitte
            if ((pressed & 0x10) != 0 && !ShieldBridge.Active) PlayTrailer();             // Menu : bande-annonce (pas sur la manette SHIELD : Start ne coupe plus la musique)
            if ((pressed & 0x8000) != 0) { if (zone == 3 || musicOpen) TogglePause(); else { OpenSheet(); sheet?.EditMeta(); } }             // Y : pause / lecture de la musique dans la zone playlist, sinon fiche
            if ((pressed & 0x4000) != 0) ToggleMute();            // X : couper / remettre la musique
            if ((pressed & 0x80) != 0) ToggleGroup();             // R3 : Jeux PC / Émulation
            if ((pressed & 0x400) != 0) GroupStep(-1);            // Wiimote − : groupe précédent
            if ((pressed & 0x800) != 0) GroupStep(1);             // Wiimote + : groupe suivant
            if ((pressed & 0x100) != 0) SelectTab(tab - 1);       // LB
            if ((pressed & 0x200) != 0) SelectTab(tab + 1);       // RB
        }
        catch (DllNotFoundException) { pad.Stop(); }
        catch { }
    }
}
