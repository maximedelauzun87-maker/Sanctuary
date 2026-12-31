using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Panneau de filtres à la manière de Steam : sections repliables avec cases à cocher et nombre de jeux, à droite de la bibliothèque. Dans une section les choix s'additionnent (OU), entre sections ils se combinent (ET).</summary>
public partial class MainWindow
{
    /// <summary>Une section du panneau : comment trouver les valeurs d'un jeu (genres, studios…) et comment les afficher.</summary>
    class FGroup
    {
        public string Id, Title;
        public Func<Game, IEnumerable<string>> Values;
        public Func<string, string> Label = v => v;
        public List<(string V, string L)> Fixed;          // liste fixe (sinon la liste vient des jeux de la bibliothèque)
        public int Top = 8;
        public bool Search, Open, ByValueDesc, ShowAll;
        public string Query = "", Sig = "";
        public StackPanel Body;
    }

    readonly Dictionary<string, HashSet<string>> fSel = new();
    List<FGroup> fGroups;
    List<Game> fLastAll = new();
    bool fSideBuilt, fTimeBusy;
    TextBlock fNote;
    DateTime fTimeAt = DateTime.MinValue;
    Dictionary<int, int> fTimeBucket = new();
    readonly Dictionary<int, List<string>> fPlatMap = new();
    string fPlatMapSig = "";
    readonly Dictionary<string, TextBlock> fCounts = new();
    readonly Dictionary<string, CheckBox> fChecks = new();

    static readonly (string Label, int Bit)[] FilterModeDefs = { ("Solo", 2), ("Multijoueur", 4), ("Coopération", 8), ("Écran partagé", 16), ("Massivement multijoueur", 32), ("Battle royale", 64) };

    readonly Dictionary<int, string[]> fExtraVals = new();
    TextBlock fExtrasLink;
    bool fExtrasRun, fExtrasStop;

    /// <summary>Cases « Extras » d'un jeu d'après les pastilles déjà lues (aucune requête) et son nom pour pistolet / volant.</summary>
    IEnumerable<string> ExtrasFilterValues(Game g)
    {
        if (fExtraVals.TryGetValue(g.Id, out var v)) return v;
        var l = new List<string>();
        if (IsGunGame(g.Name)) l.Add("gun");
        if (IsWheelGame(g.Name)) l.Add("wheel");
        try { if (StoresOf(g).Count >= 2) l.Add("multi"); } catch { }
        if (ExtrasCache(g, out var text) && text != null)
            foreach (var p in text.Split(new[] { "  ·  " }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (p.StartsWith("🩹")) l.Add("patch");
                else if (p.StartsWith("🧩")) { l.Add("dlc"); if (p.Contains("promo")) l.Add("promo"); }
                else if (p.StartsWith("➕")) l.Add("exp");
                else if (p.StartsWith("🔁")) l.Add("remaster");
                else if (p.StartsWith("🛠")) l.Add("mods");
                else if (p.StartsWith("🇫🇷")) l.Add("fr");
                else if (p.StartsWith("🕹 Manette : prise en charge complète")) l.Add("pad");
                else if (p.StartsWith("📡")) l.Add("online");
                else if (p.StartsWith("⏱")) l.Add(p.Contains("(court)") ? "short" : p.Contains("(moyen)") ? "mid" : "long");
            }
        return fExtraVals[g.Id] = l.Distinct().ToArray();
    }

    void UpdateExtrasLink()
    {
        if (fExtrasLink == null) return;
        int known = 0; foreach (var g in fLastAll) if (ExtrasCache(g, out _)) known++;
        fExtrasLink.Text = fExtrasRun ? $"⏹ Arrêter l'analyse ({known} / {fLastAll.Count} jeux lus)" : known >= fLastAll.Count && fLastAll.Count > 0 ? $"✔ {known} / {fLastAll.Count} jeux lus  (relire les nouveaux)" : $"🔍 Analyser ma bibliothèque ({known} / {fLastAll.Count} jeux lus)";
    }

    /// <summary>Lit les extras de tous les jeux affichés, par petits lots, en tâche de fond ; un second clic arrête. Ce qui est lu reste en cache sur disque.</summary>
    async void ExtrasAnalyzeClick()
    {
        if (fExtrasRun) { fExtrasStop = true; return; }
        var todo = fLastAll.Where(g => !ExtrasCache(g, out _)).ToList();
        if (todo.Count == 0) { UpdateExtrasLink(); return; }
        fExtrasRun = true; fExtrasStop = false; UpdateExtrasLink();
        try
        {
            for (int i = 0; i < todo.Count && !fExtrasStop; i += 4)
            {
                var batch = todo.Skip(i).Take(4).ToList();
                await Task.WhenAll(batch.Select(async g => { try { await ExtrasBadgeAsync(g); } catch { } }));
                fExtraVals.Clear();
                var gx = fGroups?.FirstOrDefault(x => x.Id == "extras"); if (gx != null) UpdateFilterGroup(gx, fLastAll);
                UpdateExtrasLink();
            }
        }
        finally
        {
            fExtrasRun = false; fExtraVals.Clear(); UpdateExtrasLink();
            var gx = fGroups?.FirstOrDefault(x => x.Id == "extras"); if (gx != null) UpdateFilterGroup(gx, fLastAll);
            if (SelOf("extras").Count > 0 && ready) RefreshLibrary();
            SetStatus(fExtrasStop ? "Analyse des extras arrêtée (ce qui est lu est gardé)." : "✔ Analyse des extras terminée.");
        }
    }

    HashSet<string> SelOf(string id) { if (!fSel.TryGetValue(id, out var s)) fSel[id] = s = new HashSet<string>(); return s; }

    static IEnumerable<string> SplitNames(string s) =>
        (s ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 1).Distinct();

    List<FGroup> MakeFilterGroups()
    {
        int YearOfG(Game g) => (g.Released ?? "").Length >= 4 && int.TryParse(g.Released.Substring(0, 4), out var y) ? y : 0;
        return new List<FGroup>
        {
            new FGroup { Id = "score", Title = "Note IGDB (comme sur les jaquettes)", Open = false, ByValueDesc = true, Top = 20, Values = g => { int sc = (int)Math.Round(g.Rating.GetValueOrDefault() * 20); return new[] { sc <= 0 ? "none" : sc >= 90 ? "90" : sc >= 80 ? "80" : sc >= 70 ? "70" : sc >= 60 ? "60" : sc >= 50 ? "50" : "0" }; },
                Fixed = new List<(string, string)> { ("90", "90 et plus"), ("80", "80 à 89"), ("70", "70 à 79"), ("60", "60 à 69"), ("50", "50 à 59"), ("0", "Moins de 50"), ("none", "Sans note") } },
            new FGroup { Id = "genre", Title = "Genres", Open = true, Search = true, Values = g => g.Genres, Label = v => Fr.Genre(v) },
            new FGroup { Id = "mode", Title = "Modes de jeu", Open = true, Values = g => g.ModesBits == 0 ? new[] { "none" } : FilterModeDefs.Where(d => (g.ModesBits & d.Bit) != 0).Select(d => d.Bit.ToString()), Fixed = FilterModeDefs.Select(d => (d.Bit.ToString(), d.Label)).Append(("none", "Non renseigné")).ToList() },
            new FGroup { Id = "extras", Title = "Extras (DLC, patchs, mods, langue…)", Open = false, Values = g => ExtrasFilterValues(g),
                Fixed = new List<(string, string)> { ("patch", "🩹 Patch disponible"), ("dlc", "🧩 Avec DLC"), ("promo", "🔥 DLC en promo"), ("exp", "➕ Avec extensions"), ("remaster", "🔁 Remaster / remake"), ("mods", "🛠 Mods"), ("fr", "🇫🇷 Disponible en français"), ("pad", "🕹 Manette complète"), ("gun", "🔫 Pistolet Sinden"), ("wheel", "🏎 Volant"), ("short", "⏱ Court (moins de 10 h)"), ("mid", "⏱ Moyen (10 à 30 h)"), ("long", "⏱ Long (plus de 30 h)"), ("online", "📡 En ligne obligatoire"), ("multi", "🛒 Dans plusieurs boutiques") } },
            new FGroup { Id = "vr", Title = "Réalité virtuelle", Open = true, Values = g => g.Vr ? new[] { "1" } : new string[0], Fixed = new List<(string, string)> { ("1", "🥽 Jeux VR") } },
            new FGroup { Id = "players", Title = "Nombre de joueurs", Open = true, Values = g => { return new[] { FilterSpec.BucketOf(g).ToString() }; },
                Fixed = new List<(string, string)> { ("1", "1 joueur"), ("2", "2 joueurs"), ("4", "3 à 4 joueurs"), ("8", "Plus de 4 joueurs"), ("0", "Non renseigné") } },
            new FGroup { Id = "install", Title = "Installation", Open = true, Values = g => FilterSpec.IsInstalled(g) ? new[] { "1" } : g.NotInstalled ? new[] { "2" } : new string[0],
                Fixed = new List<(string, string)> { ("1", "Installés"), ("2", "Non installés") } },
            new FGroup { Id = "time", Title = "Temps de jeu", Open = false, Values = g => fTimeBucket.TryGetValue(g.Id, out var b) ? new[] { b.ToString() } : new string[0],
                Fixed = new List<(string, string)> { ("0", "Jamais joué"), ("1", "Moins d'1 heure"), ("2", "1 à 10 heures"), ("3", "10 à 50 heures"), ("4", "Plus de 50 heures") } },
            new FGroup { Id = "decade", Title = "Décennie de sortie", Open = false, Top = 12, ByValueDesc = true, Values = g => { int y = YearOfG(g); return y > 0 ? new[] { (y / 10 * 10).ToString() } : new string[0]; }, Label = v => "Années " + v },
            new FGroup { Id = "dev", Title = "Développeurs", Open = false, Search = true, Values = g => SplitNames(g.Developers) },
            new FGroup { Id = "pub", Title = "Éditeurs", Open = false, Search = true, Values = g => SplitNames(g.Publishers) },
            new FGroup { Id = "added", Title = "Ajouté récemment", Open = false, Values = g =>
                {
                    if (g.Added <= 0) return new string[0];
                    double d = (Fr.Now - g.Added) / 86400.0; var l = new List<string>();
                    if (d <= 7) l.Add("7"); if (d <= 30) l.Add("30"); if (d <= 365) l.Add("365");
                    return l;
                }, Fixed = new List<(string, string)> { ("7", "Cette semaine"), ("30", "Ce mois-ci"), ("365", "Cette année") } },
        };
    }

    CheckBox FilterCheck(string groupId, string val, string label, Action<bool> set)
    {
        string key = groupId + ":" + val;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = label });
        var ct = new TextBlock { FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(ct, 1); row.Children.Add(ct);
        var cb = new CheckBox { Content = row, IsChecked = SelOf(groupId).Contains(val), Margin = new Thickness(0, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        cb.Checked += (s1, e1) => { if (suppress) return; set(true); if (ready) RefreshLibrary(); };
        cb.Unchecked += (s2, e2) => { if (suppress) return; set(false); if (ready) RefreshLibrary(); };
        fChecks[key] = cb; fCounts[key] = ct;
        return cb;
    }

    Border FilterSection(string title, UIElement body, bool open)
    {
        var chev = new TextBlock { Text = open ? "▾" : "▸", FontSize = 13, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        var head = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 2) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(chev, 1); head.Children.Add(chev);
        var holder = new StackPanel { Visibility = open ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
        holder.Children.Add(body);
        head.MouseLeftButtonUp += (s3, e3) => { bool v = holder.Visibility != Visibility.Visible; holder.Visibility = v ? Visibility.Visible : Visibility.Collapsed; chev.Text = v ? "▾" : "▸"; if (v) RefreshFilterTimes(); };
        var box = new StackPanel();
        box.Children.Add(head); box.Children.Add(holder);
        return new Border { Child = box, Padding = new Thickness(0, 8, 0, 8), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    void EnsureFilterSide()
    {
        if (fSideBuilt) return;
        fSideBuilt = true;
        var prio = new List<string> { "install", "genre", "mode", "vr", "extras", "players", "time", "score", "added", "decade", "dev", "pub" };          // ordre de priorité des filtres : les plus utiles en haut
        fGroups = MakeFilterGroups().OrderBy(x => { int k = prio.IndexOf(x.Id); return k < 0 ? 99 : k; }).ToList();
        FilterSpec.ValuesOf = (id, g) => { var gr = fGroups.FirstOrDefault(x => x.Id == id); return gr == null ? new string[0] : gr.Values(g); };
        FilterSide.Children.Clear();
        fNote = new TextBlock { FontSize = 12, Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
        FilterSide.Children.Add(fNote);
        FHold.Children.Remove(FBoxSort); FilterSide.Children.Add(FilterSection("Trier par", FBoxSort, false));
        foreach (var gr in fGroups)
        {
            var group = gr;
            group.Body = new StackPanel();
            var outer = new StackPanel();
            if (group.Search)
            {
                var tb = new TextBox { Height = 30, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Rechercher dans cette liste" };
                tb.TextChanged += (s5, e5) => { group.Query = tb.Text ?? ""; UpdateFilterGroup(group, fLastAll); };
                outer.Children.Add(tb);
            }
            outer.Children.Add(group.Body);
            if (group.Id == "extras")
            {
                fExtrasLink = new TextBlock { FontSize = 12, Foreground = Res("AccentBrush"), Cursor = Cursors.Hand, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2),
                    ToolTip = "Lit les DLC, patchs, mods et langues de chaque jeu en tâche de fond (Steam, IGDB, RetroAchievements). Ça peut prendre longtemps pour une grosse bibliothèque : tu peux arrêter à tout moment, ce qui est déjà lu est gardé." };
                fExtrasLink.MouseLeftButtonUp += (s6, e6) => ExtrasAnalyzeClick();
                outer.Children.Add(fExtrasLink); UpdateExtrasLink();
            }
            if (group.Fixed != null)
                foreach (var fx in group.Fixed) { string v = fx.V; group.Body.Children.Add(FilterCheck(group.Id, v, fx.L, on => { if (on) SelOf(group.Id).Add(v); else SelOf(group.Id).Remove(v); })); }
            FilterSide.Children.Add(FilterSection(group.Title, outer, group.Open));
            if (group.Id == "decade") { FHold.Children.Remove(FBoxYear); FilterSide.Children.Add(FilterSection("Année de sortie (de – à)", FBoxYear, false)); }
        }
        FHold.Children.Remove(FBoxNotes); FilterSide.Children.Add(FilterSection("Ma note", FBoxNotes, false));
        FHold.Children.Remove(FBoxRank); FilterSide.Children.Add(FilterSection("Classement", FBoxRank, false));
    }

    void UpdateFilterGroup(FGroup gr, List<Game> all)
    {
        var counts = new Dictionary<string, int>();
        foreach (var g in all) foreach (var v in gr.Values(g).Distinct()) counts[v] = counts.GetValueOrDefault(v) + 1;
        if (gr.Fixed == null)
        {
            var sel = SelOf(gr.Id); string q = (gr.Query ?? "").Trim();
            IEnumerable<KeyValuePair<string, int>> src = counts;
            if (q != "") src = src.Where(kv => gr.Label(kv.Key).Contains(q, StringComparison.CurrentCultureIgnoreCase));
            var ordered = (gr.ByValueDesc ? src.OrderByDescending(kv => kv.Key, StringComparer.Ordinal) : src.OrderByDescending(kv => kv.Value).ThenBy(kv => gr.Label(kv.Key), StringComparer.CurrentCultureIgnoreCase)).ToList();
            int limit = q != "" ? 40 : gr.ShowAll ? 80 : gr.Top;
            var shown = new List<string>();
            if (q == "") shown.AddRange(sel.Where(x => !ordered.Take(limit).Any(kv => kv.Key == x)).OrderBy(x => gr.Label(x), StringComparer.CurrentCultureIgnoreCase));          // les choix cochés restent toujours visibles
            shown.AddRange(ordered.Take(limit).Select(kv => kv.Key));
            bool more = q == "" && ordered.Count > gr.Top;
            string sig = string.Join("|", shown) + (more ? (gr.ShowAll ? "+" : "-") : "");
            if (sig != gr.Sig)
            {
                gr.Sig = sig;
                string pre = gr.Id + ":";
                foreach (var k in fChecks.Keys.Where(kk => kk.StartsWith(pre)).ToList()) { fChecks.Remove(k); fCounts.Remove(k); }
                gr.Body.Children.Clear();
                foreach (var val in shown) { string v = val; gr.Body.Children.Add(FilterCheck(gr.Id, v, gr.Label(v), on => { if (on) SelOf(gr.Id).Add(v); else SelOf(gr.Id).Remove(v); })); }
                if (more)
                {
                    var link = new TextBlock { Text = gr.ShowAll ? "Afficher moins ▴" : $"Afficher plus ({Math.Min(ordered.Count, 80) - gr.Top}) ▾", FontSize = 12, Foreground = Res("AccentBrush"), Cursor = Cursors.Hand, Margin = new Thickness(0, 4, 0, 0) };
                    link.MouseLeftButtonUp += (s4, e4) => { gr.ShowAll = !gr.ShowAll; UpdateFilterGroup(gr, fLastAll); };
                    gr.Body.Children.Add(link);
                }
            }
        }
        foreach (var kv in fCounts.Where(x => x.Key.StartsWith(gr.Id + ":")).ToList())
            kv.Value.Text = counts.GetValueOrDefault(kv.Key.Substring(gr.Id.Length + 1)).ToString();
    }

    /// <summary>Construit le panneau la première fois, puis met à jour le nombre de jeux de chaque case et les listes (genres, studios…).</summary>
    bool fSideDirty;

    void UpdateFilterSide(List<Game> all)
    {
        fLastAll = all;
        if (FilterPanel.Visibility != Visibility.Visible)          // panneau fermé : ses listes et compteurs (plusieurs secondes sur 2 400 jeux) ne sont refaits qu'à son ouverture
        {
            fSideDirty = true;
            if (SelOf("time").Count > 0) RefreshFilterTimes();
            return;
        }
        fSideDirty = false;
        EnsureFilterSide();
        foreach (var gr in fGroups) UpdateFilterGroup(gr, all);
        int ok = all.Count(g => g.ModesChecked && g.PlayersChecked);          // avancement de la récupération des modes de jeu (IGDB, en tâche de fond)
        fNote.Visibility = ok < all.Count && all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        fNote.Text = $"Modes de jeu et nombre de joueurs : {ok} / {all.Count} jeux analysés sur IGDB (récupération en cours, quelques minutes).";
        if (FilterPanel.Visibility == Visibility.Visible || SelOf("time").Count > 0) RefreshFilterTimes();
    }

    /// <summary>Tranche de temps de jeu d'un jeu (0 jamais joué … 4 plus de 50 h), null tant que le calcul en tâche de fond n'est pas fini : sert aux filtres de Big Picture.</summary>
    internal int? TimeBucketOf(Game g) => fTimeBucket.TryGetValue(g.Id, out var b) ? b : null;
    internal void EnsureTimeBuckets() => RefreshFilterTimes();

    /// <summary>Temps de jeu de chaque jeu rangé par tranche, calculé en tâche de fond (au plus une fois par minute) : la lecture des sources est trop lente pour se faire à chaque affichage.</summary>
    void RefreshFilterTimes()
    {
        if (fTimeBusy || (DateTime.Now - fTimeAt).TotalSeconds < 60) return;
        fTimeBusy = true;
        List<Game> gs; lock (lib.Lock) gs = lib.Games.Values.ToList();
        var tk = Task.Run(() =>
        {
            var d = new Dictionary<int, int>();
            foreach (var g in gs)
            {
                try { double m = PlayMinutesTotal(g); d[g.Id] = m < 1 ? 0 : m < 60 ? 1 : m < 600 ? 2 : m < 3000 ? 3 : 4; } catch { }
            }
            try
            {
                Dispatcher.Invoke(() =>
                {
                    fTimeBucket = d; fTimeAt = DateTime.Now; fTimeBusy = false;
                    var gt = fGroups?.FirstOrDefault(x => x.Id == "time");
                    if (gt != null) UpdateFilterGroup(gt, fLastAll);
                    if (SelOf("time").Count > 0 && ready) RefreshLibrary();
                });
            }
            catch { fTimeBusy = false; }
        });
    }

    /// <summary>Remet les cases à cocher en accord avec les choix mémorisés (après un filtre enregistré ou une réinitialisation).</summary>
    void SyncFilterChecks()
    {
        var pv = suppress; suppress = true;
        try
        {
            foreach (var kv in fChecks)
            {
                int c = kv.Key.IndexOf(':');
                kv.Value.IsChecked = SelOf(kv.Key.Substring(0, c)).Contains(kv.Key.Substring(c + 1));
            }
        }
        finally { suppress = pv; }
    }

    /// <summary>Nombre de sections de filtre actives, affiché sur le bouton « Filtres ».</summary>
    void UpdateFilterBadge()
    {
        int n = fSel.Count(kv => kv.Value.Count > 0)
            + (!string.IsNullOrWhiteSpace(FYearFrom.Text) || !string.IsNullOrWhiteSpace(FYearTo.Text) ? 1 : 0)
            + (FMine.SelectedIndex > 0 ? 1 : 0) + (FRawg.SelectedIndex > 0 ? 1 : 0) + (FRankBy.SelectedIndex > 0 ? 1 : 0) + (FTop.SelectedIndex > 0 ? 1 : 0);
        FiltBtn.Content = n > 0 ? $"⚙  Filtres ({n})" : "⚙  Filtres";
    }
}
