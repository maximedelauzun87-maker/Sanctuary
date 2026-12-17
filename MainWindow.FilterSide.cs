using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Panneau de filtres à la manière de Steam : sections repliables avec cases à cocher et nombre de jeux, à droite de la bibliothèque. Dans une section les choix s'additionnent (OU), entre sections ils se combinent (ET).</summary>
public partial class MainWindow
{
    readonly HashSet<string> fGenres = new();
    int fModes, fBuckets, fInst;
    bool fGenresAll, fSideBuilt;
    string fGenreSig = "";
    StackPanel fGenreBody;
    readonly Dictionary<string, TextBlock> fCounts = new();
    readonly Dictionary<string, CheckBox> fChecks = new();

    static readonly (string Label, int Bit)[] FilterModeDefs = { ("Solo", 2), ("Multijoueur", 4), ("Coopération", 8), ("Écran partagé", 16), ("Massivement multijoueur", 32), ("Battle royale", 64) };
    static readonly (string Label, int Bit)[] FilterBucketDefs = { ("1 joueur", 1), ("2 joueurs", 2), ("3 à 4 joueurs", 4), ("Plus de 4 joueurs", 8) };
    static readonly (string Label, int Bit)[] FilterInstDefs = { ("Installés", 1), ("Non installés", 2) };

    CheckBox FilterCheck(string key, string label, bool isOn, Action<bool> set)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var ct = new TextBlock { FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(ct, 1); row.Children.Add(ct);
        var cb = new CheckBox { Content = row, IsChecked = isOn, Margin = new Thickness(0, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch };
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
        head.MouseLeftButtonUp += (s3, e3) => { bool v = holder.Visibility != Visibility.Visible; holder.Visibility = v ? Visibility.Visible : Visibility.Collapsed; chev.Text = v ? "▾" : "▸"; };
        var box = new StackPanel();
        box.Children.Add(head); box.Children.Add(holder);
        return new Border { Child = box, Padding = new Thickness(0, 8, 0, 8), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    static StackPanel FilterLabeled(string label, UIElement ctl)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        p.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 3) });
        p.Children.Add(ctl);
        return p;
    }

    void EnsureFilterSide()
    {
        if (fSideBuilt) return;
        fSideBuilt = true;
        FilterSide.Children.Clear();
        fGenreBody = new StackPanel();
        FilterSide.Children.Add(FilterSection("Genres", fGenreBody, true));
        var modes = new StackPanel();
        foreach (var d in FilterModeDefs) { int bit = d.Bit; modes.Children.Add(FilterCheck("m" + bit, d.Label, (fModes & bit) != 0, on => fModes = on ? fModes | bit : fModes & ~bit)); }
        FilterSide.Children.Add(FilterSection("Modes de jeu", modes, true));
        var buckets = new StackPanel();
        foreach (var d in FilterBucketDefs) { int bit = d.Bit; buckets.Children.Add(FilterCheck("b" + bit, d.Label, (fBuckets & bit) != 0, on => fBuckets = on ? fBuckets | bit : fBuckets & ~bit)); }
        FilterSide.Children.Add(FilterSection("Nombre de joueurs", buckets, true));
        var inst = new StackPanel();
        foreach (var d in FilterInstDefs) { int bit = d.Bit; inst.Children.Add(FilterCheck("i" + bit, d.Label, (fInst & bit) != 0, on => fInst = on ? fInst | bit : fInst & ~bit)); }
        FilterSide.Children.Add(FilterSection("Installation", inst, true));
        FHold.Children.Remove(FBoxYear); FilterSide.Children.Add(FilterSection("Année de sortie", FBoxYear, true));
        FHold.Children.Remove(FBoxNotes); FilterSide.Children.Add(FilterSection("Notes", FBoxNotes, false));
        FHold.Children.Remove(FBoxRank); FilterSide.Children.Add(FilterSection("Classement", FBoxRank, false));
    }

    /// <summary>Construit le panneau la première fois, puis met à jour le nombre de jeux de chaque case (et la liste des genres si elle change).</summary>
    void UpdateFilterSide(List<Game> all)
    {
        EnsureFilterSide();
        var gc = new Dictionary<string, int>();
        foreach (var g in all) foreach (var ge in g.Genres.Distinct()) gc[ge] = gc.GetValueOrDefault(ge) + 1;
        var sig = string.Join("|", gc.Keys.OrderBy(x => x)) + (fGenresAll ? "+" : "-");
        if (sig != fGenreSig)
        {
            fGenreSig = sig;
            foreach (var k in fChecks.Keys.Where(kk => kk.StartsWith("g:")).ToList()) { fChecks.Remove(k); fCounts.Remove(k); }
            fGenreBody.Children.Clear();
            var ordered = gc.OrderByDescending(kv => kv.Value).ThenBy(kv => Fr.Genre(kv.Key), StringComparer.CurrentCultureIgnoreCase).ToList();
            int shown = 0;
            foreach (var kv in ordered)
            {
                string en = kv.Key; bool sel = fGenres.Contains(en);
                if (!fGenresAll && shown >= 8 && !sel) continue;
                shown++;
                fGenreBody.Children.Add(FilterCheck("g:" + en, Fr.Genre(en), sel, on => { if (on) fGenres.Add(en); else fGenres.Remove(en); }));
            }
            if (ordered.Count > 8)
            {
                var more = new TextBlock { Text = fGenresAll ? "Afficher moins ▴" : $"Afficher plus ({ordered.Count - 8}) ▾", FontSize = 12, Foreground = Res("AccentBrush"), Cursor = Cursors.Hand, Margin = new Thickness(0, 4, 0, 0) };
                more.MouseLeftButtonUp += (s4, e4) => { fGenresAll = !fGenresAll; UpdateFilterSide(all); };
                fGenreBody.Children.Add(more);
            }
        }
        foreach (var kv in gc) if (fCounts.TryGetValue("g:" + kv.Key, out var t)) t.Text = kv.Value.ToString();
        foreach (var d in FilterModeDefs) fCounts["m" + d.Bit].Text = all.Count(g => (g.ModesBits & d.Bit) != 0).ToString();
        foreach (var d in FilterBucketDefs) fCounts["b" + d.Bit].Text = all.Count(g => FilterSpec.BucketOf(g) == d.Bit).ToString();
        fCounts["i1"].Text = all.Count(g => FilterSpec.IsInstalled(g)).ToString();
        fCounts["i2"].Text = all.Count(g => g.NotInstalled).ToString();
    }

    /// <summary>Remet les cases à cocher en accord avec les choix mémorisés (après un filtre enregistré ou une réinitialisation).</summary>
    void SyncFilterChecks()
    {
        var pv = suppress; suppress = true;
        try
        {
            foreach (var kv in fChecks)
            {
                var k = kv.Key; bool on = k[0] switch { 'g' => fGenres.Contains(k.Substring(2)), 'm' => (fModes & int.Parse(k.Substring(1))) != 0, 'b' => (fBuckets & int.Parse(k.Substring(1))) != 0, _ => (fInst & int.Parse(k.Substring(1))) != 0 };
                kv.Value.IsChecked = on;
            }
        }
        finally { suppress = pv; }
    }

    /// <summary>Nombre de sections de filtre actives, affiché sur le bouton « Filtres ».</summary>
    void UpdateFilterBadge()
    {
        int n = (fGenres.Count > 0 ? 1 : 0) + (fModes != 0 ? 1 : 0) + (fBuckets != 0 ? 1 : 0) + (fInst != 0 ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(FYearFrom.Text) || !string.IsNullOrWhiteSpace(FYearTo.Text) ? 1 : 0)
            + (FMine.SelectedIndex > 0 ? 1 : 0) + (FRawg.SelectedIndex > 0 ? 1 : 0) + (FRankBy.SelectedIndex > 0 ? 1 : 0) + (FTop.SelectedIndex > 0 ? 1 : 0);
        FiltBtn.Content = n > 0 ? $"⚙  Filtres ({n})" : "⚙  Filtres";
    }
}
