using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Section « EA App » des Paramètres : statut de détection, nombre de jeux, ouverture de l'application (pas d'outil libre pour EA).</summary>
public partial class MainWindow
{
    static string FindEaApp()
    {
        var pf = new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") };
        foreach (var p in pf)
        {
            if (string.IsNullOrEmpty(p)) continue;
            foreach (var rel in new[] { @"Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe", @"EA\EA Desktop\EA Desktop\EADesktop.exe", @"Origin\Origin.exe" })
            { var f = Path.Combine(p, rel); if (File.Exists(f)) return f; }
        }
        return null;
    }

    void EaLabel_Loaded(object sender, RoutedEventArgs e) => _ = EaRefreshAsync();

    async Task EaRefreshAsync()
    {
        try
        {
            var app = await Task.Run(FindEaApp);
            var sc = await ScanLaunchers();
            int installed = sc.Other.Count(o => o.Store == "EA");
            int inCol = colStore.Collections.Where(c => c.Name.Trim().Equals("EA App", StringComparison.OrdinalIgnoreCase)).Sum(c => c.Games.Count);
            var txt = (app != null ? "✔ Application EA détectée" : "Application EA non trouvée") + $"  ·  {inCol} jeu{(inCol > 1 ? "x" : "")} dans ta bibliothèque, {installed} installé{(installed > 1 ? "s" : "")}";
            await Dispatcher.InvokeAsync(() => EaLabel.Text = txt);
        }
        catch { }
    }



    // ------------------------------------------------------------------ bibliothèque EA automatique (connexion dans Sanctuary, API du compte EA)
    const string EaAuthUrl = "https://accounts.ea.com/connect/auth?client_id=ORIGIN_JS_SDK&response_type=token&redirect_uri=nucleus:rest&locale=fr_FR";
    static string EaLibFile => System.IO.Path.Combine(Paths.Data, "ea_library.json");
    static readonly System.Net.Http.HttpClient eaHttp = new();


    internal async Task SyncEaAsync(bool quiet, bool interactive = false)
    {
        try
        {
            if (!interactive && !Directory.Exists(System.IO.Path.Combine(Paths.Data, "ea_web"))) return;       // jamais connecté : rien à faire
            if (!quiet) SetStatus("EA : lecture de ta bibliothèque…");
            var owned = await EaConnectAsync(interactive);
            if (owned == null || owned.Count == 0) { if (!quiet) SetStatus("EA : pas connecté — utilise « Connexion EA » dans Paramètres."); return; }
            var games = owned.Select(o => o.Title).Where(t => !string.IsNullOrWhiteSpace(t) && !IsJunkName(t)).Select(t => t.Trim()).Distinct().ToList();
            LogAdd($"EA : {games.Count} jeu(x) possédé(s) lus sur ton compte.");
            AddEaGames(games, quiet);
        }
        catch (Exception ex) { LogAdd("EA : " + ex.Message); }
    }

    void AddEaGames(List<string> names, bool quiet, string coll = "EA App")
    {
        if (!quiet)
        {
            // choix explicite de l'utilisateur : si le jeu avait été exclu un jour, il est de nouveau autorisé (sinon il apparaît puis disparaît)
            var wanted = new HashSet<string>(names.Select(NormName));
            if (cfg.Excluded.RemoveAll(x => wanted.Contains(NormName(x))) > 0) cfg.Save();
        }
        var excl = ExcludedSet();
        int added = 0;
        lock (lib.Lock)
        {
            var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
            foreach (var t in names)
            {
                var n = NormName(t);
                if (n.Length == 0 || excl.Contains(n) || !have.Add(n)) continue;
                var id = LocalId(t);
                if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                lib.Games[id.ToString()] = new Game { Id = id, Name = t, Slug = "loc-" + Math.Abs(id), Status = "owned", Added = Fr.Now + added, Platforms = new List<string> { "PC" } };
                added++;
            }
        }
        if (added > 0) lib.Save();
        var c = NewCollection(coll);
        if (c != null) { var byName = ByName(); BulkAddToCollection(c, names.Select(t => byName.GetValueOrDefault(NormName(t))).Where(g => g != null)); }
        if (added > 0) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
        if (!quiet || added > 0) SetStatus($"✔ {coll} : {names.Count} jeux lus, {added} ajouté{(added > 1 ? "s" : "")}.");
        _ = EaRefreshAsync();
    }

    void EaLogin_Click(object sender, RoutedEventArgs e) => _ = SyncEaAsync(false, true);

    // ------------------------------------------------------------------ section « Ubisoft Connect » des Paramètres
    static string FindUbiApp()
    {
        foreach (var p in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") })
        {
            if (string.IsNullOrEmpty(p)) continue;
            var f = Path.Combine(p, @"Ubisoft\Ubisoft Game Launcher\UbisoftConnect.exe");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    void UbiLabel_Loaded(object sender, RoutedEventArgs e) => _ = UbiRefreshAsync();

    async Task UbiRefreshAsync()
    {
        try
        {
            var app = await Task.Run(FindUbiApp);
            var sc = await ScanLaunchers();
            int installed = sc.Other.Count(o => o.Store == "Ubisoft");
            int inCol = colStore.Collections.Where(c => c.Name.Trim().Equals("Ubisoft Connect", StringComparison.OrdinalIgnoreCase)).Sum(c => c.Games.Count);
            var txt = (app != null ? "✔ Ubisoft Connect détecté" : "Ubisoft Connect non trouvé") + $"  ·  {inCol} jeu{(inCol > 1 ? "x" : "")} dans ta bibliothèque, {installed} installé{(installed > 1 ? "s" : "")}";
            await Dispatcher.InvokeAsync(() => UbiLabel.Text = txt);
        }
        catch { }
    }


    void UbiOpen_Click(object sender, RoutedEventArgs e)
    {
        var app = FindUbiApp();
        try { if (app != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = true }); else OpenUrl("uplay://"); }
        catch { SetStatus("Ubisoft Connect : impossible de l'ouvrir."); }
    }

    // ------------------------------------------------------------------ section « Rockstar Games » des Paramètres
    static string FindRockApp()
    {
        foreach (var p in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
        {
            if (string.IsNullOrEmpty(p)) continue;
            var f = Path.Combine(p, @"Rockstar Games\Launcher\Launcher.exe");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    /// <summary>Ouvre le Rockstar Games Launcher (installation et lancement des jeux Rockstar) ; false s'il est introuvable.</summary>
    internal static bool OpenRockstar()
    {
        var app = FindRockApp();
        if (app == null) return false;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = true }); return true; } catch { return false; }
    }

    void RockLabel_Loaded(object sender, RoutedEventArgs e) { RockSeedOnce(); _ = RockRefreshAsync(); }

    async Task RockRefreshAsync()
    {
        try
        {
            var app = await Task.Run(FindRockApp);
            await Task.Run(LauncherLocal.RockstarDiag);
            var sc = await ScanLaunchers();
            int installed = sc.Other.Count(o => o.Store == "Rockstar");
            int inCol = colStore.Collections.Where(c => c.Name.Trim().Equals("Rockstar Games", StringComparison.OrdinalIgnoreCase)).Sum(c => c.Games.Count);
            var txt = (app != null ? "✔ Rockstar Games Launcher détecté" : "Rockstar Games Launcher non trouvé") + $"  ·  {inCol} jeu{(inCol > 1 ? "x" : "")} dans ta bibliothèque, {installed} installé{(installed > 1 ? "s" : "")}";
            var inst = new HashSet<string>();
            foreach (var o in sc.Other.Where(o => o.Store == "Rockstar"))
            {
                inst.Add(NormName(o.Name));
                foreach (var a in o.Aliases ?? new List<string>()) inst.Add(NormName(a));
            }
            var games = colStore.Collections.Where(c => c.Name.Trim().Equals("Rockstar Games", StringComparison.OrdinalIgnoreCase))
                .SelectMany(c => c.Games).GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            await Dispatcher.InvokeAsync(() =>
            {
                RockLabel.Text = txt;
                RockList.Children.Clear();
                foreach (var g in games)
                {
                    bool isIn = inst.Contains(NormName(g.Name));
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    line.Children.Add(new TextBlock { Text = isIn ? "●" : "○", Foreground = isIn ? new SolidColorBrush(Color.FromRgb(0x4a, 0xde, 0x80)) : (Brush)FindResource("MutedBrush"), FontSize = 11, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
                    line.Children.Add(new TextBlock { Text = g.Name, Foreground = (Brush)FindResource("TextBrush"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
                    RockList.Children.Add(new Border
                    {
                        Child = line, Padding = new Thickness(10, 6, 12, 6), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(6),
                        Background = (Brush)FindResource("CardBrush"), ToolTip = isIn ? "Installé sur ce PC" : "Dans ta bibliothèque, non installé",
                    });
                }
            });
        }
        catch { }
    }

    // uniquement les jeux que propose le Rockstar Games Launcher (les anciens GTA / Max Payne 1-2 / Manhunt… n'y sont pas)
    static readonly string[] RockstarCatalog =
    {
        "Grand Theft Auto V Enhanced", "Grand Theft Auto V", "Grand Theft Auto IV", "Grand Theft Auto IV: The Complete Edition",
        "Grand Theft Auto: The Trilogy – The Definitive Edition", "Grand Theft Auto III – The Definitive Edition",
        "Grand Theft Auto: Vice City – The Definitive Edition", "Grand Theft Auto: San Andreas – The Definitive Edition",
        "Red Dead Redemption 2", "Red Dead Redemption", "Max Payne 3", "L.A. Noire", "Bully: Scholarship Edition",
    };

    static readonly string[] EaCatalog =
    {
        "A Way Out", "Battlefield 1", "Battlefield 3", "Battlefield 4", "Battlefield V", "Battlefield 2042", "Battlefield: Bad Company 2", "Battlefield Hardline",
        "Burnout Paradise Remastered", "Crysis", "Crysis 2", "Crysis 3", "Dead Space", "Dead Space 2", "Dead Space 3",
        "Dragon Age: Origins", "Dragon Age II", "Dragon Age: Inquisition", "Dragon Age: The Veilguard",
        "EA SPORTS FC 24", "EA SPORTS FC 25", "EA SPORTS FC 26", "FIFA 17", "FIFA 18", "FIFA 19", "FIFA 20", "FIFA 21", "FIFA 22", "FIFA 23",
        "It Takes Two", "Le Saboteur", "Madden NFL 22", "Madden NFL 23", "Madden NFL 24", "Madden NFL 25", "Mass Effect Legendary Edition",
        "Mirror's Edge", "Mirror's Edge Catalyst", "Need for Speed Hot Pursuit Remastered", "Need for Speed Undercover", "Need for Speed Heat", "Need for Speed Unbound",
        "Need for Speed Payback", "Need for Speed Rivals", "Need for Speed: The Run", "Need for Speed: Most Wanted", "Need for Speed: Shift 2 Unleashed",
        "Need for Speed: Carbon", "Need for Speed: ProStreet", "Need for Speed: Underground 2", "NHL 24", "UFC 4", "EA SPORTS F1 23", "EA SPORTS WRC",
        "Plants vs. Zombies: Garden Warfare 2", "Star Wars Jedi: Fallen Order", "Star Wars Jedi: Survivor", "Star Wars Battlefront II", "Star Wars: Squadrons",
        "Les Sims 4", "Syndicate", "Titanfall 2", "Unravel", "Unravel Two", "Skate", "Wild Hearts", "Immortals of Aveum", "Medal of Honor", "Command & Conquer",
    };

    static readonly string[] UbiCatalog =
    {
        "Assassin's Creed", "Assassin's Creed II", "Assassin's Creed Brotherhood", "Assassin's Creed Revelations", "Assassin's Creed III", "Assassin's Creed IV Black Flag",
        "Assassin's Creed Rogue", "Assassin's Creed Unity", "Assassin's Creed Syndicate", "Assassin's Creed Origins", "Assassin's Creed Odyssey",
        "Assassin's Creed Valhalla", "Assassin's Creed Mirage", "Assassin's Creed Shadows",
        "Far Cry 3", "Far Cry 3 Blood Dragon", "Far Cry 4", "Far Cry 5", "Far Cry New Dawn", "Far Cry Primal", "Far Cry 6",
        "Watch Dogs", "Watch Dogs 2", "Watch Dogs: Legion", "The Division", "The Division 2",
        "Tom Clancy's Ghost Recon Wildlands", "Tom Clancy's Ghost Recon Breakpoint", "Tom Clancy's Rainbow Six Siege", "Tom Clancy's Rainbow Six Extraction",
        "Tom Clancy's Splinter Cell Blacklist", "Prince of Persia: The Lost Crown", "Prince of Persia: The Sands of Time", "The Crew", "The Crew 2", "The Crew Motorfest",
        "Anno 1800", "Anno 2205", "Anno 1404", "For Honor", "Steep", "Riders Republic", "Trackmania", "Brawlhalla", "Skull and Bones",
        "Avatar: Frontiers of Pandora", "Star Wars Outlaws", "Immortals Fenyx Rising", "Child of Light", "Rayman Legends", "Rayman Origins",
        "Might & Magic: Heroes VII", "Trials Rising", "The Settlers: New Allies", "Just Dance 2024 Edition", "Beyond Good & Evil",
        "South Park: Le Bâton de la Vérité", "South Park: L'Annale du Destin", "Hungry Shark", "Ghost Recon Advanced Warfighter 2", "Valiant Hearts: The Great War", "Heroes of Might and Magic III",
    };

    void EaPaste_Click(object sender, RoutedEventArgs e) => PickStoreGames("EA", "EA App", EaCatalog, () => { _ = EaRefreshAsync(); });
    void UbiPaste_Click(object sender, RoutedEventArgs e) => PickStoreGames("Ubisoft", "Ubisoft Connect", UbiCatalog, () => { _ = UbiRefreshAsync(); });

    /// <summary>Choix des jeux d'une boutique sans API (EA, Ubisoft, Rockstar) : tuiles à cliquer ; les jeux choisis vont dans la collection de la boutique.</summary>
    void PickStoreGames(string label, string coll, string[] catalog, Action after)
    {
        var mine = new HashSet<string>(colStore.Collections.Where(c => c.Name.Trim().Equals(coll, StringComparison.OrdinalIgnoreCase))
            .SelectMany(c => c.Games).Select(g => NormName(g.Name)));
        Brush Br(string k) => (Brush)FindResource(k);
        var win = new Window
        {
            Title = "Mes jeux " + label, Width = 860, Height = 720, MinWidth = 560, MinHeight = 480, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Br("BgBrush"), Foreground = Br("TextBrush"), FontFamily = new FontFamily("Segoe UI"),
        };
        var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock { Text = "Mes jeux " + label, FontSize = 22, FontWeight = FontWeights.Bold });
        head.Children.Add(new TextBlock { Text = $"Clique sur les jeux que tu possèdes (installés ou non). Ils iront dans la collection « {coll} ».", Foreground = Br("MutedBrush"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetRow(head, 0); root.Children.Add(head);

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var filter = new TextBox { Padding = new Thickness(8, 6, 8, 6), MinWidth = 260, ToolTip = "Filtrer la liste" };
        var count = new TextBlock { Foreground = Br("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        var all = new Button { Content = "Tout choisir", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(14, 0, 0, 0) };
        var none = new Button { Content = "Aucun", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0) };
        bar.Children.Add(filter); bar.Children.Add(count); bar.Children.Add(all); bar.Children.Add(none);
        Grid.SetRow(bar, 1); root.Children.Add(bar);

        var wrap = new WrapPanel();
        var tiles = new List<(Border Tile, TextBlock Mark, string Name, bool[] On)>();
        Color ac = ((SolidColorBrush)Br("AccentBrush")).Color;
        void Refresh()
        {
            foreach (var t in tiles)
            {
                bool on = t.On[0];
                t.Tile.BorderBrush = on ? Br("AccentBrush") : Br("LineBrush");
                t.Tile.Background = on ? new SolidColorBrush(Color.FromArgb(0x33, ac.R, ac.G, ac.B)) : Br("CardBrush");
                t.Mark.Text = on ? "✔" : "";
                if (t.Mark.Parent is Border mb) mb.Background = on ? Br("AccentBrush") : Brushes.Transparent;
            }
            int n = tiles.Count(t => t.On[0]);
            count.Text = n == 0 ? "Aucun jeu choisi" : n + " jeu" + (n > 1 ? "x" : "") + " choisi" + (n > 1 ? "s" : "");
        }
        foreach (var name in catalog)
        {
            var on = new[] { mine.Contains(NormName(name)) };
            var mark = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5), BorderBrush = Br("MutedBrush"), Child = mark, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (on[0]) text.Children.Add(new TextBlock { Text = "déjà dans ta bibliothèque", FontSize = 11, Foreground = Br("MutedBrush") });
            var row = new DockPanel(); DockPanel.SetDock(box, Dock.Left); row.Children.Add(box); row.Children.Add(text);
            var tile = new Border { Width = 252, MinHeight = 56, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = row };
            tile.MouseLeftButtonUp += (_, _) => { on[0] = !on[0]; Refresh(); };
            tiles.Add((tile, mark, name, on));
            wrap.Children.Add(tile);
        }
        var other = new TextBox { Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, MinHeight = 60, TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel();
        body.Children.Add(wrap);
        body.Children.Add(new TextBlock { Text = "Autres jeux (un par ligne ou séparés par des virgules)", Foreground = Br("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) });
        body.Children.Add(other);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2); root.Children.Add(scroll);

        filter.TextChanged += (_, _) =>
        {
            var q = NormName(filter.Text);
            foreach (var t in tiles) t.Tile.Visibility = q.Length == 0 || NormName(t.Name).Contains(q) || t.On[0] ? Visibility.Visible : Visibility.Collapsed;
        };
        all.Click += (_, _) => { foreach (var t in tiles) if (t.Tile.Visibility == Visibility.Visible) t.On[0] = true; Refresh(); };
        none.Click += (_, _) => { foreach (var t in tiles) t.On[0] = false; Refresh(); };

        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Annuler", Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "Ajouter à ma bibliothèque", Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        ok.Click += (_, _) => win.DialogResult = true;
        foot.Children.Add(cancel); foot.Children.Add(ok);
        Grid.SetRow(foot, 3); root.Children.Add(foot);
        win.Content = root;
        Refresh();
        if (win.ShowDialog() != true) return;
        var names = tiles.Where(t => t.On[0] && !mine.Contains(NormName(t.Name))).Select(t => t.Name).ToList();
        names.AddRange((other.Text ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 1 && !mine.Contains(NormName(x))));
        if (names.Count == 0) return;
        AddEaGames(names, false, coll);
        after?.Invoke();
    }

    bool rockScanBusy;

    /// <summary>INSTALLER un jeu Rockstar : ouvre sa fiche dans le Rockstar Games Launcher (accessibilité Windows) et appuie sur « Installer » ; à toi de confirmer l'emplacement.</summary>
    internal async void RockInstall(Game g)
    {
        try
        {
            if (FindRockApp() == null) { MainWindow.OpenUrl("https://socialclub.rockstargames.com/"); return; }
            SetStatus("Rockstar : installation de « " + g.Name + " »…");
            var r = await RockstarScan.RockstarLibraryScanner.InstallAsync(g.Name, new Progress<string>(m => SetStatus("Rockstar : " + m)));
            SetStatus("Rockstar : " + r.Message);
            if (!r.Success) { LogAdd("Rockstar (installer) : " + r.Message); OpenRockstar(); }
        }
        catch (Exception ex) { LogAdd("Rockstar (installer) : " + ex.Message); OpenRockstar(); }
    }

    /// <summary>Lit la bibliothèque (accessibilité Windows) du Rockstar Games Launcher (RockstarScan.cs) et ajoute TOUS les jeux à la bibliothèque et à la collection « Rockstar Games ».</summary>
    void RockScan_Click(object sender, RoutedEventArgs e) => _ = RockScanAsync(false);

    static string RockStamp => System.IO.Path.Combine(Paths.Data, "rock_scan.stamp");

    /// <summary>Lecture automatique au démarrage : seulement si le launcher Rockstar tourne, et au plus une fois toutes les 12 h.</summary>
    static readonly string[] RockOwnedSeed = { "Grand Theft Auto V Enhanced", "Red Dead Redemption 2", "Grand Theft Auto V", "Grand Theft Auto IV" };

    /// <summary>Noms du launcher (« Grand Theft Auto V Version améliorée / originale ») → noms utilisés dans Sanctuary.</summary>
    static string RockName(string n)
    {
        var k = NormName(n ?? "");
        if (k.StartsWith("grandtheftautov") && !k.Contains("definitive") && !k.Contains("trilogy"))
            return (k.Contains("amelior") || k.Contains("enhanced")) ? "Grand Theft Auto V Enhanced" : "Grand Theft Auto V";
        if (k.StartsWith("grandtheftautoiv")) return "Grand Theft Auto IV";
        return (n ?? "").Trim();
    }

    /// <summary>Une seule fois : tes jeux du Rockstar Games Launcher (liste que tu as donnée) rejoignent la bibliothèque et la collection.</summary>
    void RockSeedOnce()
    {
        try
        {
            if (!MyXboxList) return;          // ma liste Rockstar est personnelle : jamais ajoutée chez quelqu'un d'autre
            var f = System.IO.Path.Combine(Paths.Data, "rock_seed3.done");
            if (File.Exists(f)) return;
            AddEaGames(RockOwnedSeed.ToList(), false, "Rockstar Games");
            // jeux déjà présents sous un nom un peu différent (« Red Dead Redemption 2 Ultimate Edition »…) : ils rejoignent aussi la collection
            try
            {
                List<Game> fz; lock (lib.Lock) fz = lib.Games.Values.Where(g => { var b1 = NormName(g.Name); if (b1.Contains("definitive") || b1.Contains("trilogy")) return false; return new[] { "grandtheftautov", "grandtheftauto5", "gtav", "gta5", "grandtheftautoiv", "grandtheftauto4", "gtaiv", "gta4", "reddeadredemption2", "rdr2" }.Any(p => b1.StartsWith(p)); }).ToList();
                var col = NewCollection("Rockstar Games");
                if (col != null && fz.Count > 0) BulkAddToCollection(col, fz);
            }
            catch { }
            File.WriteAllText(f, DateTime.Now.ToString("o"));
        }
        catch { }
    }

    internal async Task RockAutoScanAsync()
    {
        try
        {
            await Dispatcher.InvokeAsync(() => RockSeedOnce());
            if (File.Exists(RockStamp) && (DateTime.Now - File.GetLastWriteTime(RockStamp)).TotalHours < 12) return;
            bool running = System.Diagnostics.Process.GetProcesses().Any(p =>
            {
                try { var n = p.ProcessName; return n.Equals("Launcher", StringComparison.OrdinalIgnoreCase) && (p.MainModule?.FileName ?? "").Contains("Rockstar", StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            });
            if (running) await Dispatcher.InvokeAsync(() => RockScanAsync(true)).Task.Unwrap();
        }
        catch { }
    }

    async Task RockScanAsync(bool quiet)
    {
        if (rockScanBusy) return;
        rockScanBusy = true; RockScanBtn.IsEnabled = false;
        try
        {
            SetStatus("Rockstar : lecture de la bibliothèque…" + (quiet ? "" : " (ne touche pas à la souris quelques secondes)"));
            var games = await RockstarScan.RockstarLibraryScanner.ScanAsync(new Progress<string>(m => SetStatus("Rockstar : " + m)));
            var names = games.Select(g => RockName((g.Title ?? g.SidebarName ?? "").Trim())).Where(n => n.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0) AddEaGames(names, quiet, "Rockstar Games");          // ajoute à la bibliothèque (sans doublon) ET à la collection
            SetStatus($"Rockstar : {games.Count} jeu{(games.Count > 1 ? "x" : "")} lu{(games.Count > 1 ? "s" : "")} dans ta bibliothèque Rockstar.");
            try { File.WriteAllText(RockStamp, DateTime.Now.ToString("o")); } catch { }
            _ = RockRefreshAsync();
        }
        catch (Exception ex)
        {
            LogAdd("Rockstar (scan) : " + ex.Message);
            if (!quiet) MessageBox.Show(this, ex.Message, "Rockstar Games Launcher");
        }
        finally { rockScanBusy = false; RockScanBtn.IsEnabled = true; }
    }

    void RockOpen_Click(object sender, RoutedEventArgs e)
    {
        var app = FindRockApp();
        try { if (app != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = true }); else SetStatus("Rockstar Games Launcher introuvable."); }
        catch { SetStatus("Rockstar Games Launcher : impossible de l'ouvrir."); }
    }

    void EaOpen_Click(object sender, RoutedEventArgs e)
    {
        var app = FindEaApp();
        try
        {
            if (app != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = true });
            else OpenUrl("origin2://library/open");
        }
        catch { SetStatus("EA App : impossible de l'ouvrir."); }
    }
}
