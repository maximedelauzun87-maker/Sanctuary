using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Pages « Collections » et « Sorties » (calendrier).</summary>
public partial class MainWindow
{
    static readonly CultureInfo FrCulture = new("fr-FR");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] DayNames = { "Lun", "Mar", "Mer", "Jeu", "Ven", "Sam", "Dim" };

    // ---- affichage progressif : seules les premières cartes sont créées, la suite arrive au défilement
    const int PageChunk = 48;
    List<Game> bibPending = new(), colPending = new();

    static void AddChunk(ObservableCollection<Game> target, List<Game> pending, Action<Game> onAdd, int n = PageChunk)
    {
        int take = Math.Min(n, pending.Count);
        for (int i = 0; i < take; i++) { target.Add(pending[i]); onAdd(pending[i]); }
        pending.RemoveRange(0, take);
    }

    readonly HashSet<object> chunkBusy = new();

    /// <summary>Ajoute la page suivante de jaquettes par tranches de 5 ms, entre deux images affichées : plus d'à-coups quand on fait défiler vers le bas.</summary>
    async void AddChunkSmooth(ObservableCollection<Game> target, List<Game> pending, Action<Game> onAdd, CancellationToken ct)
    {
        if (!chunkBusy.Add(target)) return;
        try
        {
            int total = Math.Min(Math.Max(PageChunk, (cfg.LibCols > 0 ? cfg.LibCols : 8) * 6), pending.Count);          // au moins 6 rangées par page : avec 12-14 jeux par ligne, 48 cartes ne font que 3 rangées et la suite se chargeait en continu
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int done = 0; done < total; done++)
            {
                if (ct.IsCancellationRequested || pending.Count == 0) break;
                var g0 = pending[0]; pending.RemoveAt(0); target.Add(g0); onAdd(g0);
                if (sw.ElapsedMilliseconds >= 5)          // tranche de 5 ms au plus, puis on laisse l'écran respirer (défilement, souris)
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    sw.Restart();
                }
            }
        }
        catch (Exception ex) { LogAdd("Défilement : " + ex.Message); }
        finally { chunkBusy.Remove(target); }
    }

    void Bib_Scroll(object sender, ScrollChangedEventArgs e)
    {
        if (!ready || bibPending.Count == 0 || e.VerticalChange == 0 && e.ViewportHeightChange == 0 && e.ExtentHeightChange == 0) return;
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1800)          // on charge la suite bien avant d'arriver en bas
        {
            var ct = bibCts.Token;
            AddChunkSmooth(bibGames, bibPending, g => StartCover(g, ct), ct);
        }
    }

    void Col_Scroll(object sender, ScrollChangedEventArgs e)
    {
        if (colPending.Count == 0 || e.VerticalChange == 0 && e.ViewportHeightChange == 0 && e.ExtentHeightChange == 0) return;
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1800)
        {
            var ct = colCts.Token;
            AddChunkSmooth(colGames, colPending, g => StartCover(g, ct), ct);
        }
    }

    // ---- collections
    readonly ObservableCollection<Game> colGames = new();
    CollectionStore colStore = CollectionStore.Load();
    CancellationTokenSource colCts = new();
    string colSelected = "";          // "c:<slug>" (collection) ou "p:<plateforme>"
    bool colBusy;

    // ---- calendrier
    readonly ObservableCollection<Game> calGames = new();
    readonly Dictionary<string, List<Game>> calCache = new();
    Dictionary<string, List<Game>> calByDay = new();
    CancellationTokenSource calCts = new();
    DateTime calMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    DateTime calSelected = DateTime.Today;
    int calToken, calMode = 3;       // 0 = jour, 1 = mois, 2 = année, 3 = fil des sorties (façon GX Corner)
    bool calInit;
    readonly Dictionary<string, (int Count, List<Game> Games)> calYearCache = new();

    void InitPages()
    {
        ColItems.ItemsSource = colGames;
        colGames.CollectionChanged += (_, _) => { ColEmpty.Visibility = colGames.Count > 0 || (colPending != null && colPending.Count > 0) ? Visibility.Collapsed : Visibility.Visible; };   // « Aucun jeu ici » suit toujours le contenu réel de la liste
        CalItems.ItemsSource = calGames;
        Fill(CalPlat, PlatList.Select(x => x.Label));
        foreach (var name in DayNames)
        {
            CalHead.Children.Add(new TextBlock
            {
                Text = name.ToUpperInvariant(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11,
                FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 8, 0, 8),
            });
        }
    }

    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], FrCulture) + s.Substring(1);

    void RefreshStatus(Game g)
    {
        g.Status = GetStatus(g.Id);
        g.MyRating = GetMyRating(g.Id);
        ApplyPlats(g);
    }

    // ================================================================== Collections
    internal CollectionStore CollectionsData => colStore;


    /// <summary>Met un jeu dans une collection (ou l'en retire) — enregistré uniquement sur ce PC.</summary>
    internal async Task<bool> SetInCollectionAsync(CollectionData c, Game g, bool add)
    {
        await Task.CompletedTask;        // mode local : plus de synchronisation avec IGDB
        if (add)
        {
            var gnA = NormName(g.Name);
            if (!c.Games.Any(x => x.Id == g.Id || (gnA.Length > 2 && NormName(x.Name) == gnA))) c.Games.Add(g.CloneForLibrary());
            c.GamesCount = Math.Max(c.GamesCount + 1, c.Games.Count);
        }
        else
        {
            var gnR = NormName(g.Name);
            c.Games.RemoveAll(x => x.Id == g.Id || (gnR.Length > 2 && NormName(x.Name) == gnR));
            c.GamesCount = Math.Max(0, c.GamesCount - 1);
        }
        colStore.Save();
        BuildColList();
        platKeyMap = null;
        foreach (var vg in bibGames.Concat(colGames).Concat(decGames)) ApplyPlats(vg);
        if (colSelected == "c:" + c.Slug) SelectCollection(colSelected);
        SetStatus(add ? $"« {g.Name} » ajouté à la collection « {c.Shown} »." : $"« {g.Name} » retiré de « {c.Shown} ».");
        return true;
    }
    void OpenCollectionsPage()
    {
        BuildColList();
        if (colStore.Updated == 0 && !string.IsNullOrEmpty(cfg.Token) && !colBusy)
            _ = RefreshCollectionsAsync(false);
        else if (colSelected.Length > 0)
            SelectCollection(colSelected);
    }

    TextBlock ListLabel(string text, bool muted)
    {
        return new TextBlock
        {
            Text = text, FontSize = muted ? 12 : 11, FontWeight = muted ? FontWeights.Normal : FontWeights.Bold,
            Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(10, muted ? 4 : 14, 10, 6),
        };
    }

    void BuildColList()
    {
        colIdsCache.Clear(); platKeyMap = null;
        UpdateColLayout();
        ColList.Children.Clear();
        var addBtn = new Border { Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 6, 0, 2), Cursor = Cursors.Hand, Background = Res("CardBrush"),
            Child = new TextBlock { Text = "➕  Nouvelle collection", Foreground = Res("TextBrush"), FontWeight = FontWeights.SemiBold } };
        addBtn.MouseLeftButtonUp += (_, _) => { var c = NewCollection(); if (c != null) SelectCollection("c:" + c.Slug); };
        ColList.Children.Add(addBtn);
        ColList.Children.Add(ListLabel("COLLECTIONS", false));
        if (colStore.Collections.Count == 0)
        {
            ColList.Children.Add(ListLabel(string.IsNullOrEmpty(cfg.Token)
                ? "Aucune collection : utilise « ➕ Nouvelle collection » ci-dessus."
                : "Aucune collection.", true));
        }
        // deux grandes sections : JEUX PC en premier, puis CONSOLES (regroupées par marque)
        var withFam = colStore.Collections.Select(c => (C: c, Fam: FamilyOf(c.Name))).ToList();
        var pcCols = withFam.Where(x => x.Fam == "PC").ToList();
        var subCols = withFam.Where(x => x.Fam == "Abonnement").ToList();
        var conCols = withFam.Where(x => x.Fam != "PC" && x.Fam != "Abonnement" && x.Fam != "Émulation" && x.Fam != "Recompilation").ToList();
        var emuCols = withFam.Where(x => x.Fam == "Émulation").ToList();          // ÉMULATION : sa propre section, écrite comme PC et CONSOLES          // l'émulation (RPCS3, PS1, PS2, PSP, SNES, Wii) est rangée dans CONSOLES
        if (pcCols.Count > 0)
        {
            ColList.Children.Add(SectionHeader("🖥", "PC", pcCols.Sum(x => x.C.Games.Count), pcCols.Count));
            foreach (var x in pcCols.OrderBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase))
                ColList.Children.Add(ColEntry("c:" + x.C.Slug, x.C.Shown, x.C.Games.Count, x.C.Name));
        }
        var recCols = withFam.Where(x => x.Fam == "Recompilation").ToList();
        if (conCols.Count > 0)
        {
            ColList.Children.Add(SectionHeader("🎮", "CONSOLES", conCols.Sum(x => x.C.Games.Count), conCols.Count));
            foreach (var grp in conCols.GroupBy(x => x.Fam).OrderBy(x => FamilyOrder(x.Key)))
            {
                var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 8, 10, 3) };
                sub.Children.Add(PlatformIcons.Create(grp.Key == "Rétro" ? "sega" : grp.Key, 13, Res("MutedBrush")));
                sub.Children.Add(new TextBlock { Text = "  " + grp.Key, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
                ColList.Children.Add(sub);
                foreach (var x in grp.OrderBy(x => ReleaseRank(x.C.Name)).ThenBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase))
                    ColList.Children.Add(ColEntry("c:" + x.C.Slug, x.C.Shown, x.C.Games.Count, x.C.Name));
            }
        }
        if (emuCols.Count > 0)
        {
            ColList.Children.Add(SectionHeader("🕹", "ÉMULATION", emuCols.Sum(x => x.C.Games.Count), emuCols.Count));
            foreach (var bgrp in emuCols.GroupBy(x => EmuBrand(x.C.Name)).OrderBy(x => EmuBrandOrder(x.Key)))
            {
                var bsub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 8, 10, 3) };
                bsub.Children.Add(PlatformIcons.Create(EmuBrandIcon(bgrp.Key), 13, Res("MutedBrush")));
                bsub.Children.Add(new TextBlock { Text = "  " + bgrp.Key, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
                ColList.Children.Add(bsub);
            foreach (var x in bgrp.OrderBy(x => EmuRank(x.C.Name)).ThenBy(x => x.C.Name, StringComparer.CurrentCultureIgnoreCase))
                ColList.Children.Add(ColEntry("c:" + x.C.Slug, x.C.Shown, x.C.Games.Count, x.C.Shown is "Snes9x" or "RMG" ? x.C.Shown : x.C.Name.Contains("GameCube", StringComparison.OrdinalIgnoreCase) || x.C.Name.Contains("Game Cube", StringComparison.OrdinalIgnoreCase) ? "GameCube" : x.C.Name));
            }
        }
    }

    /// <summary>Marque d'une console d'émulation (collection) : Nintendo, Sony, Sega, NEC, SNK ou Autres.</summary>
    internal static string EmuBrand(string name)
    {
        var n = (name ?? "").ToLowerInvariant();
        bool R(string rx) => System.Text.RegularExpressions.Regex.IsMatch(n, rx);
        if (R(@"playstation|\bps\s?[123]\b|\bpsp\b|duckstation|pcsx2|rpcs3|ppsspp")) return "Sony";
        if (R(@"mega\s?drive|genesis|master\s?system|\bsms\b|saturn|dreamcast")) return "Sega";
        if (R(@"pc[\s-]?engine|turbo\s?grafx")) return "NEC";
        if (R(@"neo[\s-]?geo")) return "SNK";
        if (R(@"\bnes\b|famicom|snes|super\s?nintendo|\bn64\b|nintendo|game\s?cube|\bwii|dolphin|cemu|rmg")) return "Nintendo";
        return "Autres";
    }
    internal static int EmuBrandOrder(string brand) => Array.IndexOf(new[] { "Nintendo", "Sony", "Sega", "NEC", "SNK", "Autres" }, brand);
    static string EmuBrandIcon(string brand) => brand switch { "Sony" => "PlayStation", "Sega" => "sega", "Nintendo" => "Nintendo", _ => brand };

    /// <summary>En-tête de section de la liste des collections : bandeau avec pastille, titre, total de jeux et filet de couleur.</summary>
    Border SectionHeader(string emoji, string title, int games, int cols)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Res("AccentBrush"), Margin = new Thickness(0, 0, 10, 0),
            Child = new TextBlock { Text = emoji, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        txt.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush") });
        txt.Children.Add(new TextBlock { Text = $"{cols} collection{(cols > 1 ? "s" : "")}  ·  {games:N0} jeux", FontSize = 11, Foreground = Res("MutedBrush") });
        Grid.SetColumn(txt, 1);
        row.Children.Add(badge); row.Children.Add(txt);
        return new Border { Child = row, Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 14, 0, 4), CornerRadius = new CornerRadius(10),
            Background = Res("CardBrush"), BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = Res("AccentBrush") };
    }

    static readonly string[] Families = { "PC", "Abonnement", "PlayStation", "Xbox", "Nintendo", "Rétro", "Réalité virtuelle", "Autres", "Émulation", "Recompilation" };
    static int FamilyOrder(string f) => Array.IndexOf(Families, f);
    /// <summary>Collection d'émulation (RPCS3, PS1, PS2, PSP) : rangée avec PlayStation, mais ses jeux restent ceux de l'émulation détectée.</summary>
    internal static bool IsEmuName(string name) => System.Text.RegularExpressions.Regex.IsMatch((name ?? "").ToLowerInvariant(), @"\brpcs3\b|émulat|emulat|\bps\s?[12]\b|playstation\s?[12]\b|^playstation$|^wii$|^wii ?u$|cemu|dolphin|^snes$|^super nintendo$|^n64$|^nintendo 64$|game ?cube|^mega drive$|^master system$|^saturn$|^dreamcast$|^nes$|^neo ?geo$|^pc engine$|^turbografx");

    /// <summary>Nom du logo à afficher sur le bouton JOUER d'un jeu émulé : celui de l'émulateur (PCSX2, DuckStation…).</summary>
    internal static string EmuLogoName(string console)
    {
        var c = (console ?? "").Trim().ToLowerInvariant();
        return c switch { "ps1" => "PlayStation 1", "ps2" => "PCSX2", "ps3" => "RPCS3", "wii" => "Dolphin", "wiiu" => "WiiUMark", "snes" => "Snes9x", "n64" => "RMG", "md" => "Mega Drive", "sms" => "Master System", "saturn" => "Saturn", "dc" => "Dreamcast", "nes" => "NES", "neo" => "Neo Geo", "pce" => "PC Engine", _ => (console ?? "").ToUpperInvariant() };
    }

    /// <summary>Nom du programme qui lance les jeux de la console (bouton « JOUER / VIA … ») : DuckStation, PCSX2, PPSSPP, Dolphin, RetroArch…</summary>
    internal static string EmuAppName(string console) => (console ?? "").Trim().ToLowerInvariant() switch
    {
        "ps1" => "DuckStation", "ps2" => "PCSX2", "ps3" => "RPCS3", "psp" => "PPSSPP", "wii" or "gc" => "Dolphin", "wiiu" => "Cemu",
        "snes" or "n64" or "md" or "sms" or "saturn" or "dc" or "nes" or "neo" or "pce" => "RetroArch",
        var c => Emulators.Of(c)?.Label ?? "émulateur",
    };

    /// <summary>Nom affiché d'une collection d'émulation, sous le nom de son émulateur : « DuckStation » (PS1), « PCSX2 » (PS2).</summary>
    internal static string EmuChipName(string shown)
    {
        var n = (shown ?? "").ToLowerInvariant();
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"\bps\s?1\b|playstation\s?1\b|^playstation$") && !n.Contains("duckstation")) return "DuckStation";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"\bps\s?2\b|playstation\s?2\b") && !n.Contains("pcsx2")) return "PCSX2";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^wii ?u$|cemu")) return "Cemu";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^wii$|dolphin")) return "Dolphin";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^snes$|^super nintendo$")) return "Snes9x";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^game ?cube$")) return "Dolphin";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^n64$|^nintendo 64$")) return "RMG";
        return shown;
    }

    internal static string FamilyOf(string name)
    {
        var n = (name ?? "").ToLowerInvariant();
        bool R(string rx) => System.Text.RegularExpressions.Regex.IsMatch(n, rx);
        if (R(@"game\s?pass|\bea play\b|ubisoft\+|ubisoft plus|abonnement")) return "Abonnement";          // abonnements (Xbox Game Pass…) : leur propre rubrique
        if (R(@"recompil")) return "Recompilation";          // jeux recompilés : leur propre groupe
        if (R(@"abandonware|indie\s?gala|stove|microsoft store|xbox\s?pc")) return "PC";          // « Abandonware » : vieux jeux PC téléchargés dans Sanctuary          // « Xbox PC » : mes jeux Xbox installés sur ce PC
        if (IsEmuName(name)) return "Émulation";          // RPCS3, PS1, PS2 : rangés ensemble dans « Émulation »
        if (R(@"meta\s?quest|oculus|^quest\b|\bquest\s?[23s]\b|réalité virtuelle|\bvr\b")) return "Réalité virtuelle";          // casques VR (Meta Quest…)
        if (R(@"playstation|\bps\s?[1-5]\b|\bpsp\b|\bps\s?vita\b|\bpsn\b|\brpcs3\b")) return "PlayStation";
        if (R(@"xbox")) return "Xbox";
        if (R(@"nintendo|switch|\bwii|\b3ds\b|\bds\b|game\s?cube|game\s?boy|\bn64\b|\bsnes\b|\bnes\b")) return "Nintendo";
        if (R(@"\bpc\b|\brpcs3\b|steam|windows|epic|\bgog\b|ubisoft|uplay|\bea\b|\bea app|electronic arts|origin|amazon|rockstar|battle\.?net|linux|mac")) return "PC";
        if (R(@"sega|atari|mega\s?drive|dreamcast|saturn|neo\s?geo|retro|amiga|commodore|master system")) return "Rétro";
        return "Autres";
    }

    string colPlat = "", colPlatFor = "";
    string libBrand = "", libKind = "", libStore = "", libFamOpen = "";          // libFamOpen : famille de plateformes dépliée dans la bibliothèque
    Dictionary<int, HashSet<string>> storeCache = new();
    static readonly string[] PcStores = { "Steam", "Epic", "GOG", "Ubisoft", "EA", "Amazon", "Xbox" };

    /// <summary>Boutiques PC d'un jeu : jeu installé (Steam, Epic, Ubisoft, EA, GOG, Amazon, Xbox) ou succès rattachés à cette boutique.</summary>
    internal HashSet<string> StoresOf(Game g)
    {
        var set = new HashSet<string>();
        foreach (var c in colStore.Collections.Where(c => c.Games.Any(x => x.Id == g.Id)))        // je possède le jeu sur la plateforme de la collection
        {
            var n = (c.Name ?? "").ToLowerInvariant();
            if (n.Replace(" ", "").Contains("indiegala")) set.Add("IndieGala");
            if (n.Contains("stove")) set.Add("Stove");
            switch (PlatformIcons.KeyOf(c.Name))
            {
                case "steam": set.Add("Steam"); break;
                case "epic": set.Add("Epic"); break;
                case "gog": set.Add("GOG"); break;
                case "ubisoft": set.Add("Ubisoft"); break;
                case "ea": set.Add("EA"); break;
                case "amazon": set.Add("Amazon"); break;
                case "rockstar": set.Add("Rockstar"); break;
                case "xboxpc": set.Add("Xbox"); break;
                case "xbox" when System.Text.RegularExpressions.Regex.IsMatch(n, @"\bpc\b|game\s?pass|windows|microsoft"): set.Add("Xbox"); break;
            }
        }
        // un jeu Rockstar (même vendu par IndieGala, Steam…) s'installe par le Rockstar Games Launcher
        try { var ng = NormName(g.Name); if (RockstarCatalog.Any(t => NormName(t) == ng)) { set.Add("Rockstar"); set.Remove("IndieGala"); } } catch { }
        try
        {
            ApplyLaunch(g);
            if (g.SteamLaunchId > 0) set.Add("Steam");
            if (!string.IsNullOrEmpty(g.EpicLaunchUri)) set.Add("Epic");
            foreach (var o in g.ExtraLaunch) set.Add(o.Store);
            foreach (var a in AchGamesFor(g))
            {
                var f = AchFamily(a.Detail);
                if (f is "Steam" or "Epic" or "GOG" or "Ubisoft" or "EA") set.Add(f);
                else if (f == "Xbox" && ((a.Detail ?? "").Contains("PC", StringComparison.OrdinalIgnoreCase) || XboxPcPlayable(g) != false)) set.Add("Xbox");          // jeu Xbox (même console) installable sur Xbox PC, sauf si Microsoft dit « console seulement »
            }
        }
        catch { }
        return set;
    }

    /// <summary>À droite des cartes de statut : une vignette par boutique PC (Steam, Epic…) et une par marque de console ; la marque déplie ses consoles en dessous.</summary>
    void BuildLibPlats()
    {
        // vignettes de collections retirées de Ma bibliothèque (les collections restent dans leur section)
        LibPlats.Children.Clear(); LibConsoles.Children.Clear(); LibConsolesLabel.Visibility = Visibility.Collapsed;
    }

    /// <summary>Crée une collection sur ce PC (ex. « Steam », « PlayStation 5 », « Xbox 360 »).</summary>
    internal CollectionData NewCollection(string name = null)
    {
        name ??= AskBox.Ask(this, "Nouvelle collection", "Nom de la collection (ex. Steam, PlayStation 5, Xbox 360, Switch…) :");
        if (string.IsNullOrWhiteSpace(name)) return null;
        var ex = colStore.Collections.FirstOrDefault(c => string.Equals(c.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (ex != null) return ex;
        var c = new CollectionData { Id = -Math.Abs(Guid.NewGuid().GetHashCode()) - 1, Name = name.Trim(), Slug = "loc-" + Guid.NewGuid().ToString("N").Substring(0, 8) };
        colStore.Collections.Add(c);
        colStore.Updated = Fr.Now;
        colStore.Save();
        BuildColList();
        BuildLibPlats();
        SetStatus($"✔ Collection « {c.Shown} » créée.");
        return c;
    }

    void AttachColMenu(Border tile, CollectionData c)
    {
        var menu = new ContextMenu();
        var ren = new MenuItem { Header = "Renommer…" };
        ren.Click += (_, _) =>
        {
            var n = AskBox.Ask(this, "Renommer la collection", "Nouveau nom :", c.Name);
            if (n == null) return;
            c.Name = n; colStore.Save(); BuildColList(); BuildLibPlats();
        };
        var del = new MenuItem { Header = "Supprimer la collection" };
        del.Click += (_, _) =>
        {
            if (MessageBox.Show(this, $"Supprimer la collection « {c.Shown} » ? Les jeux restent dans ta bibliothèque.", "Collections", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            colStore.Collections.Remove(c);
            if (libStore == c.Slug) { libStore = ""; libKind = ""; libBrand = ""; }
            colStore.Save(); BuildColList(); BuildLibPlats(); RefreshLibrary();
        };
        menu.Items.Add(ren); menu.Items.Add(del);
        tile.ContextMenu = menu;
    }

    /// <summary>Identifiants des jeux de la vignette choisie (collection IGDB, ou toutes les consoles d'une marque).</summary>
    HashSet<int> LibSelectionIds()
    {
        if (libKind == "") return null;
        IEnumerable<CollectionData> cs = libStore != ""
            ? colStore.Collections.Where(c => c.Slug == libStore)
            : libKind == "con" && libBrand != "" ? colStore.Collections.Where(c => FamilyOf(c.Name) == libBrand) : Enumerable.Empty<CollectionData>();
        return cs.SelectMany(c => c.Games).Select(g => g.Id).ToHashSet();
    }

    /// <summary>Onglet « Consoles » : toutes les consoles de ma bibliothèque (logo + nombre de jeux) ; un clic filtre la bibliothèque.</summary>
    void BuildConsoles()
    {
        ConList.Children.Clear();
        List<Game> all; lock (lib.Lock) all = lib.Games.Values.ToList();
        var consoles = all.SelectMany(g => g.Platforms.Distinct().Select(p => (p, g)))
            .Where(x => FamilyOf(x.p) is "PlayStation" or "Xbox" or "Nintendo" or "Rétro" or "Réalité virtuelle" or "Émulation")
            .GroupBy(x => x.p).Select(x => (Name: x.Key, Count: x.Count(), Fam: FamilyOf(x.Key))).ToList();
        if (consoles.Count == 0)
        {
            ConList.Children.Add(ListLabel("Aucune console dans ta bibliothèque pour l'instant.", true));
            return;
        }
        foreach (var grp in consoles.GroupBy(c => c.Fam).OrderBy(x => FamilyOrder(x.Key)))
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 16, 0, 8) };
            head.Children.Add(PlatformIcons.Create(grp.Key == "Rétro" ? "sega" : grp.Key, 20, Res("TextBrush")));
            head.Children.Add(new TextBlock { Text = $"  {grp.Key}", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = $"   {grp.Count()} console(s)", FontSize = 12, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
            ConList.Children.Add(head);
            var wrap = new WrapPanel();
            foreach (var c in grp.OrderBy(x => ReleaseRank(x.Name)).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var tile = PlatformTile.Make(c.Name, c.Name, c.Count, false, Res, 132);
                tile.MouseEnter += (_, _) => tile.Background = Res("PanelBrush");
                tile.MouseLeave += (_, _) => tile.Background = Res("CardBrush");
                var plat = c.Name;
                tile.MouseLeftButtonUp += (_, _) =>
                {
                    libFilter = "all";
                    ShowPage("bib");
                    if (FPlat.ItemsSource is System.Collections.IList l && l.Contains(plat)) FPlat.SelectedItem = plat;
                };
                wrap.Children.Add(tile);
            }
            ConList.Children.Add(wrap);
        }
    }


    /// <summary>Sans collection ouverte : grille de vignettes (mosaïque de jaquettes) ; sinon liste + jeux.</summary>
    void UpdateColLayout()
    {
        bool tiles = false;                  // la page Collections garde la liste à gauche (pas de vignettes)
        ColTilesScroll.Visibility = tiles ? Visibility.Visible : Visibility.Collapsed;
        ColLeft.Visibility = ColRight.Visibility = tiles ? Visibility.Collapsed : Visibility.Visible;
        if (!tiles) return;
        ColTiles.Children.Clear();
        if (colStore.Collections.Count == 0)
        {
            ColTiles.Children.Add(ListLabel(string.IsNullOrEmpty(cfg.Token)
                ? "Aucune collection : crée-en depuis « ➕ Nouvelle collection » ci-dessus."
                : "Aucune collection pour l'instant.", true));
            return;
        }
        var tcts = colCts;
        var tileGroups = new List<(string Key, string Title, List<CollectionData> Cols)>();
        foreach (var fg in colStore.Collections.GroupBy(c => FamilyOf(c.Name)).OrderBy(x => FamilyOrder(x.Key)))
        {
            if (fg.Key == "Émulation") foreach (var eb in fg.GroupBy(c => EmuBrand(c.Name)).OrderBy(x => EmuBrandOrder(x.Key))) tileGroups.Add((fg.Key, "Émulation · " + eb.Key, eb.ToList()));
            else tileGroups.Add((fg.Key, fg.Key, fg.ToList()));
        }
        foreach (var grp in tileGroups)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 16, 0, 8) };
            head.Children.Add(PlatformIcons.Create(grp.Key == "Rétro" ? "sega" : grp.Key, 20, Res("TextBrush")));
            head.Children.Add(new TextBlock { Text = $"  {grp.Title}", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = $"   {grp.Cols.Sum(c => c.Games.Count)} jeux", FontSize = 12, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
            ColTiles.Children.Add(head);
            var wrap = new WrapPanel();
            foreach (var c in (grp.Key == "PC" ? grp.Cols.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase) : grp.Cols.OrderBy(x => ReleaseRank(x.Name)).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))) wrap.Children.Add(CollectionTile(c, grp.Key));
            ColTiles.Children.Add(wrap);
        }
    }

    Border CollectionTile(CollectionData c, string family)
    {
        // même style que les cartes de statut de la bibliothèque : gros nombre + libellé + liseré de couleur
        var card = new StackPanel();
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = c.Games.Count.ToString(), FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Left });
        var logo = PlatformIcons.Create(PlatformIcons.KeyOf(c.Name) != "pad" ? c.Name : (family == "Rétro" ? "sega" : family), 26, Res("TextBrush"));
        logo.HorizontalAlignment = HorizontalAlignment.Right; logo.VerticalAlignment = VerticalAlignment.Center; logo.Margin = new Thickness(18, 0, 0, 0); logo.Opacity = 0.9;
        top.Children.Add(logo);
        card.Children.Add(top);
        card.Children.Add(new TextBlock { Text = c.Shown, FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 });
        var tile = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 9, 16, 8), MinWidth = 150,
            Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand, Child = card, ToolTip = c.Shown,
            Background = Res("CardBrush"), BorderThickness = new Thickness(0, 0, 0, 3), BorderBrush = Res("AccentBrush"),
        };
        tile.MouseEnter += (_, _) => tile.Background = Res("PanelBrush");
        tile.MouseLeave += (_, _) => tile.Background = Res("CardBrush");
        var key = "c:" + c.Slug;
        tile.MouseLeftButtonUp += (_, _) =>
        {
            colPlat = ""; colSelected = key;
            if (page != "col") ShowPage("col");
            SelectCollection(key);
        };
        return tile;
    }

    Border ColEntry(string key, string text, int count, string iconName = null)
    {
        bool selected = key == colSelected;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock
        {
            Text = text, Foreground = Res("TextBrush"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var cnt = new TextBlock
        {
            Text = count.ToString(), Foreground = selected ? Res("TextBrush") : Res("MutedBrush"), FontSize = 12,
            Margin = new Thickness(8, 0, 0, 0),
        };
        Grid.SetColumn(cnt, 1);
        if (iconName != null)
        {
            row.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = GridLength.Auto });
            var ic = PlatformIcons.Create(iconName, 18, selected ? Res("TextBrush") : Res("MutedBrush"));
            ic.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(ic, 0); Grid.SetColumn(name, 1); Grid.SetColumn(cnt, 2);
            row.Children.Add(ic);
        }
        row.Children.Add(name);
        row.Children.Add(cnt);
        var border = new Border
        {
            Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), Margin = new Thickness(6, 1, 0, 1),
            Cursor = Cursors.Hand, Child = row, ToolTip = text,
            Background = selected ? Res("AccentBrush") : Brushes.Transparent,
        };
        if (!selected)
        {
            border.MouseEnter += (_, _) => border.Background = Res("CardBrush");
            border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        }
        border.MouseLeftButtonUp += (_, _) => SelectCollection(key);
        return border;
    }

    void SelectCollection(string key)
    {
        colSelected = key;
        BuildColList();

        List<Game> games;
        string title, sub;
        if (key.StartsWith("c:"))
        {
            var c = colStore.Collections.FirstOrDefault(x => "c:" + x.Slug == key);
            games = c?.Games.ToList() ?? new List<Game>();
            title = c?.Shown ?? "";
            sub = $"Collection · {games.Count} jeu(x)"
;
        }
        else
        {
            return;
        }

        // onglets par plateforme des jeux de la collection
        if (colPlatFor != key) { colPlat = ""; colPlatFor = key; }
        var platsHere = games.SelectMany(g => g.Platforms).GroupBy(x => x).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Take(14).ToList();
        ColPlatChips.Children.Clear();
        void PlatChip(string value, string label)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 4, 11, 4), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                Background = colPlat == value ? Res("AccentBrush") : Res("CardBrush"),
            };
            var chipRow = new StackPanel { Orientation = Orientation.Horizontal };
            if (value != "") chipRow.Children.Add(PlatformIcons.Create(value, 13, Res("TextBrush")));
            chipRow.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            chip.Child = chipRow;
            chip.MouseLeftButtonUp += (_, _) => { colPlat = value; SelectCollection(key); };
            ColPlatChips.Children.Add(chip);
        }
        if (platsHere.Count > 1)
        {
            PlatChip("", $"Toutes · {games.Count}");
            foreach (var pg in platsHere) PlatChip(pg.Key, $"{pg.Key} · {pg.Count()}");
        }
        if (colPlat != "") games = games.Where(g => g.Platforms.Contains(colPlat)).ToList();

        // tri choisi (A → Z, Z → A, notes, date de sortie…)
        foreach (var g in games) RefreshStatus(g);
        var byName = StringComparer.CurrentCultureIgnoreCase;
        games = (ColSortBox.SelectedIndex switch
        {
            1 => games.OrderByDescending(g => g.Name, byName),
            2 => games.OrderByDescending(g => g.MyRating).ThenByDescending(g => g.Rating.GetValueOrDefault()).ThenBy(g => g.Name, byName),
            3 => games.OrderByDescending(g => g.Rating.GetValueOrDefault()).ThenBy(g => g.Name, byName),
            4 => games.OrderByDescending(g => g.Released ?? "").ThenBy(g => g.Name, byName),
            5 => games.Where(g => !string.IsNullOrEmpty(g.Released)).OrderBy(g => g.Released).ThenBy(g => g.Name, byName),
            6 => games.OrderBy(g => StatusOrder(g.Status)).ThenBy(g => g.Name, byName),
            _ => games.OrderBy(g => g.Name, byName),
        }).ToList();

        colCts.Cancel();
        colCts = new CancellationTokenSource();
        colGames.Clear();
        foreach (var g in games) RefreshStatus(g);
        colPending = games;
        var cct = colCts.Token;
        AddChunk(colGames, colPending, g => StartCover(g, cct));
        ColTitle.Text = title;
        ColSub.Text = sub;
        ColEmpty.Visibility = colGames.Count == 0 && colPending.Count == 0 ? Visibility.Visible : Visibility.Collapsed;          // (« games » est vidée par AddChunk au fur et à mesure : on regarde la liste réellement affichée)
    }

    static readonly string[] ColSortList =
    {
        "Nom (A → Z)", "Nom (Z → A)", "Ma note (meilleure d'abord)", "Note publique (meilleure d'abord)",
        "Sortie récente", "Sortie ancienne", "Statut",
    };

    void ColSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && colSelected.Length > 0) SelectCollection(colSelected);
    }

    async void ColRefresh_Click(object sender, RoutedEventArgs e) => await RefreshCollectionsAsync(true);

    async Task RefreshCollectionsAsync(bool interactive)
    {
        if (string.IsNullOrEmpty(cfg.Token))
        {
            if (interactive) SetStatus("Connectez-vous à IGDB (Paramètres) pour importer vos collections.");
            return;
        }
        if (colBusy) return;
        colBusy = true;
        ColRefreshBtn.IsEnabled = false;
        try
        {
            SetStatus("Lecture de vos collections IGDB…");
            var cols = await igdb.UserCollectionsAsync();
            var store = new CollectionStore { Updated = Fr.Now };
            int n = 0;
            foreach (var c in cols)
            {
                n++;
                SetStatus($"Collection {n}/{cols.Count} : {c.Name}…");
                List<Game> games;
                try { games = await igdb.CollectionGamesAsync(c.Slug); }
                catch (UnauthorizedAccessException) { throw; }
                catch (Exception ex)
                {
                    LogAdd($"Collection « {c.Name} » : {ex.Message}");
                    games = colStore.Collections.FirstOrDefault(x => x.Slug == c.Slug)?.Games ?? new List<Game>();
                }
                if (c.Count > games.Count) LogAdd($"Collection « {c.Name} » : {games.Count} jeux lus sur {c.Count} annoncés.");
                store.Collections.Add(new CollectionData { Id = c.Id, Name = c.Name, Slug = c.Slug, GamesCount = c.Count, Games = games });
            }
            colStore = store;
            colStore.Save();
            BuildColList();
            if (colSelected.Length > 0) SelectCollection(colSelected);
            if (page == "bib") BuildLibPlats();
            SetStatus($"✔ {store.Collections.Count} collections importées ({store.Collections.Sum(x => x.Games.Count)} jeux).");
        }
        catch (UnauthorizedAccessException ex)
        {
            cfg.Token = "";
            cfg.Save();
            SetStatus("✖ " + ex.Message);
        }
        catch (Exception ex)
        {
            LogAdd($"Collections : {ex.Message}");
            SetStatus("✖ Collections : " + ex.Message + " (voir le journal de synchro)");
        }
        finally
        {
            colBusy = false;
            ColRefreshBtn.IsEnabled = true;
        }
    }

    // ================================================================== Calendrier des sorties
    void OpenCalendarPage()
    {
        if (!calInit)
        {
            calInit = true;
            _ = LoadCalendarAsync();
        }
        else RenderCalendar();
    }

    DateTime PeriodStart => calMode switch
    {
        0 => calSelected.Date,
        1 or 3 => new DateTime(calMonth.Year, calMonth.Month, 1),
        _ => new DateTime(calMonth.Year, 1, 1),
    };

    async void CalPrev_Click(object sender, RoutedEventArgs e) => await Shift(-1);
    async void CalNext_Click(object sender, RoutedEventArgs e) => await Shift(+1);
    async void CalToday_Click(object sender, RoutedEventArgs e) => await FocusOn(DateTime.Today);

    async void CalMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || !int.TryParse((string)b.Tag, out var mode) || mode == calMode) return;
        calMode = mode;
        // on garde la date de référence : le jour sélectionné donne le mois et l'année affichés
        calMonth = new DateTime(calSelected.Year, calSelected.Month, 1);
        await LoadCalendarAsync();
    }

    async void CalPlat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready && calInit) await LoadCalendarAsync();
    }

    async Task Shift(int dir)
    {
        switch (calMode)
        {
            case 0: calSelected = calSelected.AddDays(dir); break;
            case 1:
            case 3:
                calMonth = calMonth.AddMonths(dir);
                calSelected = SameMonth(DateTime.Today, calMonth) ? DateTime.Today : calMonth;
                break;
            default:
                calMonth = new DateTime(calMonth.Year + dir, calMonth.Month, 1);
                calSelected = calMonth.Year == DateTime.Today.Year ? DateTime.Today : calMonth;
                break;
        }
        if (calMode == 0) calMonth = new DateTime(calSelected.Year, calSelected.Month, 1);
        await LoadCalendarAsync();
    }

    async Task FocusOn(DateTime date)
    {
        calSelected = date.Date;
        calMonth = new DateTime(date.Year, date.Month, 1);
        await LoadCalendarAsync();
    }

    static bool SameMonth(DateTime a, DateTime b) => a.Year == b.Year && a.Month == b.Month;

    static string Relative(DateTime d)
    {
        int n = (int)(d.Date - DateTime.Today).TotalDays;
        return n switch
        {
            0 => "aujourd'hui",
            1 => "demain",
            -1 => "hier",
            > 1 => $"dans {n} jours",
            _ => $"il y a {-n} jours",
        };
    }

    string PeriodTitle() => calMode switch
    {
        0 => Cap(calSelected.ToString("dddd d MMMM yyyy", FrCulture)),
        1 or 3 => Cap(calMonth.ToString("MMMM yyyy", FrCulture)),
        _ => calMonth.Year.ToString(Inv),
    };

    void PaintModes()
    {
        foreach (var child in CalModes.Children)
        {
            if (child is not Button b) continue;
            bool on = (string)b.Tag == calMode.ToString(Inv);
            b.Background = on ? Res("AccentBrush") : Res("CardBrush");
            b.Foreground = Res("TextBrush");
        }
    }

    CancellationTokenSource calSearchCts = new();

    int calSearchLogN;
    void CalSearchBox_Mouse(object sender, MouseButtonEventArgs e) { if (!CalSearchBox.IsKeyboardFocused) { CalSearchBox.Focus(); Keyboard.Focus(CalSearchBox); e.Handled = true; } }
    void CalSearchBox_Got(object sender, KeyboardFocusChangedEventArgs e) { if (calSearchLogN++ < 6) LogAdd("Sorties (recherche) : champ actif, clavier prêt."); }
    void CalSearchBox_Lost(object sender, KeyboardFocusChangedEventArgs e) { if (calSearchLogN++ < 6) LogAdd("Sorties (recherche) : champ quitté, nouveau focus : " + (e.NewFocus?.GetType().Name ?? "aucun")); }
    readonly System.Windows.Threading.DispatcherTimer calSearchDebounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    bool calSearchWired;
    void CalSearchBox_Changed(object sender, TextChangedEventArgs e)          // la recherche se lance toute seule 0,7 s après la dernière lettre
    {
        if (!calSearchWired) { calSearchWired = true; calSearchDebounce.Tick += (_, _) => { calSearchDebounce.Stop(); _ = CalSearchAsync(); }; }
        calSearchDebounce.Stop();
        if ((CalSearchBox.Text ?? "").Trim().Length >= 2) calSearchDebounce.Start();
    }
    void CalSearchBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) _ = CalSearchAsync(); }
    void CalSearch_Click(object sender, RoutedEventArgs e) => _ = CalSearchAsync();
    void CalSearchClear_Click(object sender, RoutedEventArgs e)
    {
        calSearchCts.Cancel();
        CalSearchBox.Text = ""; CalSearchItems.ItemsSource = null; CalSearchRes.Visibility = Visibility.Collapsed;
    }

    /// <summary>Recherche d'un jeu par son nom dans IGDB (toutes dates) : les sorties à venir d'abord, puis les jeux déjà sortis.</summary>
    async Task CalSearchAsync()
    {
        var q = (CalSearchBox.Text ?? "").Trim();
        if (q.Length < 2) return;
        CalSearchRes.Visibility = Visibility.Visible;
        if (!igdb.HasIgdb) { CalSearchInfo.Text = "Ajoutez vos identifiants IGDB dans Paramètres."; return; }
        calSearchCts.Cancel(); calSearchCts = new CancellationTokenSource();
        var tok = calSearchCts.Token;
        CalSearchInfo.Text = "Recherche de « " + q + " »…";
        try
        {
            var (res, _, _) = await igdb.SearchAsync(q, 1, "", "", "");
            if (tok.IsCancellationRequested) return;
            DateTime D(Game g) => DateTime.TryParse(g.Released, Inv, DateTimeStyles.None, out var d) ? d.Date : DateTime.MinValue;
            var up = res.Where(g => D(g) >= DateTime.Today).OrderBy(D).ToList();
            var past = res.Where(g => D(g) < DateTime.Today).OrderByDescending(D).ToList();
            var list = up.Concat(past).ToList();
            foreach (var g in list) { RefreshStatus(g); StartCover(g, tok); }
            CalSearchItems.ItemsSource = list;
            CalSearchInfo.Text = list.Count == 0 ? "Aucun jeu trouvé pour « " + q + " »." : $"{list.Count} résultat(s) pour « {q} » · {up.Count} à venir, {past.Count} déjà sorti(s)";
        }
        catch (Exception ex) { if (!tok.IsCancellationRequested) CalSearchInfo.Text = "Erreur IGDB : " + ex.Message; }
    }

    async Task LoadCalendarAsync()
    {
        CalTitle.Text = PeriodTitle();
        PaintModes();
        if (!igdb.HasIgdb)
        {
            CalInfo.Text = "Ajoutez vos identifiants IGDB dans Paramètres.";
            return;
        }
        int token = ++calToken;
        var plat = PlatList[Math.Max(0, CalPlat.SelectedIndex)].Value;

        if (calMode == 2)
        {
            await LoadYearAsync(token, plat);
            return;
        }

        DateTime from, to;
        if (calMode == 0) { from = to = calSelected.Date; }
        else { from = new DateTime(calMonth.Year, calMonth.Month, 1); to = from.AddMonths(1).AddDays(-1); }
        var key = $"{from.ToString("yyyy-MM-dd", Inv)}|{to.ToString("yyyy-MM-dd", Inv)}|{plat}";

        if (!calCache.TryGetValue(key, out var games))
        {
            CalInfo.Text = "Chargement des sorties…";
            SetCalendarGames(new List<Game>());
            try
            {
                games = await igdb.ReleasesAsync(from.ToString("yyyy-MM-dd", Inv), to.ToString("yyyy-MM-dd", Inv), plat);
            }
            catch (Exception ex)
            {
                if (token == calToken) CalInfo.Text = "Erreur IGDB : " + ex.Message;
                return;
            }
            if (token != calToken) return;
            calCache[key] = games;
        }
        SetCalendarGames(games);
        int past = games.Count(g => DateTime.TryParse(g.Released, Inv, DateTimeStyles.None, out var d) && d.Date < DateTime.Today);
        if (calMode != 3) CalInfo.Text = $"{games.Count} sortie(s) · {past} déjà sortie(s), {games.Count - past} à venir · les plus attendues d'abord";
    }

    async Task LoadYearAsync(int token, string plat)
    {
        int year = calMonth.Year;
        CalInfo.Text = "Chargement de l'année…";
        RenderCalendar();
        var gate = new SemaphoreSlim(4);
        async Task One(int month)
        {
            var from = new DateTime(year, month, 1);
            var to = from.AddMonths(1).AddDays(-1);
            var key = $"{from.ToString("yyyy-MM", Inv)}|{plat}";
            if (calYearCache.ContainsKey(key)) return;
            await gate.WaitAsync();
            try
            {
                var r = await igdb.ReleasesCountAsync(from.ToString("yyyy-MM-dd", Inv), to.ToString("yyyy-MM-dd", Inv), plat, 8);
                if (token == calToken) { calYearCache[key] = r; RenderCalendar(); }
            }
            catch (Exception ex) { LogAdd($"Calendrier {key} : {ex.Message}"); }
            finally { gate.Release(); }
        }
        await Task.WhenAll(Enumerable.Range(1, 12).Select(One));
        if (token != calToken) return;
        int total = Enumerable.Range(1, 12).Sum(m =>
            calYearCache.TryGetValue($"{year}-{m:00}|{plat}", out var v) ? v.Count : 0);
        CalInfo.Text = $"{total:N0} sorties répertoriées en {year} · cliquez sur un mois pour le détailler";
    }

    void SetCalendarGames(List<Game> games)
    {
        calByDay = games.Where(g => !string.IsNullOrEmpty(g.Released))
            .GroupBy(g => g.Released)
            .ToDictionary(x => x.Key, x => x.ToList());
        RenderCalendar();
    }

    /// <summary>Fil des sorties façon GX Corner : une section par jour (à venir d'abord), grosse date à gauche, cartes à droite.</summary>
    void RenderFeed()
    {
        calCts.Cancel();
        calCts = new CancellationTokenSource();
        CalFeed.Children.Clear();
        bool thisMonth = SameMonth(calMonth, DateTime.Today);
        var days = calByDay.Where(kv => DateTime.TryParse(kv.Key, Inv, DateTimeStyles.None, out var d) && (!thisMonth || d.Date >= DateTime.Today))
            .OrderBy(kv => kv.Key).ToList();
        int total = days.Sum(kv => kv.Value.Count);
        CalEmpty.Visibility = Visibility.Collapsed;
        if (days.Count == 0)
        {
            CalFeed.Children.Add(new TextBlock { Text = "Aucune sortie à venir répertoriée pour cette période.", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 20, 0, 0) });
            return;
        }
        var accent = (SolidColorBrush)Res("AccentBrush");
        foreach (var kv in days)
        {
            var date = DateTime.Parse(kv.Key, Inv);
            var left = new StackPanel { Width = 96, Margin = new Thickness(0, 12, 14, 0) };
            left.Children.Add(new TextBlock { Text = date.ToString("ddd", FrCulture).TrimEnd('.').ToUpperInvariant(), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            left.Children.Add(new TextBlock { Text = date.Day.ToString(Inv), FontSize = 46, FontWeight = FontWeights.Bold, Foreground = date.Date == DateTime.Today ? accent : Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 50 });
            left.Children.Add(new TextBlock { Text = date.ToString("MMM", FrCulture).TrimEnd('.').ToUpperInvariant(), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            left.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
                Background = date.Date == DateTime.Today ? accent : Res("CardBrush"),
                Child = new TextBlock { Text = date.Date == DateTime.Today ? "Aujourd'hui" : Relative(date), FontSize = 11, Foreground = Res("TextBrush") },
            });
            var games = kv.Value;
            foreach (var g in games) { RefreshStatus(g); StartCover(g, calCts.Token); }
            var items = new ItemsControl { ItemsSource = games, ItemTemplate = (DataTemplate)FindResource("GameCard"), ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel))) };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(left, Dock.Left);
            row.Children.Add(left); row.Children.Add(items);
            CalFeed.Children.Add(new Border { BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Child = row, Padding = new Thickness(0, 4, 0, 10) });
        }
        CalInfo.Text = $"{total} sortie(s) à venir · {days.Count} jour(s) · les plus attendues d'abord";
    }

    void RenderCalendar()
    {
        CalTitle.Text = PeriodTitle();
        PaintModes();
        CalMonthBox.Visibility = calMode == 1 ? Visibility.Visible : Visibility.Collapsed;
        CalYearGrid.Visibility = calMode == 2 ? Visibility.Visible : Visibility.Collapsed;
        CalDayBox.Visibility = calMode is 0 or 1 ? Visibility.Visible : Visibility.Collapsed;
        CalFeed.Visibility = calMode == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (calMode == 3) { RenderFeed(); return; }

        if (calMode == 2) { RenderYear(); return; }

        if (calMode == 1)
        {
            CalGrid.Children.Clear();
            int offset = ((int)calMonth.DayOfWeek + 6) % 7;                 // semaine commençant le lundi
            for (int i = 0; i < offset; i++) CalGrid.Children.Add(new Border { Height = 100, BorderThickness = new Thickness(0.5), BorderBrush = Res("LineBrush"), Background = Res("PanelBrush"), Opacity = 0.4 });
            int days = DateTime.DaysInMonth(calMonth.Year, calMonth.Month);
            for (int d = 1; d <= days; d++)
            {
                var date = new DateTime(calMonth.Year, calMonth.Month, d);
                calByDay.TryGetValue(date.ToString("yyyy-MM-dd", Inv), out var list);
                CalGrid.Children.Add(MakeDayCell(date, list ?? new List<Game>()));
            }
        }

        calByDay.TryGetValue(calSelected.ToString("yyyy-MM-dd", Inv), out var dayGames);
        dayGames ??= new List<Game>();
        string when = calSelected.Date < DateTime.Today ? "déjà sortis" : calSelected.Date == DateTime.Today ? "sortent aujourd'hui" : "à venir";
        CalDayTitle.Text = Cap(calSelected.ToString("dddd d MMMM yyyy", FrCulture))
                           + $"  ·  {Relative(calSelected)}  ·  {dayGames.Count} sortie(s) {(dayGames.Count > 0 ? when : "")}".TrimEnd();
        calCts.Cancel();
        calCts = new CancellationTokenSource();
        calGames.Clear();
        foreach (var g in dayGames)
        {
            RefreshStatus(g);
            calGames.Add(g);
            StartCover(g, calCts.Token);
        }
        CalEmpty.Visibility = dayGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void RenderYear()
    {
        var plat = PlatList[Math.Max(0, CalPlat.SelectedIndex)].Value;
        CalYearGrid.Children.Clear();
        for (int m = 1; m <= 12; m++)
        {
            int month = m;
            var first = new DateTime(calMonth.Year, month, 1);
            bool current = SameMonth(first, DateTime.Today);
            var stack = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = Cap(first.ToString("MMMM", FrCulture)), FontSize = 16, FontWeight = FontWeights.SemiBold,
                Foreground = current ? Res("AccentBrush") : Res("TextBrush"),
            });
            bool have = calYearCache.TryGetValue($"{first.ToString("yyyy-MM", Inv)}|{plat}", out var data);
            var cnt = new TextBlock
            {
                Text = have ? data.Count.ToString("N0", FrCulture) : "…", FontSize = 13, Foreground = Res("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(cnt, 1);
            head.Children.Add(cnt);
            stack.Children.Add(head);
            if (have)
            {
                foreach (var g in data.Games.Take(6))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = (GetStatus(g.Id) != null ? "★ " : "• ") + g.Name, FontSize = 12, Margin = new Thickness(0, 3, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Res("TextBrush"), ToolTip = g.Name,
                    });
                }
                if (data.Count > 6)
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"+ {data.Count - 6:N0} autres", FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
                        Foreground = Res("MutedBrush"),
                    });
            }
            var tile = new Border
            {
                Margin = new Thickness(4), Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(10),
                MinHeight = 170, Cursor = Cursors.Hand, Child = stack, BorderThickness = new Thickness(1),
                Background = Res("PanelBrush"), BorderBrush = current ? Res("AccentBrush") : Res("LineBrush"),
                Opacity = first.AddMonths(1) <= DateTime.Today ? 0.7 : 1,
            };
            tile.MouseLeftButtonUp += async (_, _) =>
            {
                calMode = 1;
                calMonth = first;
                calSelected = SameMonth(first, DateTime.Today) ? DateTime.Today : first;
                await LoadCalendarAsync();
            };
            CalYearGrid.Children.Add(tile);
        }
    }

    Border MakeDayCell(DateTime date, List<Game> list)
    {
        bool today = date == DateTime.Today;
        bool past = date < DateTime.Today;
        bool selected = date == calSelected.Date;
        bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

        var stack = new StackPanel();
        var top = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // numéro du jour : pastille pleine pour aujourd'hui
        var num = new Border
        {
            MinWidth = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left,
            Background = today ? Res("AccentBrush") : Brushes.Transparent,
            Child = new TextBlock
            {
                Text = date.Day.ToString(), FontSize = 12, FontWeight = today ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = today ? Brushes.White : (list.Count > 0 ? Res("TextBrush") : Res("MutedBrush")),
            },
        };
        top.Children.Add(num);
        if (list.Count > 0)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 1), VerticalAlignment = VerticalAlignment.Center,
                Background = Res("LineBrush"),
                Child = new TextBlock { Text = list.Count.ToString(), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") },
            };
            Grid.SetColumn(pill, 1);
            top.Children.Add(pill);
        }
        stack.Children.Add(top);

        foreach (var g in list.Take(2))
        {
            bool mine = GetStatus(g.Id) != null;
            stack.Children.Add(new TextBlock
            {
                Text = (mine ? "★ " : "") + g.Name, FontSize = 11, Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = mine ? FromHex("#facc15") : Res("TextBrush"), ToolTip = g.Name,
            });
        }
        if (list.Count > 2)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"+ {list.Count - 2} autre(s)", FontSize = 10, Margin = new Thickness(0, 2, 0, 0),
                Foreground = Res("MutedBrush"),
            });
        }

        Brush normal = selected ? Res("CardBrush") : (weekend ? Res("PanelBrush") : Res("BgBrush"));
        var cell = new Border
        {
            Height = 100, Padding = new Thickness(7, 6, 7, 4), Cursor = Cursors.Hand, Child = stack,
            BorderThickness = new Thickness(selected ? 2 : 0.5),
            BorderBrush = selected ? Res("AccentBrush") : Res("LineBrush"),
            Background = normal, Opacity = past && !selected ? 0.55 : 1,
        };
        cell.MouseEnter += (_, _) => { if (!selected) cell.Background = Res("CardBrush"); };
        cell.MouseLeave += (_, _) => cell.Background = normal;
        cell.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { calMode = 0; calSelected = date; _ = LoadCalendarAsync(); }   // double-clic : vue du jour
        };
        cell.MouseLeftButtonUp += (_, _) =>
        {
            if (calSelected == date) return;
            calSelected = date;
            RenderCalendar();
        };
        return cell;
    }
}
