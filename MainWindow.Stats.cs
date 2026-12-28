using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RAWGame;

/// <summary>Page Statistiques : chiffres clés, répartition par statut (anneau), plateformes, genres, années, notes, ajouts par mois, succès.</summary>
public partial class MainWindow
{
    const double StatW = 430;
    WrapPanel _statGrid, _secPanel; string _sec, _secShown;

    void BuildStats()
    {
        StatsPanel.Children.Clear();
        List<Game> all;
        lock (lib.Lock) all = lib.Games.Values.ToList();
        var games = all.Where(g => g.Status != "toplay").ToList();            // ma collection (sans la liste de souhaits)
        int wish = all.Count - games.Count;

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = "📊  Statistiques", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush") });
        StatsPanel.Children.Add(head);
        if (all.Count == 0)
        {
            StatsPanel.Children.Add(new TextBlock { Text = "Aucun jeu pour l'instant.", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 10, 0, 0) });
            return;
        }

        var rated = games.Where(g => g.MyRating > 0).ToList();
        var ach = achStore.AllGames.Where(a => a.Total > 0).ToList();
        int got = ach.Sum(a => a.Earned), tot = ach.Sum(a => a.Total);
        int beat = games.Count(g => g.Status == "beat");
        int story = games.Count(g => g.Status == "dropped");
        int backlog = games.Count(g => g.Status == "owned");
        int touched = games.Count - backlog;                                    // jeux déjà lancés au moins une fois
        double playTot = 0; var playList = new List<(Game G, double Min)>();
        try { lock (lib.Lock) foreach (var pg0 in lib.Games.Values) { var t0 = PlayMinutesTotal(pg0); if (t0 >= 1) { playTot += t0; playList.Add((pg0, t0)); } } } catch { }

        StatsPanel.Children.Add(new TextBlock { Text = $"{games.Count:N0} jeux dans ta collection · {wish:N0} en liste de souhaits",
            FontSize = 13, Foreground = Res("MutedBrush"), Margin = new Thickness(2, 2, 0, 0) });

        StatsPanel.Children.Add(BuildTonightCard(games));          // « Que jouer ce soir ? »
        StatsPanel.Children.Add(BuildYearCard(games));          // bilan de l'année

        // ---- grandes cartes
        var hero = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 16, -14, 4) };
        StatsPanel.Children.Add(hero);
        void Hero(string icon, string big, string label, string sub, string c1, string c2, double progress = -1)
        {
            var st = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(new TextBlock { Text = icon, FontSize = 22, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            top.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
            st.Children.Add(top);
            st.Children.Add(new TextBlock { Text = big, FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 6, 0, 0) });
            st.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (progress >= 0)
            {
                var track = new Grid { Height = 8, Margin = new Thickness(0, 12, 0, 0) };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Res("CardBrush") });
                var fill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = Math.Min(1, progress),
                    Background = new LinearGradientBrush(((SolidColorBrush)FromHex(c1)).Color, ((SolidColorBrush)FromHex(c2)).Color, 0) };
                track.Children.Add(fill);
                track.SizeChanged += (_, e) => fill.Width = Math.Max(progress > 0 ? 6 : 0, e.NewSize.Width * (double)fill.Tag);
                st.Children.Add(track);
            }
            hero.Children.Add(new Border { Child = st, MinHeight = 140, Padding = new Thickness(20, 16, 20, 16), Margin = new Thickness(0, 0, 14, 14), CornerRadius = new CornerRadius(14),
                Background = Res("PanelBrush"), BorderBrush = FromHex(c1), BorderThickness = new Thickness(0, 3, 0, 0) });
        }
        Hero("🎮", games.Count.ToString("N0"), "Ma collection", $"{touched:N0} déjà lancés · {backlog:N0} dans le backlog", "#7c5cff", "#00e5ff", games.Count > 0 ? (double)touched / games.Count : 0);
        Hero("⏱", playTot >= 1 ? PlayFmt(playTot) : "—", "Temps de jeu total",
            playList.Count > 0 ? $"{playList.Count:N0} jeux suivis · moyenne {PlayFmt(playTot / playList.Count)} par jeu" : "lance un jeu depuis Sanctuary pour commencer le suivi", "#10b981", "#00e5ff");
        Hero("🏁", games.Count > 0 ? $"{100.0 * beat / games.Count:0} %" : "—", "100 % complétés", $"{beat:N0} jeux · {story:N0} avec l'histoire terminée", "#eab308", "#f97316", games.Count > 0 ? (double)beat / games.Count : 0);
        if (tot > 0) Hero("🏆", $"{got:N0}", "Succès débloqués", $"sur {tot:N0} · {ach.Count(a => a.Earned >= a.Total):N0} jeux à 100 %", "#4ade80", "#00e5ff", (double)got / tot);
        if (rated.Count > 0) Hero("⭐", $"{rated.Average(g => g.MyRating):0.0} / 5", "Ma note moyenne", $"{rated.Count:N0} jeux notés", "#f59e0b", "#ec4899", rated.Average(g => g.MyRating) / 5.0);

        // ================= un seul tableau, par sections =================
        var secs = new List<(string Title, string Color, List<(string Label, string Value, double Share, string Color)> Rows)>();
        List<(string, string, double, string)> NewSec(string title, string color)
        { var l = new List<(string, string, double, string)>(); secs.Add((title, color, l)); return l; }
        string Pct(int n, int d) => d > 0 ? $"{100.0 * n / d:0} %" : "";
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        string Day(double t) => DateTimeOffset.FromUnixTimeSeconds((long)t).LocalDateTime.ToString("d MMM yyyy", fr);
        int YearOf(Game g) => (g.Released ?? "").Length >= 4 && int.TryParse(g.Released.Substring(0, 4), out var yy) ? yy : 0;
        double MinOf(Game g) => PlayMinutesTotal(g);
        string Ig(Game g) => g.Rating.GetValueOrDefault() > 0 ? $"   ·   IGDB {g.Rating.Value:0}" : "";
        var counts = cfg.PlayCount ?? new Dictionary<string, int>();
        var lastP = cfg.LastPlayed ?? new Dictionary<string, double>();

        {   // vue d'ensemble (chiffres bruts, sans barre)
            var r = NewSec("Vue d'ensemble", "#7c5cff");
            r.Add(("Jeux au total (collection + souhaits)", all.Count.ToString("N0"), -1, "#7c5cff"));
            r.Add(("Dans ma collection", games.Count.ToString("N0"), -1, "#7c5cff"));
            r.Add(("En liste de souhaits", wish.ToString("N0"), -1, "#3b82f6"));
            int notInst = 0; try { notInst = games.Count(g => g.NotInstalled); } catch { }
            r.Add(("Installés / lançables", (games.Count - notInst).ToString("N0"), games.Count > 0 ? (double)(games.Count - notInst) / games.Count : 0, "#22c55e"));
            r.Add(("Pas installés", notInst.ToString("N0"), games.Count > 0 ? (double)notInst / games.Count : 0, "#94a3b8"));
            r.Add(("Jeux masqués", games.Count(g => g.Hidden).ToString("N0"), -1, "#94a3b8"));
            int dev = games.Count(g => !string.IsNullOrWhiteSpace(g.Developers));
            r.Add(("Développeurs différents", games.SelectMany(g => (g.Developers ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString("N0"), -1, "#7c5cff"));
            r.Add(("Genres différents", games.SelectMany(g => g.Genres).Distinct().Count().ToString("N0"), -1, "#7c5cff"));
            r.Add(("Collections créées", colStore.Collections.Count.ToString("N0"), -1, "#7c5cff"));
        }
        {   // progression
            var r = NewSec("Progression", "#a855f7");
            foreach (var x in Statuts.All)
            {
                int n = games.Count(g => g.Status == x.Key);
                if (n > 0) r.Add((x.Label, $"{n:N0}  ·  {Pct(n, games.Count)}", (double)n / games.Count, x.Color));
            }
            int doneAny = games.Count(g => g.Status is "beat" or "dropped");
            r.Add(("Taux de jeux finis (histoire ou 100 %)", Pct(doneAny, games.Count), games.Count > 0 ? (double)doneAny / games.Count : 0, "#eab308"));
            r.Add(("Taux de jeux déjà lancés", Pct(touched, games.Count), games.Count > 0 ? (double)touched / games.Count : 0, "#22c55e"));
            foreach (var g in games.Where(g => g.Status == "owned").OrderByDescending(g => g.Rating.GetValueOrDefault()).Take(5))
            {
                double rt = g.Rating.GetValueOrDefault() * 20;
                if (rt > 0) r.Add(("🎯 À jouer : " + g.Name, $"{rt:0} / 100", rt / 100.0, "#a855f7"));
            }
        }
        if (playList.Count > 0)
        {   // temps de jeu
            var r = NewSec("Temps de jeu", "#10b981");
            var mins = playList.Select(x => x.Min).OrderBy(x => x).ToList();
            double med = mins.Count % 2 == 1 ? mins[mins.Count / 2] : (mins[mins.Count / 2 - 1] + mins[mins.Count / 2]) / 2;
            r.Add(("Temps total", PlayFmt(playTot) + (playTot >= 1440 ? $"  ·  {playTot / 1440:0.0} jours" : ""), -1, "#10b981"));
            r.Add(("Jeux avec du temps mesuré", $"{playList.Count:N0}  ·  {Pct(playList.Count, games.Count)}", (double)playList.Count / Math.Max(1, games.Count), "#10b981"));
            r.Add(("Moyenne par jeu joué", PlayFmt(playTot / playList.Count), -1, "#10b981"));
            r.Add(("Médiane par jeu joué", PlayFmt(med), -1, "#10b981"));
            r.Add(("Jeux de plus de 10 h", playList.Count(x => x.Min >= 600).ToString("N0"), -1, "#10b981"));
            r.Add(("Jeux de plus de 50 h", playList.Count(x => x.Min >= 3000).ToString("N0"), -1, "#10b981"));
            r.Add(("Jeux de plus de 100 h", playList.Count(x => x.Min >= 6000).ToString("N0"), -1, "#10b981"));
            int launches = counts.Values.Sum();
            if (launches > 0) r.Add(("Lancements depuis Sanctuary", launches.ToString("N0"), -1, "#10b981"));
            var most = counts.OrderByDescending(kv => kv.Value).Select(kv => (Key: kv.Key, N: kv.Value)).FirstOrDefault(x => x.N > 0);
            if (most.Key != null) { var mg = all.FirstOrDefault(g => g.Id.ToString() == most.Key); if (mg != null) r.Add(("Jeu le plus lancé", $"{mg.Name}  ({most.N}×)", -1, "#10b981")); }
            var top = playList.OrderByDescending(x => x.Min).Take(10).ToList(); double mx = Math.Max(1, top.Max(x => x.Min));
            foreach (var (pg, pm) in top) r.Add(("⏱ " + pg.Name + Ig(pg), PlayFmt(pm), pm / mx, "#10b981"));
            // temps par genre
            var byGen = new Dictionary<string, double>();
            foreach (var (pg, pm) in playList) { var gn = pg.Genres.FirstOrDefault(); if (gn != null) byGen[gn] = byGen.GetValueOrDefault(gn) + pm; }
            var tg = byGen.OrderByDescending(kv => kv.Value).Take(6).ToList();
            if (tg.Count > 0) { double gm = tg[0].Value; foreach (var kv in tg) r.Add(("Temps en " + Fr.Genre(kv.Key), PlayFmt(kv.Value), kv.Value / gm, "#06b6d4")); }
            // derniers jeux lancés
            foreach (var g in games.Where(g => lastP.TryGetValue(g.Id.ToString(), out var t) && t > 0).OrderByDescending(g => lastP[g.Id.ToString()]).Take(5))
                r.Add(("🕒 Lancé récemment : " + g.Name, Day(lastP[g.Id.ToString()]), -1, "#10b981"));
        }
        if (ach.Count > 0)
        {   // succès
            var r = NewSec($"Succès  ·  {got:N0} / {tot:N0}", "#4ade80");
            int full = ach.Count(a => a.Earned >= a.Total), started = ach.Count(a => a.Earned > 0 && a.Earned < a.Total), zero = ach.Count(a => a.Earned == 0);
            r.Add(("Progression globale", $"{100.0 * got / tot:0.0} %", (double)got / tot, "#4ade80"));
            r.Add(("Succès restants à débloquer", (tot - got).ToString("N0"), -1, "#4ade80"));
            r.Add(("Jeux avec des succès", ach.Count.ToString("N0"), -1, "#4ade80"));
            r.Add(("Jeux terminés à 100 %", $"{full:N0}  ·  {Pct(full, ach.Count)}", (double)full / ach.Count, "#22c55e"));
            int plat = ach.Count(a => a.Platinum); if (plat > 0) r.Add(("Platines", plat.ToString("N0"), -1, "#e5e4e2"));
            r.Add(("Jeux commencés (pas finis)", $"{started:N0}  ·  {Pct(started, ach.Count)}", (double)started / ach.Count, "#eab308"));
            r.Add(("Jeux sans aucun succès débloqué", $"{zero:N0}  ·  {Pct(zero, ach.Count)}", (double)zero / ach.Count, "#94a3b8"));
            r.Add(("Moyenne de succès par jeu", $"{(double)got / ach.Count:0.#}", -1, "#4ade80"));
            r.Add(("Taux moyen de complétion par jeu", $"{ach.Average(a => 100.0 * a.Earned / a.Total):0} %", ach.Average(a => (double)a.Earned / a.Total), "#4ade80"));
            var big = ach.OrderByDescending(a => a.Total).First(); r.Add(("Jeu avec le plus de succès", $"{big.Name}  ({big.Total})", -1, "#4ade80"));
            foreach (var f in ach.GroupBy(a => AchFamily(a.Detail)).Select(x => (Name: x.Key, E: x.Sum(a => a.Earned), T: x.Sum(a => a.Total), G: x.Count())).Where(x => x.T > 0).OrderByDescending(x => x.E).Take(9))
                r.Add(($"{f.Name}  ({f.G} jeux)", $"{f.E:N0} / {f.T:N0}  ·  {100.0 * f.E / f.T:0} %", (double)f.E / f.T, "#4ade80"));
            foreach (var a in ach.Where(a => a.Total >= 10 && a.Earned < a.Total).OrderByDescending(a => (double)a.Earned / a.Total).ThenByDescending(a => a.Total).Take(5))
                r.Add(("🏆 Presque fini : " + a.Name, $"{a.Earned} / {a.Total}", (double)a.Earned / a.Total, "#22c55e"));
            foreach (var a in ach.Where(a => a.Last > 0).OrderByDescending(a => a.Last).Take(3))
                r.Add(("🕒 Dernière activité : " + a.Name, Day(a.Last), -1, "#4ade80"));
        }
        {   // collection
            var r = NewSec("Ma collection", "#00b8d4");
            var cols = colStore.Collections.Where(c => c.Games.Count > 0).Select(c => (Label: c.Shown, N: c.Games.Count)).OrderByDescending(x => x.N).Take(12).ToList();
            if (cols.Count == 0) cols = games.SelectMany(g => g.Platforms.Distinct()).GroupBy(x => x).OrderByDescending(x => x.Count()).Take(12).Select(x => (Label: x.Key, N: x.Count())).ToList();
            int cm = Math.Max(1, cols.Count > 0 ? cols.Max(c => c.N) : 1);
            foreach (var c in cols) r.Add((c.Label, $"{c.N:N0}", (double)c.N / cm, "#00b8d4"));
            // développeurs
            var devs = games.SelectMany(g => (g.Developers ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(x => (Name: x.Key, N: x.Count())).Where(x => x.N > 1).OrderByDescending(x => x.N).Take(8).ToList();
            if (devs.Count > 0) { int dm = devs[0].N; foreach (var d in devs) r.Add(("🏢 " + d.Name, $"{d.N:N0} jeux", (double)d.N / dm, "#8b5cf6")); }
            // années
            var years = games.Select(YearOf).Where(y => y > 1970).ToList();
            if (years.Count > 0)
            {
                var oldest = games.Where(g => YearOf(g) > 1970).OrderBy(YearOf).First(); var newest = games.Where(g => YearOf(g) > 1970).OrderByDescending(YearOf).First();
                r.Add(("Jeu le plus ancien", $"{oldest.Name}  ({YearOf(oldest)})", -1, "#ec4899"));
                r.Add(("Jeu le plus récent", $"{newest.Name}  ({YearOf(newest)})", -1, "#ec4899"));
                r.Add(("Année de sortie moyenne", $"{years.Average():0}", -1, "#ec4899"));
                var by = years.GroupBy(y => y).OrderByDescending(x => x.Count()).First(); r.Add(("Année la plus représentée", $"{by.Key}  ({by.Count()} jeux)", -1, "#ec4899"));
            }
            var dec = years.GroupBy(y => y / 10 * 10).OrderBy(x => x.Key).Select(x => (K: x.Key, N: x.Count())).ToList();
            if (dec.Count > 1) { int dm = dec.Max(d => d.N); foreach (var d in dec) r.Add(($"Sortis dans les années {d.K}", $"{d.N:N0}", (double)d.N / dm, "#ec4899")); }
            // notes IGDB
            var ig = games.Where(g => g.Rating.GetValueOrDefault() > 0).ToList();
            if (ig.Count > 0)
            {
                r.Add(("Note moyenne IGDB de ma collection", $"{ig.Average(g => g.Rating.Value) * 20:0} / 100", ig.Average(g => g.Rating.Value) / 5.0, "#f59e0b"));
                foreach (var g in ig.OrderByDescending(g => g.Rating.Value).Take(10)) r.Add(("🌟 " + g.Name, $"{g.Rating.Value * 20:0} / 100", g.Rating.Value / 5.0, "#f59e0b"));
                foreach (var g in ig.OrderBy(g => g.Rating.Value).Take(3)) r.Add(("👎 Le moins bien noté : " + g.Name, $"{g.Rating.Value:0} / 100", g.Rating.Value / 100.0, "#94a3b8"));
            }
            // ajouts
            var months = new List<(string L, int N)>(); var now = DateTime.Now;
            for (int i = 11; i >= 0; i--)
            {
                var d = new DateTime(now.Year, now.Month, 1).AddMonths(-i);
                int n = all.Count(g => g.Added > 0 && DateTimeOffset.FromUnixTimeSeconds((long)g.Added).LocalDateTime is var t && t.Year == d.Year && t.Month == d.Month);
                months.Add(("Ajoutés en " + d.ToString("MMMM yyyy", fr), n));
            }
            int mm = Math.Max(1, months.Max(m => m.N));
            if (months.Any(m => m.N > 0)) foreach (var m in months) r.Add((m.L, $"{m.N:N0}", (double)m.N / mm, "#22c55e"));
            var added = all.Where(g => g.Added > 0).ToList();
            if (added.Count > 0)
            {
                r.Add(("Premier jeu ajouté", $"{added.OrderBy(g => g.Added).First().Name}  ({Day(added.Min(g => g.Added))})", -1, "#22c55e"));
                r.Add(("Dernier jeu ajouté", $"{added.OrderByDescending(g => g.Added).First().Name}  ({Day(added.Max(g => g.Added))})", -1, "#22c55e"));
                var perYear = added.GroupBy(g => DateTimeOffset.FromUnixTimeSeconds((long)g.Added).LocalDateTime.Year).OrderBy(x => x.Key).ToList();
                int pm2 = perYear.Max(x => x.Count()); foreach (var y in perYear) r.Add(($"Ajoutés en {y.Key}", y.Count().ToString("N0"), (double)y.Count() / pm2, "#22c55e"));
            }
        }
        {   // détail par collection / plateforme : taille, taux de jeux finis, temps de jeu
            var byId = new Dictionary<int, Game>(); foreach (var g in all) byId[g.Id] = g;
            var r = NewSec("Par collection / plateforme", "#06b6d4");
            foreach (var c in colStore.Collections.Where(c => c.Games.Count > 0).OrderByDescending(c => c.Games.Count).Take(14))
            {
                var gs = c.Games.Select(x => byId.TryGetValue(x.Id, out var gg) ? gg : x).ToList();
                int fin = gs.Count(g => g.Status is "beat" or "dropped"), n = gs.Count;
                double tm = gs.Sum(g => MinOf(g));
                r.Add((c.Shown, $"{n:N0} jeux · {Pct(fin, n)} finis" + (tm >= 1 ? $" · {PlayFmt(tm)}" : ""), n > 0 ? (double)fin / n : 0, "#06b6d4"));
            }
        }
        {   // notes IGDB : répartition
            var ig = games.Where(g => g.Rating.GetValueOrDefault() > 0).ToList();
            if (ig.Count > 0)
            {
                var r = NewSec("Qualité des jeux (note IGDB)", "#f97316");
                foreach (var (lab, lo, hi) in new[] { ("90 et plus", 90.0, 101.0), ("80 à 89", 80.0, 90.0), ("70 à 79", 70.0, 80.0), ("60 à 69", 60.0, 70.0), ("moins de 60", 0.0, 60.0) })
                {
                    int c = ig.Count(g => g.Rating.Value * 20 >= lo && g.Rating.Value * 20 < hi);
                    r.Add((lab, $"{c:N0}  ·  {Pct(c, ig.Count)}", (double)c / ig.Count, "#f97316"));
                }
                var fin = ig.Where(g => g.Status is "beat" or "dropped").ToList(); var bk = ig.Where(g => g.Status == "owned").ToList();
                if (fin.Count > 0) r.Add(("Note IGDB moyenne de mes jeux finis", $"{fin.Average(g => g.Rating.Value):0} / 100", fin.Average(g => g.Rating.Value) / 100.0, "#22c55e"));
                if (bk.Count > 0) r.Add(("Note IGDB moyenne de mon backlog", $"{bk.Average(g => g.Rating.Value):0} / 100", bk.Average(g => g.Rating.Value) / 100.0, "#a855f7"));
                var mine = ig.Where(g => g.MyRating > 0).ToList();
                if (mine.Count > 0) r.Add(("Mes notes vs IGDB (écart moyen)", $"{mine.Average(g => g.MyRating * 20.0 - g.Rating.Value):+0;-0;0} pts", -1, "#f59e0b"));
                int low = games.Count - ig.Count; if (low > 0) r.Add(("Sans note IGDB", low.ToString("N0"), (double)low / games.Count, "#94a3b8"));
            }
        }
        {   // activité et données
            var r = NewSec("Activité et données", "#94a3b8");
            int freeN = cfg.FreeClaimed?.Count ?? 0; if (freeN > 0) r.Add(("Jeux gratuits récupérés", freeN.ToString("N0"), -1, "#22c55e"));
            int exN = cfg.Excluded?.Count ?? 0; if (exN > 0) r.Add(("Jeux dans la liste d'exclusion", exN.ToString("N0"), -1, "#94a3b8"));
            int padN = cfg.Pads?.Count ?? 0; if (padN > 0) r.Add(("Manettes enregistrées", padN.ToString("N0"), -1, "#94a3b8"));
            if (cfg.BackupLast > 0) r.Add(("Dernière sauvegarde", Day(cfg.BackupLast), -1, "#94a3b8"));
            r.Add(("Jeux sans jaquette", games.Count(g => string.IsNullOrEmpty(g.Image)).ToString("N0"), -1, "#94a3b8"));
            r.Add(("Jeux sans genre renseigné", games.Count(g => g.Genres == null || g.Genres.Count == 0).ToString("N0"), -1, "#94a3b8"));
            r.Add(("Jeux sans date de sortie", games.Count(g => YearOf(g) == 0).ToString("N0"), -1, "#94a3b8"));
            r.Add(("Jeux sans développeur connu", games.Count(g => string.IsNullOrWhiteSpace(g.Developers)).ToString("N0"), -1, "#94a3b8"));
            var longest = games.OrderByDescending(g => g.Name?.Length ?? 0).FirstOrDefault();
            if (longest != null) r.Add(("Nom de jeu le plus long", longest.Name, -1, "#94a3b8"));
            r.Add(("Nombre moyen de plateformes par jeu", games.Count > 0 ? $"{games.Average(g => (double)g.Platforms.Count):0.0}" : "—", -1, "#94a3b8"));
        }
        {   // goûts
            var r = NewSec("Mes goûts", "#f59e0b");
            var gen = games.SelectMany(g => g.Genres.Take(3)).GroupBy(x => x).OrderByDescending(x => x.Count()).Take(12).Select(x => (Label: Fr.Genre(x.Key), N: x.Count())).ToList();
            if (gen.Count > 0) { int gm = gen.Max(x => x.N); foreach (var x in gen) r.Add((x.Label, $"{x.N:N0}", (double)x.N / gm, "#7c5cff")); }
            r.Add(("Jeux notés / non notés", $"{rated.Count:N0} / {games.Count - rated.Count:N0}", games.Count > 0 ? (double)rated.Count / games.Count : 0, "#f59e0b"));
            if (rated.Count > 0)
            {
                r.Add(("Ma note moyenne", $"{rated.Average(g => g.MyRating):0.0} / 5", rated.Average(g => g.MyRating) / 5.0, "#f59e0b"));
                foreach (var n in Enumerable.Range(1, 5).Reverse()) { int c = rated.Count(g => g.MyRating == n); if (c > 0) r.Add((new string('★', n), $"{c:N0}  ·  {Pct(c, rated.Count)}", (double)c / rated.Count, "#f59e0b")); }
                var gr = rated.SelectMany(g => g.Genres.Take(1).Select(x => (G: x, R: g.MyRating))).GroupBy(x => x.G).Where(x => x.Count() >= 2).Select(x => (G: x.Key, A: x.Average(y => y.R))).OrderByDescending(x => x.A).Take(5).ToList();
                foreach (var x in gr) r.Add(("Genre le mieux noté : " + Fr.Genre(x.G), $"{x.A:0.0} / 5", x.A / 5.0, "#f59e0b"));
                foreach (var g in rated.OrderByDescending(g => g.MyRating).ThenByDescending(g => g.Rating.GetValueOrDefault()).Take(8))
                    r.Add(($"{new string('★', g.MyRating)}  {g.Name}", g.Rating.GetValueOrDefault() > 0 ? $"IGDB {g.Rating.Value:0} / 100" : "", g.MyRating / 5.0, "#f59e0b"));
            }
        }

        var tbl = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 30) };
        var colHead = new Grid { Margin = new Thickness(14, 0, 14, 6) };
        colHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        colHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        colHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        foreach (var (txt, ci) in new[] { ("INDICATEUR", 0), ("VALEUR", 1), ("PART", 2) })
        {
            var h = new TextBlock { Text = txt, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush") }; Grid.SetColumn(h, ci); colHead.Children.Add(h);
        }
        tbl.Children.Add(colHead);
        foreach (var sec in secs)
        {
            if (sec.Rows.Count == 0) continue;
            var card = new StackPanel();
            card.Children.Add(new Border { Padding = new Thickness(14, 9, 14, 9), Background = Res("CardBrush"), BorderBrush = FromHex(sec.Color), BorderThickness = new Thickness(4, 0, 0, 0),
                Child = new TextBlock { Text = sec.Title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush") } });
            int idx = 0;
            foreach (var row in sec.Rows)
            {
                var line = new Grid { Margin = new Thickness(0) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                var lab = new TextBlock { Text = row.Label, FontSize = 13, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                var val = new TextBlock { Text = row.Value, FontSize = 13, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(val, 1);
                var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Res("CardBrush") });
                var fill = new Border { CornerRadius = new CornerRadius(4), Background = FromHex(row.Color), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = Math.Max(0, Math.Min(1, row.Share)) };
                track.Children.Add(fill);
                track.SizeChanged += (_, e) => fill.Width = Math.Max((double)fill.Tag > 0 ? 5 : 0, e.NewSize.Width * (double)fill.Tag);
                Grid.SetColumn(track, 2);
                line.Children.Add(lab); line.Children.Add(val); if (row.Share >= 0) line.Children.Add(track);
                card.Children.Add(new Border { Child = line, Padding = new Thickness(14, 7, 14, 7), Background = (idx++ % 2 == 0) ? Res("PanelBrush") : Brushes.Transparent });
            }
            tbl.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 14), BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1) });
        }
        StatsPanel.Children.Add(tbl);
    }

    StackPanel StatBox(Panel parent, string title)
    {
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 10) });
        if (parent == _statGrid && _sec != null)
        {
            if (_sec != _secShown)
            {
                _secShown = _sec;
                StatsPanel.Children.Add(new TextBlock { Text = _sec, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(2, 12, 0, 10) });
                _secPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                StatsPanel.Children.Add(_secPanel);
            }
            parent = _secPanel;
        }
        parent.Children.Add(new Border { Child = inner, Width = StatW, Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 14, 14), CornerRadius = new CornerRadius(12),
            Background = Res("PanelBrush"), BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1) });
        return inner;
    }


    void Columns(Panel target, List<(string Label, int N)> data, string color)
    {
        int max = Math.Max(1, data.Max(d => d.N));
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        double colW = Math.Min(34, (StatW - 60) / data.Count - 4);
        foreach (var d in data)
        {
            var col = new StackPanel { Width = colW + 4, VerticalAlignment = VerticalAlignment.Bottom };
            col.Children.Add(new TextBlock { Text = d.N > 0 ? d.N.ToString() : "", FontSize = 10, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new Border { Width = colW, Height = Math.Max(2, 110.0 * d.N / max), CornerRadius = new CornerRadius(3, 3, 0, 0), Background = FromHex(color), Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = d.Label, FontSize = 10, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            row.Children.Add(col);
        }
        target.Children.Add(row);
    }

    FrameworkElement Donut(List<(int N, string Color)> parts, double size, double thick, string center, string sub)
    {
        var cv = new Canvas { Width = size, Height = size };
        double r = (size - thick) / 2, cx = size / 2, cy = size / 2, total = Math.Max(1, parts.Sum(p => p.N)), start = -90;
        foreach (var p in parts)
        {
            double sweep = 360.0 * p.N / total;
            Shape shape;
            if (sweep >= 359.9) shape = new Ellipse { Width = size - thick, Height = size - thick, Stroke = FromHex(p.Color), StrokeThickness = thick, Margin = new Thickness(thick / 2) };
            else
            {
                Point Pt(double a) => new(cx + r * Math.Cos(a * Math.PI / 180), cy + r * Math.Sin(a * Math.PI / 180));
                var fig = new PathFigure { StartPoint = Pt(start) };
                fig.Segments.Add(new ArcSegment(Pt(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true));
                shape = new System.Windows.Shapes.Path { Data = new PathGeometry(new[] { fig }), Stroke = FromHex(p.Color), StrokeThickness = thick };
            }
            cv.Children.Add(shape);
            start += sweep;
        }
        var t = new StackPanel { Width = size, Height = size };
        var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        inner.Children.Add(new TextBlock { Text = center, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center });
        inner.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center });
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(cv); g.Children.Add(inner);
        return g;
    }
}
