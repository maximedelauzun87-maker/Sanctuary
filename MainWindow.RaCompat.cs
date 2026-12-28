using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres, RetroAchievements : quels jeux émulés de ta collection ont des succès sur RetroAchievements.</summary>
public partial class MainWindow
{
    bool raCompatBusy;

    static readonly (string Key, string Name, int[] Ids)[] RaCompatConsoles =
    {
        ("ps1", "PlayStation", new[] { 12 }), ("ps2", "PlayStation 2", new[] { 21 }), ("psp", "PSP", new[] { 41 }),
        ("nes", "NES", new[] { 7 }), ("snes", "Super Nintendo", new[] { 3 }), ("n64", "Nintendo 64", new[] { 2 }),
        ("gc", "GameCube", new[] { 16 }), ("wii", "Wii", new[] { 19 }),
        ("sms", "Master System", new[] { 11 }), ("md", "Mega Drive", new[] { 1 }), ("saturn", "Saturn", new[] { 39 }), ("dc", "Dreamcast", new[] { 40 }),
        ("pce", "PC Engine", new[] { 8 }),
    };

    async void RaCompat_Click(object sender, RoutedEventArgs e)
    {
        if (raCompatBusy) return;
        cfg.RaUser = RaUserBox.Text.Trim(); cfg.RaKey = RaKeyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(cfg.RaUser) || string.IsNullOrWhiteSpace(cfg.RaKey)) { RaCompatInfo.Text = "Renseigne ton pseudo et ta clé API RetroAchievements ci-dessus, puis réessaie."; return; }
        raCompatBusy = true; RaCompatBtn.IsEnabled = false; RaCompatList.Children.Clear();
        try
        {
            var entries = emuCache.Entries.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList();
            int totalOk = 0, totalAll = 0, step = 0;
            foreach (var (key, cname, ids) in RaCompatConsoles)
            {
                var mine = entries.Where(x => (x.Console == "wii" ? (IsGameCubeFile(x.Path) ? "gc" : "wii") : x.Console) == key)
                    .GroupBy(x => NormName(Emulators.CleanName(x.Title))).Select(gp => gp.First()).OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                step++;
                if (mine.Count == 0) continue;
                RaCompatInfo.Text = $"Lecture de la liste RetroAchievements : {cname}… ({step}/{RaCompatConsoles.Length})";
                var list = new List<(string Title, int Id, int Ach)>();
                bool failed = false;
                foreach (var id in ids)
                {
                    var one = await Sources.RaConsoleListAsync(id);
                    if (one == null) { failed = true; break; }
                    list.AddRange(one);
                }
                var panel = new StackPanel { Margin = new Thickness(8, 2, 0, 6) };
                int ok = 0;
                var rows = new List<(TextBlock Row, EmuEntry En, (string Title, int Id, int Ach) Hit)>();
                if (failed)
                    panel.Children.Add(new TextBlock { Text = "Liste illisible (pseudo ou clé API incorrects, ou RetroAchievements injoignable).", Foreground = Brushes.IndianRed, FontSize = 12 });
                else
                    foreach (var en in mine)
                    {
                        var hit = AchSources.RaPickMatch(list, Emulators.CleanName(en.Title));
                        bool compat = hit.Id != 0 && hit.Ach > 0;
                        if (compat) ok++;
                        var row = new TextBlock
                        {
                            Text = (compat ? "✔  " : "✖  ") + en.Title + (compat ? $"   ·   {hit.Ach} succès" : "   ·   pas de succès RetroAchievements trouvé"),
                            Foreground = compat ? new SolidColorBrush(Color.FromRgb(0x4a, 0xde, 0x80)) : Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 1, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis
                        };
                        panel.Children.Add(row);
                        if (compat) rows.Add((row, en, hit));
                    }
                if (!failed && rows.Count > 0) panel.Children.Insert(0, RaRegionButton(rows));
                totalOk += ok; totalAll += mine.Count;
                var exp = new Expander { Header = failed ? $"{cname}  ·  liste illisible" : $"{cname}  ·  {ok} compatible(s) sur {mine.Count}", Content = panel, IsExpanded = false, Foreground = Res("TextBrush"), Margin = new Thickness(0, 2, 0, 0) };
                RaCompatList.Children.Add(exp);
                await Task.Delay(300);          // quelques requêtes seulement, une par console
            }
            RaCompatInfo.Text = totalAll == 0 ? "Aucun jeu émulé trouvé dans ta collection." : $"{totalOk} jeu(x) compatible(s) sur {totalAll} jeu(x) émulé(s). Ouvre une console pour voir le détail.";
        }
        catch (Exception ex) { RaCompatInfo.Text = "Vérification impossible : " + ex.Message; LogAdd("RetroAchievements compatibilité : " + ex.Message); }
        finally { raCompatBusy = false; RaCompatBtn.IsEnabled = true; }
    }

    /// <summary>Région de ton fichier d'après son nom ou son code disque (SLES = Europe, SLUS = USA, SLPS = Japon…) ; null si on ne peut pas la lire.</summary>
    static string RaFileRegion(EmuEntry en)
    {
        var t = (en.Title ?? "") + " " + System.IO.Path.GetFileName(en.Path ?? "") + " " + System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(en.Path ?? "") ?? "");
        var r = RaRegionsIn(new[] { t });
        return r.Count == 1 ? r.First() : null;
    }

    readonly Dictionary<int, bool> raVerCache = new();

    /// <summary>Vrai si la région de ton fichier est connue ET absente des versions reconnues par RetroAchievements (alors les succès ne s'affichent pas sur la fiche). En cas de doute ou d'erreur : faux (les succès s'affichent).</summary>
    internal async Task<bool> RaVersionNotRecognizedAsync(Game g)
    {
        try
        {
            lock (raVerCache) { if (raVerCache.TryGetValue(g.Id, out var c)) return c; }
            var ee = EmuEntryOf(g); var ra = RaEmuGame(g); if (ee == null || ra == null) return false;
            var mine = RaFileRegion(ee); if (mine == null) return false;
            var res = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", Name = ra.Name, Detail = ra.Detail });
            if (res.Names.Count == 0) return false;
            var regions = RaRegionsIn(res.Names);
            bool bad = regions.Count > 0 && !regions.Contains(mine);
            lock (raVerCache) raVerCache[g.Id] = bad;
            return bad;
        }
        catch { return false; }
    }

    static readonly (string Name, string Rx)[] RaRegionRx =
    {
        ("USA", @"\b(usa|us|ntsc-u|north america)\b|\bS[LC]US\b"),
        ("Europe", @"\b(europe|eu|pal|france|germany|spain|italy|uk|united kingdom|netherlands|sweden|australia)\b|\bS[LC]E[SD]\b"),
        ("Japon", @"\b(japan|jp|jpn|ntsc-j)\b|\bS[LC]P[SMH]\b|\bSCPS\b|\bPAPX\b"),
        ("Corée", @"\b(korea|kr)\b|\bS[LC]KA\b"),
    };

    static HashSet<string> RaRegionsIn(IEnumerable<string> texts)
    {
        var set = new HashSet<string>();
        foreach (var t in texts)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(t ?? "", @"\bworld\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) { foreach (var w in RaRegionRx) set.Add(w.Name); continue; }
            foreach (var (name, rx) in RaRegionRx) if (System.Text.RegularExpressions.Regex.IsMatch(t ?? "", rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase)) set.Add(name);
        }
        return set;
    }

    /// <summary>Bouton d'une console : lit chez RetroAchievements les versions reconnues de chaque jeu compatible et les compare à la région de ton fichier.</summary>
    Button RaRegionButton(List<(TextBlock Row, EmuEntry En, (string Title, int Id, int Ach) Hit)> rows)
    {
        var btn = new Button { Content = "🌍  Vérifier la région de ma version", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) };
        btn.Click += async (s0, e0) =>
        {
            btn.IsEnabled = false;
            try
            {
                int n = 0;
                foreach (var (row, en, hit) in rows.Take(80))
                {
                    n++; btn.Content = $"Lecture… {n}/{Math.Min(80, rows.Count)}";
                    var res = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", AppId = hit.Id, Name = hit.Title, Detail = "RetroAchievements" });
                    var ra = RaRegionsIn(res.Names);
                    var mine = RaFileRegion(en);
                    string verdict; Brush color;
                    if (res.Names.Count == 0) { verdict = "versions reconnues illisibles"; color = Res("MutedBrush"); }
                    else if (ra.Count == 0) { verdict = "version reconnue (région non précisée par RetroAchievements)"; color = new SolidColorBrush(Color.FromRgb(0x4a, 0xde, 0x80)); }
                    else if (mine == null) { verdict = "région de ton fichier inconnue ; reconnues : " + string.Join(", ", ra); color = Res("MutedBrush"); }
                    else if (ra.Contains(mine)) { verdict = "ta version (" + mine + ") est reconnue"; color = new SolidColorBrush(Color.FromRgb(0x4a, 0xde, 0x80)); }
                    else { verdict = "ta version (" + mine + ") n'est PAS reconnue ; reconnues : " + string.Join(", ", ra); color = new SolidColorBrush(Color.FromRgb(0xfb, 0xbf, 0x24)); }
                    row.Text = (color is SolidColorBrush sb && sb.Color.R == 0xfb ? "⚠  " : "✔  ") + en.Title + $"   ·   {hit.Ach} succès   ·   " + verdict;
                    row.Foreground = color;
                    await Task.Delay(250);
                }
                btn.Content = rows.Count > 80 ? "🌍  Région vérifiée pour les 80 premiers jeux" : "🌍  Région vérifiée";
            }
            catch (Exception ex) { btn.Content = "🌍  Vérifier la région de ma version"; LogAdd("RetroAchievements région : " + ex.Message); btn.IsEnabled = true; }
        };
        return btn;
    }
}
