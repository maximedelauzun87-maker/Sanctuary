using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Page « Succès » : progression des jeux du compte Exophase (Steam, PlayStation, Xbox, Nintendo, Epic, Ubisoft, EA, GOG…).</summary>
public partial class MainWindow
{
    AchStore achStore = AchStore.Load();
    bool achBusy;

    static readonly string[] AchSortList =
    {
        "Derniers jeux joués", "Progression (la plus haute d'abord)", "Presque terminés (reste le moins à faire)",
        "Terminés d'abord", "Nom (A → Z)", "Nom (Z → A)", "Plus de succès débloqués", "Plus de succès à débloquer",
    };

    string achState = "all";
    static readonly (string Key, string Label)[] AchStates =
    {
        ("all", "Tous"), ("done", "💎 Terminés (100 %)"), ("going", "⏳ En cours"), ("new", "🆕 Pas commencés"),
    };

    /// <summary>Filtre « organiser les jeux » : puces Tous / Terminés / En cours / Pas commencés avec leur nombre.</summary>
    void BuildAchStateChips(List<AchGame> baseList)
    {
        AchStateChips.Children.Clear();
        foreach (var (key, label) in AchStates)
        {
            int n = baseList.Count(g => MatchAchState(g, key));
            var chip = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                Background = achState == key ? Res("AccentBrush") : Res("CardBrush"),
                Child = new TextBlock { Text = $"{label} · {n}", FontSize = 12, Foreground = Res("TextBrush") },
            };
            chip.MouseLeftButtonUp += (_, _) => { achState = key; ApplyAchView(); };
            AchStateChips.Children.Add(chip);
        }
    }

    static bool MatchAchState(AchGame g, string key) => key switch
    {
        "done" => g.Complete || g.Platinum,
        "going" => g.Earned > 0 && !(g.Complete || g.Platinum),
        "new" => g.Earned == 0,
        _ => true,
    };

    // filtre par plateforme : texte recherché dans la plateforme indiquée par Exophase
    static readonly (string Label, string[] Keys)[] AchPlatforms =
    {
        ("Toutes les plateformes", null), ("Steam", new[] { "steam" }), ("PlayStation", new[] { "psn", "playstation", "ps3", "ps4", "ps5", "vita" }),
        ("RPCS3", new[] { "rpcs3" }), ("Xbox", new[] { "xbox" }), ("Nintendo", new[] { "nintendo", "switch" }), ("Epic", new[] { "epic" }),
        ("Ubisoft", new[] { "ubisoft", "uplay" }), ("EA", new[] { "ea", "origin", "electronic" }), ("GOG", new[] { "gog" }),
        ("Retro", new[] { "retro" }), ("Google Play", new[] { "gplay", "google" }), ("Meta Quest", new[] { "quest" }),
    };

    void InitAch()
    {
        Fill(AchSource, AchPlatforms.Select(p => p.Label).ToArray());
        Fill(AchSort, AchSortList);
    }

    void OpenAchPage()
    {
        ApplyAchView();
        _ = AutoRefreshAchAsync(true);
    }

    void AchView_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready) ApplyAchView();
    }

    void AchHide_Click(object sender, RoutedEventArgs e) => ApplyAchView();

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> normCache = new();
    static readonly Regex normRx = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>Nom réduit à ses lettres et chiffres (pour comparer deux titres). Résultat gardé en mémoire : cette fonction est appelée des dizaines de milliers de fois à chaque affichage de la bibliothèque.</summary>
    internal static string NormName(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (normCache.TryGetValue(s, out var hit)) return hit;
        var r = normRx.Replace(s.ToLowerInvariant().Replace("™", "").Replace("®", ""), "");
        if (normCache.Count > 60000) normCache.Clear();
        normCache[s] = r; return r;
    }

    /// <summary>Bandeau de statistiques façon gaming au-dessus de la liste (selon les filtres affichés).</summary>
    static string AchFamily(string d)
    {
        var n = (d ?? "").ToLowerInvariant();
        if (n.Contains("rpcs3")) return "RPCS3";
        if (n.Contains("quest")) return "Meta Quest";
        if (n.Contains("steam")) return "Steam";
        if (n.Contains("psn") || n.Contains("playstation") || n.Contains("ps3") || n.Contains("ps4") || n.Contains("ps5") || n.Contains("vita")) return "PlayStation";
        if (n.Contains("xbox")) return "Xbox";
        if (n.Contains("nintendo") || n.Contains("switch")) return "Nintendo";
        if (n.Contains("epic")) return "Epic";
        if (n.Contains("ubisoft") || n.Contains("uplay")) return "Ubisoft";
        if (n == "ea" || n.Contains("origin") || n.Contains("electronic")) return "EA";
        if (n.Contains("gog")) return "GOG";
        if (n.Contains("retro")) return "RetroAchievements";
        if (n.Contains("gplay") || n.Contains("google")) return "Google Play";
        return string.IsNullOrWhiteSpace(d) ? "Autres" : d;
    }

    /// <summary>Carte « Exophase » : total de trophées/succès du compte + détail par plateforme avec logos.</summary>
    void BuildExoCard()
    {
        var sum = achStore.ExoSummary;
        int rpEarned = achStore.Rpcs3.Where(g => g.Total > 0).Sum(g => g.Earned);
        bool hasRp = achStore.Rpcs3.Any(g => g.Total > 0);
        int metaEarned = (achStore.Meta ?? new()).Where(g => g.Total > 0).Sum(g => g.Earned);
        bool hasMeta = (achStore.Meta ?? new()).Any(g => g.Total > 0);
        if (string.IsNullOrWhiteSpace(sum) && !hasRp && !hasMeta) return;
        var parts = string.IsNullOrWhiteSpace(sum)
            ? new List<string> { (rpEarned + metaEarned).ToString("N0") + " trophées/succès" }
            : sum.Split(new[] { "  ·  " }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
        if (hasRp) parts.Add($"RPCS3 {rpEarned:N0}");
        if (hasMeta) parts.Add($"Meta Quest {metaEarned:N0}");
        var m = Regex.Match(parts[0], @"[\d\s\u00a0.,]+");
        var total = m.Success ? m.Value.Trim() : parts[0];
        var gold = Color.FromRgb(0xff, 0xc8, 0x00);

        var left = new StackPanel { Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = "TOUTES MES PLATEFORMES", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush") });
        left.Children.Add(new TextBlock { Text = total, FontSize = 40, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(gold),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = gold, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6 } });
        left.Children.Add(new TextBlock { Text = "trophées et succès au total", FontSize = 12, Foreground = Res("MutedBrush") });

        var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PlayStation"] = "#2f6fd0", ["Xbox"] = "#107c10", ["Steam"] = "#3b6a8f", ["EA"] = "#ff4747", ["RetroAchievements"] = "#1f6feb",
            ["Google Play"] = "#1e9d4a", ["Meta Quest"] = "#0a7cff", ["GOG"] = "#7b3fa0", ["Ubisoft"] = "#0070ff", ["Epic"] = "#8a8f98", ["Nintendo"] = "#e60012", ["RPCS3"] = "#2f6fd0",
        };
        // pourcentage fait par plateforme : succès obtenus / succès possibles sur les jeux de la plateforme
        var prog = achStore.Exo.Concat(achStore.Rpcs3).Concat(achStore.Meta ?? new()).GroupBy(g => AchFamily(g.Detail)).ToDictionary(x => x.Key, x => (E: x.Sum(g => g.Earned), T: x.Sum(g => g.Total), N: x.Count()), StringComparer.OrdinalIgnoreCase);
        var pcRow = new StackPanel { Orientation = Orientation.Horizontal };
        var conRow = new StackPanel { Orientation = Orientation.Horizontal };
        var emuRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var p in parts.Skip(1))
        {
            var mm = Regex.Match(p, @"^(.*?)\s+([\d\s\u00a0.,]+)$");
            if (!mm.Success) continue;
            var label = mm.Groups[1].Value;
            var col = new StackPanel { Margin = new Thickness(14, 10, 14, 8), MinWidth = 70 };
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(PlatformIcons.Create(label, 22, Res("MutedBrush")));
            line.Children.Add(new TextBlock { Text = mm.Groups[2].Value.Trim(), FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            col.Children.Add(line);
            col.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            var hex = colors.TryGetValue(label, out var h) ? h : "#64748b";
            if (prog.TryGetValue(label, out var pr) && pr.T > 0)
            {
                int pc = (int)Math.Round(100.0 * pr.E / pr.T);
                col.Children.Add(new TextBlock { Text = pc + " %", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = FromHex(hex == "#8a8f98" ? "#c7d5e0" : hex), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
                    ToolTip = $"{pr.E:N0} / {pr.T:N0} succès · {pr.N} jeu(x)" });
                col.Children.Add(new ProgressBar { Value = pc, Maximum = 100, Height = 4, Margin = new Thickness(0, 3, 0, 0), BorderThickness = new Thickness(0), Foreground = FromHex(hex), Background = Res("LineBrush") });
            }
            // clic : n'afficher que les jeux de cette plateforme (re-clic : tous les jeux)
            var filterLabel = label == "RetroAchievements" ? "Retro" : label;
            int fi = Array.FindIndex(AchPlatforms, x => x.Label.Equals(filterLabel, StringComparison.OrdinalIgnoreCase));
            bool active = fi > 0 && AchSource.SelectedIndex == fi;
            var tile = new Border { Child = col, BorderThickness = new Thickness(0, 0, 0, 4), BorderBrush = FromHex(hex), Background = active ? Res("AccentBrush") : Res("CardBrush"), Margin = new Thickness(0, 0, 1, 0),
                Cursor = fi > 0 ? Cursors.Hand : Cursors.Arrow, ToolTip = fi > 0 ? (active ? "Cliquer pour afficher tous les jeux" : "Afficher les jeux " + label) : null };
            if (fi > 0) tile.MouseLeftButtonUp += (_, _) => { AchSource.SelectedIndex = active ? 0 : fi; };
            (label == "RPCS3" || label == "RetroAchievements" ? emuRow : label is "PlayStation" or "Xbox" or "Nintendo" or "Meta Quest" ? conRow : pcRow).Children.Add(tile);
        }
        StackPanel Section(string title, StackPanel row)
        {
            var sec = new StackPanel { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Bottom };
            sec.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush"), Margin = new Thickness(4, 0, 0, 2) });
            sec.Children.Add(row);
            return sec;
        }
        var plats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Stretch };
        if (pcRow.Children.Count > 0) plats.Children.Add(Section("PC", pcRow));
        if (conRow.Children.Count > 0) plats.Children.Add(Section("CONSOLES", conRow));
        if (emuRow.Children.Count > 0) plats.Children.Add(Section("ÉMULATION", emuRow));
        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(left); body.Children.Add(plats);
        AchStats.Children.Add(new Border
        {
            Child = body, Padding = new Thickness(20, 8, 0, 0), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(10), ClipToBounds = true,
            Background = Res("PanelBrush"), BorderBrush = new SolidColorBrush(Color.FromArgb(0x77, gold.R, gold.G, gold.B)), BorderThickness = new Thickness(1),
        });
    }


    void ApplyAchView()
    {
        IEnumerable<AchGame> all = achStore.AllGames;
        var keys = AchPlatforms[Math.Max(0, Math.Min(AchSource.SelectedIndex, AchPlatforms.Length - 1))].Keys;
        if (keys != null)
            all = all.Where(g => keys.Any(k => k == "ea"
                ? Regex.IsMatch(g.Detail ?? "", @"(?<![a-z])ea(?![a-z])", RegexOptions.IgnoreCase)      // « ea » seul : pas « st-ea-m »
                : (g.Detail ?? "").Contains(k, StringComparison.OrdinalIgnoreCase)));
        all = all.Where(g => g.Total > 0);                       // jeux sans aucun succès (0 / 0) : non affichés
        if (AchHideZero.IsChecked == true) all = all.Where(g => g.Earned > 0);
        var list = all.ToList();
        BuildAchStateChips(list);
        list = list.Where(g => MatchAchState(g, achState)).ToList();

        list = AchSort.SelectedIndex switch
        {
            1 => list.OrderByDescending(g => g.Percent).ThenByDescending(g => g.Total).ThenBy(g => g.Name).ToList(),
            2 => list.Where(g => !g.Complete && g.Earned > 0).OrderBy(g => g.Total - g.Earned).ThenByDescending(g => g.Percent).ToList(),
            3 => list.OrderByDescending(g => g.Complete || g.Platinum).ThenByDescending(g => g.Percent).ThenBy(g => g.Name).ToList(),
            4 => list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            5 => list.OrderByDescending(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            6 => list.OrderByDescending(g => g.Earned).ThenBy(g => g.Name).ToList(),
            7 => list.OrderByDescending(g => g.Total - g.Earned).ThenBy(g => g.Name).ToList(),
            _ => list.OrderByDescending(g => g.Last).ThenBy(g => g.Name).ToList(),   // derniers jeux joués
        };

        AchList.ItemsSource = list;
        AttachAchCovers(list);

        AchStats.Children.Clear();
        BuildExoCard();            // barre des plateformes (total + pourcentage) ; les autres cartes de statistiques sont retirées

        // résumé
        AchSummary.Text = "";                 // remplacé par la carte Exophase du bandeau
        AchInfo.Text = list.Count > 0 ? $"{list.Count} jeu(x)" : "";

        AchEmpty.Text = achStore.Exo.Count + achStore.Rpcs3.Count > 0
            ? "Aucun jeu ne correspond."
            : "Aucune donnée pour l'instant.\nRenseignez votre pseudo de profil dans Paramètres : vos succès se mettent à jour automatiquement.";
        AchEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ actualisation automatique (sans bouton)
    DispatcherTimer achTimer; DateTime homeRefreshedAt = DateTime.MinValue;

    /// <summary>Lance l'actualisation automatique : au démarrage, à l'ouverture de la page Succès si les données ont plus de 15 min, puis toutes les 5 min.</summary>
    void StartAchAuto()
    {
        _ = AutoRefreshAchAsync(true);          // au démarrage : relu seulement si les données ont plus de 30 min (sinon on garde celles en mémoire)
        achTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        Activated += (_, _) =>
        {
            // retour sur Sanctuary : l'accueil se met à jour tout de suite (sans attendre les lectures réseau)
            if (page == "home" && (DateTime.Now - homeRefreshedAt).TotalSeconds > 2) { homeRefreshedAt = DateTime.Now; try { OpenHomePage(); } catch { } }
            _ = AutoRefreshAchAsync(true);
        };      // retour sur Sanctuary : on actualise si les données ont plus de 3 min
        achTimer.Tick += (_, _) => { if (IsVisible || livePlaying.Count > 0 || AnyEmulatorRunning()) _ = AutoRefreshAchAsync(!(livePlaying.Count > 0 || AnyEmulatorRunning())); };          // fenêtre cachée et aucun jeu lancé : pas de requêtes réseau (retour sur Sanctuary : actualisation immédiate)
        achTimer.Start();
    }

    /// <summary>Actualisation immédiate (bouton ⟳ de la fiche d'un jeu).</summary>
    internal Task RefreshAchNowAsync() => AutoRefreshAchAsync(false);

    DateTime achRaAt = DateTime.MinValue;
    async Task AutoRefreshAchAsync(bool onlyIfStale)
    {
        if (achBusy) return;
        achBusy = true;
        var unlockBefore = new Dictionary<string, double>();
        try { foreach (var a0 in achStore.AllGames) unlockBefore[AchKey(a0)] = a0.Last; } catch { }
        try
        {
            // RPCS3 : lecture locale, instantanée
            if (rpcs3.Configured)
            {
                try
                {
                    achStore.Rpcs3 = await Task.Run(() => rpcs3.Games());
                    achStore.Rpcs3Updated = Fr.Now;
                    achStore.Combine();
                }
                catch (Exception ex) { LogAdd("RPCS3 : " + ex.Message); }
            }
            // Exophase : lecture en arrière-plan (fenêtre invisible)
            if (exo.Configured && !(onlyIfStale && Fr.Now - achStore.ExoUpdated < 30 * 60))
            {
                ExophaseWindow.Silent = true;
                try
                {
                    var (total, parts) = await exo.SummaryAsync();
                    achStore.ExoSummary = $"{total} trophées/succès  ·  " + string.Join("  ·  ", parts.Where(p => p.Count > 0).Select(p => $"{p.Label} {p.Count:N0}"));
                    achStore.ExoUpdated = Fr.Now;
                    try
                    {
                        achStore.Exo = await exo.GamesAsync(); achStore.Combine();
                        _ = SyncFromExophase();
                        // total et détail par plateforme calculés à partir de la liste de TOUS les jeux (plus fiable que le texte de la page du profil)
                        var byPlat = achStore.Exo.GroupBy(g => AchFamily(g.Detail)).Select(x => (Label: x.Key, Count: x.Sum(g => g.Earned))).Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToList();
                        int fromGames = byPlat.Sum(x => x.Count);
                        int.TryParse(Regex.Replace(total ?? "", @"[^\d]", ""), out var fromPage);
                        LogAdd($"Succès : total page {fromPage:N0} · somme des jeux {fromGames:N0} · " + string.Join(", ", byPlat.Select(x => $"{x.Label} {x.Count:N0}")));
                        if (fromGames > 0 && fromPage == 0)         // la page du profil reste la référence ; la somme des jeux sert de secours
                            achStore.ExoSummary = $"{fromGames:N0} trophées/succès  ·  " + string.Join("  ·  ", byPlat.Select(x => $"{x.Label} {x.Count:N0}"));
                    }
                    catch (Exception gx) { LogAdd("Exophase (jeux) : " + gx.Message); }
                    try { var rt = await exo.RetroTimesAsync(); if (rt.Count > 0) achStore.RetroTimes = rt; }          // temps de jeu des jeux émulés (profil Exophase Retro)
                    catch (Exception rx2) { LogAdd("Exophase Retro : " + rx2.Message); }
                }
                catch (Exception ex) { LogAdd("Exophase : " + ex.Message); }
                finally { ExophaseWindow.Silent = false; }
            }
            // RetroAchievements : jeux et progression lus directement via l'API (le filtre « Retro » en a besoin)
            try { if (!(onlyIfStale && achStore.Ra != null && achStore.Ra.Count > 0 && (DateTime.Now - achRaAt).TotalMinutes < 30)) { achStore.Ra = await Sources.RaGamesAsync(); achRaAt = DateTime.Now; achStore.Combine(); _ = SyncFromExophase(); } }
            catch (Exception rx) { LogAdd("RetroAchievements : " + rx.Message); }
            achStore.Save();
            try { AutoBeatFromAch(); } catch (Exception bx) { LogAdd("100 % complété : " + bx.Message); }
            if (page == "ach") ApplyAchView();
            if (page == "home") { homeRefreshedAt = DateTime.Now; try { OpenHomePage(); } catch { } }          // dernières parties lues sur Exophase : l'accueil suit
        }
        finally { achBusy = false; }
    }

    readonly HashSet<int> achCoverStarted = new();
    readonly SemaphoreSlim achGate = new(3);
    Dictionary<string, Game> achMap;
    static string AchMapFile => System.IO.Path.Combine(Paths.Data, "ach_map.json");

    static string AchKey(AchGame a) => NormName(a.Name) + "|" + NormName(a.Detail ?? "");

    /// <summary>Identifiant IGDB de la plateforme indiquée par Exophase (0 si inconnue).</summary>
    static int PlatformId(string detail)
    {
        var d = NormName(detail ?? "");
        if (d.Length == 0) return 0;
        (string Key, int Id)[] map =
        {
            ("playstation5", 187), ("ps5", 187), ("playstation4", 18), ("ps4", 18), ("playstation3", 16), ("ps3", 16),
            ("playstation2", 15), ("ps2", 15), ("playstationvita", 19), ("vita", 19), ("psp", 17), ("playstation", 27), ("ps1", 27), ("psone", 27),
            ("xboxseries", 186), ("xboxone", 1), ("xbox360", 14), ("xbox", 80),
            ("switch", 7), ("wiiu", 10), ("wii", 11), ("3ds", 8), ("nintendods", 9), ("gamecube", 105), ("nintendo64", 83),
            ("steam", 4), ("epic", 4), ("gog", 4), ("pc", 4), ("windows", 4), ("ubisoft", 4), ("ea", 4),
        };
        foreach (var (k, id) in map) if (d.Contains(k)) return id;
        return 0;
    }

    static bool SamePlatform(Game g, string plat) =>
        plat.Length > 0 && g.Platforms.Any(p => { var np = NormName(p); return np.Length > 0 && (plat.Contains(np) || np.Contains(plat)); });

    /// <summary>Retrouve la fiche IGDB d'un jeu Exophase (même résultat pour la jaquette et pour la page du jeu) ; null si aucune correspondance sûre.</summary>
    internal async Task<Game> ResolveAchAsync(AchGame a)
    {
        var key = AchKey(a);
        achMap ??= Json.Read<Dictionary<string, Game>>(AchMapFile) ?? new Dictionary<string, Game>();
        // jeu émulé (RetroAchievements PS1 / PS2) : c'est la fiche du jeu détecté dans le dossier de ROM, pas un homonyme plus récent (« God of War » 2005, pas 2018)
        try
        {
            if (a.Source == "ra")
            {
                var ck = PlatformIcons.KeyOf(a.Detail ?? "");
                var nn = NormName(a.Name);
                var ee = emuCache.Entries.FirstOrDefault(x => EmuEnabled.Contains(x.Console) && (ck == "pad" || x.Console == ck) && (NormName(x.Title) == nn || (x.Game != null && NormName(x.Game.Name) == nn)));
                if (ee != null)
                {
                    // d'abord la fiche de la collection de la console (PCSX2 / DuckStation) : c'est celle que la bibliothèque affiche, avec sa jaquette
                    var ecol = colStore.Collections.FirstOrDefault(k => PlatformIcons.KeyOf(k.Name) == ee.Console);
                    if (ecol != null)
                    {
                        var cids = ecol.Games.Where(x => NormName(x.Name) == nn).Select(x => x.Id).ToHashSet();
                        Game cg = null;
                        lock (lib.Lock) cg = lib.Games.Values.FirstOrDefault(x => cids.Contains(x.Id));
                        cg ??= ecol.Games.FirstOrDefault(x => NormName(x.Name) == nn);
                        if (cg != null) { lock (achMap) achMap[key] = cg; return cg; }
                    }
                    Game eg = ee.Game;
                    if (eg == null) { var lid = LocalId(ee.Title + "|" + ee.Console).ToString(); lock (lib.Lock) lib.Games.TryGetValue(lid, out eg); }
                    if (eg != null) { lock (lib.Lock) if (lib.Games.TryGetValue(eg.Id.ToString(), out var inLib2)) eg = inLib2; lock (achMap) achMap[key] = eg; return eg; }
                }
            }
        }
        catch { }
        lock (achMap) if (achMap.TryGetValue(key, out var cached) && cached != null)
        {
            // si le jeu est dans la bibliothèque, on reprend l'objet de la bibliothèque (jaquette déjà chargée, statut à jour)
            lock (lib.Lock) if (lib.Games.TryGetValue(cached.Id.ToString(), out var inLib)) return inLib;
            return cached;
        }

        var plat = NormName(a.Detail ?? "");
        // 1) la bibliothèque : nom identique ou contenu (« 007: … » / « James Bond 007: … »), de préférence sur la bonne plateforme
        List<Game> libCands;
        var n = NormName(a.Name);
        lock (lib.Lock)
            libCands = lib.Games.Values.Where(g => NormName(g.Name) == n
                || AchSources.ContainsSameGame(n, NormName(g.Name)) || AchSources.ContainsSameGame(NormName(g.Name), n)).ToList();
        var lm = PickGame(libCands, a);
        if (lm != null && (NormName(lm.Name) == n || plat.Length == 0 || SamePlatform(lm, plat))) return Remember(key, lm);

        // 2) IGDB : d'abord sur la plateforme du jeu, puis sans filtre
        var title = System.Text.RegularExpressions.Regex.Replace(a.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Trim();
        var pid = PlatformId(a.Detail);
        var queries = new List<(string q, string p)>();
        if (pid > 0) queries.Add((title, pid.ToString()));
        queries.Add((title, ""));
        var colon = title.IndexOf(':');
        if (colon > 3) queries.Add((title.Substring(colon + 1).Trim(), pid > 0 ? pid.ToString() : ""));
        var pool = new List<Game>(libCands);
        foreach (var (q, p) in queries)
        {
            try
            {
                var (res, _, _) = await igdb.SearchAsync(q, 1, "-added", "", p);
                pool.AddRange(res);
                var best = PickGame(pool.GroupBy(x => x.Id).Select(x => x.First()).ToList(), a);
                if (best != null) { ApplyLibStatus(best); return Remember(key, best); }
            }
            catch (Exception ex) { LogAdd($"IGDB « {a.Name} » : {ex.Message}"); break; }
        }
        return null;
    }

    /// <summary>Entrées de la page Succès qui correspondent à ce jeu : même fiche IGDB que celle retrouvée depuis Succès, ou même nom exact. Plus aucun rapprochement approximatif.</summary>
    static string AchLoose(string name)
    {
        var n = NormName(name ?? "");
        bool again = true;
        while (again)
        {
            again = false;
            foreach (var suf in new[] { "hd", "remastered", "remaster", "remake", "definitiveedition", "enhancededition", "gameoftheyearedition", "goty", "deluxeedition", "completeedition", "anniversaryedition", "ultimateedition", "directorscut", "edition" })
                if (n.EndsWith(suf) && n.Length > suf.Length + 3) { n = n.Substring(0, n.Length - suf.Length); again = true; break; }
        }
        return n.StartsWith("the") && n.Length > 7 ? n.Substring(3) : n;
    }

    internal List<AchGame> AchGamesFor(Game g)
    {
        achMap ??= Json.Read<Dictionary<string, Game>>(AchMapFile) ?? new Dictionary<string, Game>();
        var n = NormName(g.Name);
        var hits = new List<AchGame>();
        foreach (var a in achStore.AllGames)
        {
            Game mapped;
            lock (achMap) achMap.TryGetValue(AchKey(a), out mapped);
            bool sameCard = mapped != null && mapped.Id == g.Id;
            bool sameName = NormName(a.Name) == n && (mapped == null || mapped.Id == g.Id);
            // un lien mémorisé ne suffit pas : le nom de la fiche de succès doit ressembler à celui du jeu (sinon un ancien lien erroné affichait les succès d'un autre jeu)
            if (sameCard && !sameName && AchLoose(a.Name) != AchLoose(g.Name))
            {
                var na = NormName(a.Name);
                if (!(na.Length >= 6 && n.Length >= 6 && (AchSources.ContainsSameGame(na, n) || AchSources.ContainsSameGame(n, na)))) sameCard = false;
            }
            if (sameCard || sameName) hits.Add(a);
        }
        // aucun résultat exact : on retente sans « HD », « Remastered », « Definitive Edition »… (« Goo Saga HD » = « Goo Saga »)
        if (hits.Count == 0)
        {
            var ln = AchLoose(g.Name);
            if (ln.Length >= 4)
                foreach (var a in achStore.AllGames)
                {
                    Game mapped;
                    lock (achMap) achMap.TryGetValue(AchKey(a), out mapped);
                    if (mapped != null && mapped.Id != g.Id) continue;
                    if (AchLoose(a.Name) == ln) hits.Add(a);
                }
        }
        // une seule plateforme à la fois : celle du jeu de la bibliothèque si possible, sinon la plus récente
        if (hits.Count > 1)
        {
            var onPlat = hits.Where(a => SamePlatform(g, NormName(a.Detail ?? ""))).ToList();
            hits = onPlat.Count > 0 ? onPlat : hits;
        }
        return hits.OrderByDescending(a => a.Last).ToList();
    }

    Game Remember(string key, Game g)
    {
        lock (achMap) achMap[key] = g;
        try { lock (achMap) Json.Write(AchMapFile, achMap); } catch { }
        return g;
    }

    /// <summary>Jaquettes : chaque jeu est relié à sa fiche IGDB (en arrière-plan), puis on réutilise sa jaquette.</summary>
    readonly Dictionary<string, System.Windows.Media.Imaging.BitmapSource> achCoverCache = new();

    void SetAchCover(AchGame ag, System.Windows.Media.Imaging.BitmapSource c)
    {
        ag.Cover = c;
        if (c != null) achCoverCache[AchKey(ag)] = c;
    }

    void AttachAchCovers(List<AchGame> list)
    {
        // les objets AchGame sont recréés à chaque actualisation : on remet tout de suite les jaquettes déjà connues
        foreach (var a in list)
            if (a.Cover == null && achCoverCache.TryGetValue(AchKey(a), out var known)) a.Cover = known;

        foreach (var a in list.Where(x => x.Cover == null).ToList())
        {
            var ag = a;
            _ = Task.Run(async () =>
            {
                await achGate.WaitAsync();
                try
                {
                    var g = await ResolveAchAsync(ag);
                    if (g == null) return;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (g.Cover != null) { SetAchCover(ag, g.Cover); return; }
                        g.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(Game.Cover) && g.Cover != null) SetAchCover(ag, g.Cover); };
                        achCoverStarted.Add(g.Id);
                        _ = covers.LoadAsync(g, CancellationToken.None);
                    });
                }
                catch (Exception ex) { LogAdd($"Jaquette {ag.Name} : {ex.Message}"); }
                finally { achGate.Release(); }
            });
        }
    }

    /// <summary>Choisit la fiche IGDB la plus proche d'un jeu Exophase (nom, puis plateforme, puis bibliothèque) ; null sans correspondance de nom.</summary>
    static Game PickGame(IList<Game> cands, AchGame a)
    {
        if (cands == null || cands.Count == 0) return null;
        var title = System.Text.RegularExpressions.Regex.Replace(a.Name ?? "", @"\s*[\(\[].*?[\)\]]", "").Trim();
        var nt = NormName(title);
        var plat = NormName(a.Detail ?? "");
        int Score(Game g)
        {
            var ng = NormName(g.Name);
            int s = 0;
            if (ng == nt) s += 100;
            else if (ng.Length >= 6 && nt.Length >= 6 && (ng.Contains(nt) || nt.Contains(ng))) s += 40;
            else return -1;                         // le nom ne correspond pas : jamais cette fiche
            if (SamePlatform(g, plat)) s += 20;
            if (g.Status != null) s += 25;
            return s;
        }
        var best = cands.Select((g, i) => (g, i, sc: Score(g))).Where(x => x.sc >= 0)
            .OrderByDescending(x => x.sc).ThenBy(x => x.i).FirstOrDefault();
        return best.g;
    }

    /// <summary>Clic sur un jeu : ouvre la liste de ses succès / trophées (débloqués ou non).</summary>
    void AchRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not AchGame a) return;
        new AchGridWindow(this, this, a).Show();
    }

    /// <summary>Ouvre la page IGDB du jeu (bouton « Ouvrir la page du jeu » de la liste des succès).</summary>
    internal async Task OpenGameForAchAsync(AchGame a)
    {
        try
        {
            SetStatus($"Recherche de « {a.Name} »…");
            var g = await ResolveAchAsync(a);
            if (g == null) { SetStatus($"✖ Aucune fiche IGDB sûre pour « {a.Name} »."); return; }
            ApplyLibStatus(g);
            OpenDetail(g);
            SetStatus($"Fiche ouverte : {g.Name}");
        }
        catch (Exception ex) { LogAdd($"Fiche {a.Name} : {ex.Message}"); SetStatus("✖ " + ex.Message); }
    }
}
