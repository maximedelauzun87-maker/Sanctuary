using System.Diagnostics;
using System.Windows;

namespace RAWGame;

/// <summary>Page « PS3 (RPCS3) » : les jeux installés dans RPCS3, reliés à IGDB, lançables depuis Sanctuary.</summary>
public partial class MainWindow
{
    Rpcs3Cache ps3Cache = Rpcs3Cache.Load();
    bool ps3Busy;

    void OpenPs3Page() => BuildPs3List();

    void BuildPs3List()
    {
        Ps3PurgeIgnored();
        var games = new List<Game>();
        foreach (var e in ps3Cache.Entries)
        {
            if (e.Game == null) continue;
            if (games.Any(g => g.Id == e.Game.Id)) continue;
            ApplyLibStatus(e.Game);
            games.Add(e.Game);
        }
        Ps3Items.ItemsSource = games;
        foreach (var g in games) StartCoverFor(g, CancellationToken.None);

        int notFound = ps3Cache.Entries.Count(e => e.Searched && e.Game == null);
        Ps3Info.Text = ps3Cache.Entries.Count == 0
            ? "Aucun jeu pour l'instant : indiquez le dossier de RPCS3 dans Paramètres, puis cliquez sur « Scanner RPCS3 »."
            : $"{ps3Cache.Entries.Count} jeu(x) dans RPCS3  ·  {games.Count} relié(s) à IGDB"
              + (notFound > 0 ? $"  ·  {notFound} sans fiche IGDB (voir le journal)" : "")
              + (ps3Cache.Updated > 0 ? "  ·  scan du " + DateTimeOffset.FromUnixTimeSeconds((long)ps3Cache.Updated).LocalDateTime.ToString("dd/MM HH:mm") : "");
    }

    async void Ps3Scan_Click(object sender, RoutedEventArgs e) => await Ps3ScanAsync();

    /// <summary>Paramètres : scanne RPCS3, relie les jeux à IGDB puis les ajoute à la bibliothèque (avec compte rendu).</summary>
    async void Ps3Import_Click(object sender, RoutedEventArgs e)
    {
        if (!rpcs3.Configured) { MessageBox.Show(this, "Indiquez d'abord le dossier de RPCS3 (celui qui contient « dev_hdd0 ») dans Paramètres.", "RPCS3"); return; }
        await Ps3ScanAsync();
        int total = ps3Cache.Entries.Count;
        var linked = ps3Cache.Entries.Where(x => x.Game != null).Select(x => x.Game)
            .GroupBy(g => g.Id).Select(x => x.First()).ToList();
        var missing = linked.Where(g => { ApplyLibStatus(g); return string.IsNullOrEmpty(g.Status); }).ToList();
        string head = $"{total} jeu(x) trouvé(s) dans RPCS3 · {linked.Count} relié(s) à IGDB · {linked.Count - missing.Count} déjà dans la bibliothèque.";
        if (total == 0)
        {
            MessageBox.Show(this, "Aucun jeu trouvé dans RPCS3. Vérifiez le dossier (il doit contenir « dev_hdd0 » et « config »).", "RPCS3");
            return;
        }
        if (missing.Count == 0) { MessageBox.Show(this, head + "\nRien à ajouter.", "RPCS3"); return; }
        if (MessageBox.Show(this, head + $"\n\nAjouter {missing.Count} jeu(x) à votre bibliothèque (statut « Pas joué ») ?",
                "RPCS3", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        int ok = 0, fail = 0, n = 0;
        foreach (var g in missing)
        {
            n++;
            SetStatus($"Ajout {n}/{missing.Count} : {g.Name}");
            lock (lib.Lock)
            {
                if (!lib.Games.TryGetValue(g.Id.ToString(), out var le)) { le = g.CloneForLibrary(); lib.Games[g.Id.ToString()] = le; }
                le.Status = "owned"; le.Dirty = true; lib.Tombstones.Remove(g.Id);
            }
            g.Status = "owned";
            try
            {
                if (string.IsNullOrEmpty(cfg.Token) || await igdb.PushStatusAsync(g.Id, "owned"))
                {
                    ok++;
                    lock (lib.Lock) { if (lib.Games.TryGetValue(g.Id.ToString(), out var le)) le.Dirty = false; }
                }
                else { fail++; LogAdd($"RPCS3 : ajout refusé : « {g.Name} »"); }
            }
            catch (Exception ex) { fail++; LogAdd($"RPCS3 {g.Name} : {ex.Message}"); }
        }
        lib.Save();
        RefreshLibrary();
        SetStatus($"✔ RPCS3 : {ok} jeu(x) ajouté(s)" + (fail > 0 ? $", {fail} refusé(s)" : "") + ".");
        MessageBox.Show(this, $"{ok} jeu(x) ajouté(s) à votre bibliothèque." + (fail > 0 ? $"\n{fail} refusé(s) (voir le journal ; ils restent dans la bibliothèque locale)." : ""), "RPCS3");
    }

    internal event Action Ps3Exited;       // un jeu RPCS3 vient de se fermer (les trophées ont pu changer)
    bool ps3Scanned;
    /// <summary>Lit la liste des jeux RPCS3 une seule fois par session (si la liste est vide ou qu'un jeu PS3 n'y figure pas encore).</summary>
    internal async Task EnsurePs3ScanAsync()
    {
        if (ps3Scanned || !rpcs3.Configured) return;
        ps3Scanned = true;
        try { await Ps3ScanAsync(); } catch (Exception ex) { LogAdd("RPCS3 : " + ex.Message); }
    }

    /// <summary>Jeux RPCS3 qu'on ne veut plus voir détectés (jamais ajoutés par le scan).</summary>
    static bool Ps3Ignored(string title) => System.Text.RegularExpressions.Regex.IsMatch(title ?? "", @"shadow\s+of\s+the\s+colossus", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Retire les jeux ignorés de la liste RPCS3 déjà en mémoire et de la collection « RPCS3 ».</summary>
    void Ps3PurgeIgnored()
    {
        try
        {
            ps3Cache.Entries = ps3Cache.Entries.Where(x => !Ps3Ignored(x.Title) && !Ps3Ignored(x.Game?.Name)).ToList();
            bool ch = false;
            foreach (var c in colStore.Collections.Where(c => c.Name.Trim().Equals("RPCS3", StringComparison.OrdinalIgnoreCase)))
                foreach (var g in c.Games.Where(g => Ps3Ignored(g.Name)).ToList()) { c.Games.Remove(g); ch = true; }
            if (ch) { colStore.Updated = Fr.Now; colStore.Save(); }
        }
        catch { }
    }

    async Task Ps3ScanAsync()
    {
        Ps3PurgeIgnored();
        if (ps3Busy) return;
        if (!rpcs3.Configured) { SetStatus("Indiquez d'abord le dossier de RPCS3 dans Paramètres."); return; }
        ps3Busy = true; Ps3ScanBtn.IsEnabled = false;
        try
        {
            SetStatus("Lecture de la liste des jeux RPCS3…");
            var found = await Task.Run(() => { try { return Rpcs3Library.Scan(cfg.Rpcs3Path); } catch when (Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath).Length > 0) { return new List<Rpcs3Entry>(); } });
            var isos = await Task.Run(() => Rpcs3Library.ScanIsos(Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath)));
            LogAdd($"RPCS3 : {found.Count} jeu(x) installé(s), {isos.Count} ISO dans « {Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath)} »");
            foreach (var iso in isos)
                if (!found.Any(x => x.Serial == iso.Serial || string.Equals(x.Path, iso.Path, StringComparison.OrdinalIgnoreCase))) found.Add(iso);
            found = found.Where(x => !IsJunkName(x.Title) && !IsJunkName(x.Game?.Name ?? "") && !Ps3Ignored(x.Title)).OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            // on garde les fiches IGDB déjà trouvées
            foreach (var f in found)
            {
                var old = ps3Cache.Entries.FirstOrDefault(x => x.Serial == f.Serial);
                if (old != null && old.Searched && old.Title == f.Title && (old.Game == null || SimilarTitle(f.Title, old.Game.Name))) { f.Game = old.Game; f.Searched = true; }      // fiche mal reliée (autre jeu) : on la cherche de nouveau
            }
            ps3Cache.Entries = found;

            var todo = found.Where(x => !x.Searched).ToList();
            int done = 0;
            var gate = new SemaphoreSlim(3);
            await Task.WhenAll(todo.Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    await LinkPs3EntryAsync(entry);
                }
                catch (Exception ex) { LogAdd($"RPCS3 {entry.Title} : {ex.Message}"); }
                finally
                {
                    gate.Release();
                    int d = Interlocked.Increment(ref done);
                    _ = Dispatcher.BeginInvoke(() => SetStatus($"RPCS3 : {d} / {todo.Count} jeux reliés à IGDB…"));
                }
            }));

            ps3Cache.Updated = Fr.Now;
            ps3Cache.Save();
            SyncPs3Keys();
            BuildPs3List();
            SyncRpcs3Collection();
            SetStatus($"✔ RPCS3 : {found.Count} jeux trouvés.");
        }
        catch (Exception ex) { LogAdd("RPCS3 : " + ex.Message); SetStatus("✖ RPCS3 : " + ex.Message); }
        finally { ps3Busy = false; Ps3ScanBtn.IsEnabled = true; }
    }

    /// <summary>Ajoute (sans recherche IGDB) les jeux ISO du dossier ISO aux entrées RPCS3, en silence.</summary>
    /// <summary>Si rpcs3.exe n'est pas encore lié, le cherche tout seul et enregistre son dossier.</summary>
    internal void EnsureRpcs3Exe()
    {
        if (Rpcs3Library.ExePath(cfg.Rpcs3Path) != null) return;
        var f = Rpcs3Library.FindExeFolder(Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath));
        if (f == null) return;
        cfg.Rpcs3Path = f; cfg.Save();
        Dispatcher.BeginInvoke(() => { Rpcs3Box.Text = f; });
        LogAdd("RPCS3 : rpcs3.exe trouvé dans " + f);
    }

    void Rpcs3Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir rpcs3.exe", Filter = "rpcs3.exe|rpcs3.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        var dir = System.IO.Path.GetDirectoryName(dlg.FileName);
        Rpcs3Box.Text = dir; cfg.Rpcs3Path = dir; cfg.Save();
        Rpcs3Result.Text = rpcs3.Test();
        _ = MergeIsoEntriesAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => { SyncRpcs3Collection(); BuildPs3List(); }));
    }

    /// <summary>Au démarrage : cherche les ISO / jeux PS3 du dossier, les relie à IGDB et met à jour la collection RPCS3.</summary>
    async Task StartupIsoScanAsync()
    {
        try
        {
            if (ps3Busy) return;
            var before = ps3Cache.Entries.Count;
            await MergeIsoEntriesAsync();
            await Dispatcher.InvokeAsync(() => { SyncRpcs3Collection(); BuildPs3List(); RefreshLibrary(); });
            LogAdd($"RPCS3 : détection au démarrage — {ps3Cache.Entries.Count} jeu(x) (avant : {before}) ; dossier « {Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath)} » ; rpcs3.exe : {(Rpcs3Library.ExePath(cfg.Rpcs3Path) != null ? "trouvé" : "introuvable")}");
        }
        catch (Exception ex) { LogAdd("RPCS3 démarrage : " + ex.Message); }
    }

    internal async Task MergeIsoEntriesAsync()
    {
        EnsureRpcs3Exe();          // rpcs3.exe sert à lancer les jeux, pas à les détecter : la détection se fait même sans lui
        var folder = Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath);
        if (folder.Length == 0) { LogAdd("RPCS3 : dossier des ISO introuvable (Paramètres > RPCS3, ou F:\\Emulation\\PS3)"); return; }
        var isos = (await Task.Run(() => Rpcs3Library.ScanIsos(folder))).Where(i => !IsJunkName(i.Title ?? "")).ToList();   // « PS3 ISO » = nom du dossier, pas un jeu
        LogAdd($"RPCS3 : {isos.Count} ISO / dossier(s) de jeu trouvé(s) dans « {folder} »");
        bool changed = false;
        var keep = ps3Cache.Entries.Where(x => !x.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || isos.Any(i => string.Equals(i.Path, x.Path, StringComparison.OrdinalIgnoreCase))).ToList();
        if (keep.Count != ps3Cache.Entries.Count) { ps3Cache.Entries = keep; changed = true; }
        foreach (var iso in isos)
            if (!ps3Cache.Entries.Any(x => x.Serial == iso.Serial || string.Equals(x.Path, iso.Path, StringComparison.OrdinalIgnoreCase)))
            { ps3Cache.Entries.Add(iso); changed = true; }
        // chaque ISO est relié à sa fiche IGDB (donc à la jaquette, au bouton Jouer et aux succès) sans attendre un « Scanner RPCS3 »
        var todo = ps3Cache.Entries.Where(x => !x.Searched && x.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var entry in todo)
        {
            try
            {
                await LinkPs3EntryAsync(entry); changed = true;
            }
            catch (Exception ex) { LogAdd($"RPCS3 ISO {entry.Title} : {ex.Message}"); }
        }
        if (changed) ps3Cache.Save();
    }

    /// <summary>Relie une entrée RPCS3 à sa fiche IGDB : d'abord par le titre lu dans le jeu (PARAM.SFO), puis par le nom du fichier ISO / du dossier.</summary>
    async Task LinkPs3EntryAsync(Rpcs3Entry entry)
    {
        static string Clean(string t) => System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(t ?? "", @"\s*[\(\[].*?[\)\]]", ""),
            @"[\s_\.]*\b(?:B[LC][A-Z]{2}\d{5}|NP[A-Z]{2}\d{5}|PS3|ISO|USA|EUR|PAL|NTSC|MULTI\d*|FR|EN)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Replace('_', ' ').Replace('.', ' ').Trim();
        var file = System.IO.Path.GetFileNameWithoutExtension(entry.Path.TrimEnd('\\', '/'));
        var queries = new List<string>();
        foreach (var q in new[] { Clean(entry.Title), Clean(file) }) if (q.Length >= 2 && !queries.Contains(q, StringComparer.OrdinalIgnoreCase)) queries.Add(q);
        Game best = null; string how = "";
        foreach (var title in queries)
        {
            var (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "16");       // 16 = PlayStation 3
            if (res.Count == 0) (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "");
            var n = Models_Norm(title);
            best = res.FirstOrDefault(g => Models_Norm(g.Name) == n) ?? res.FirstOrDefault(g => SimilarTitle(title, g.Name));
            if (best != null) { how = title == queries[0] ? "titre" : "nom du fichier"; break; }
        }
        entry.Game = best; entry.Searched = true;
        LogAdd(best != null ? $"RPCS3 : « {entry.Title} » ({System.IO.Path.GetFileName(entry.Path.TrimEnd('\\', '/'))}) → « {best.Name} » [{how}]" : $"RPCS3 : aucune fiche IGDB pour « {entry.Title} » / fichier « {file} »");
    }

    static string Models_Norm(string s) => NormName(s);
    /// <summary>Le titre RPCS3 et le nom IGDB désignent le même jeu (à une mention d'édition près).</summary>
    static bool SimilarTitle(string a, string b)
    {
        var x = NormName(a); var y = NormName(b);
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || AchSources.ContainsSameGame(x, y) || AchSources.ContainsSameGame(y, x) || SameWords(a, b);
    }

    /// <summary>Ajoute à la bibliothèque IGDB (statut « Pas joué ») les jeux RPCS3 qui n'y sont pas encore.</summary>
    void Ps3AddAll_Click(object sender, RoutedEventArgs e)
    {
        var missing = ps3Cache.Entries.Where(x => x.Game != null).Select(x => x.Game)
            .GroupBy(g => g.Id).Select(x => x.First()).Where(g => { ApplyLibStatus(g); return string.IsNullOrEmpty(g.Status); }).ToList();
        if (missing.Count == 0) { SetStatus("Tous vos jeux RPCS3 sont déjà dans la bibliothèque."); return; }
        if (MessageBox.Show(this, $"Ajouter {missing.Count} jeu(x) PS3 à votre bibliothèque (statut « Pas joué ») ?",
                "Ajouter à la bibliothèque", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var g in missing) SetGameStatus(g, "owned");
        BuildPs3List();
    }

    /// <summary>Met tous les jeux PS3 reliés à IGDB dans la collection IGDB « PS3 » (créée si besoin).</summary>
    async void Ps3ToCollection_Click(object sender, RoutedEventArgs e)
    {
        var games = Ps3Games();
        if (games.Count == 0) { SetStatus("Aucun jeu PS3 relié à IGDB : scannez d'abord RPCS3."); return; }
        if (MessageBox.Show(this, $"Mettre {games.Count} jeu(x) PS3 dans la collection « PS3 » (créée si elle n'existe pas) ?",
                "Collection PS3", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var data = NewCollection("PS3");
            if (data == null) return;
            int ok = 0, done = 0;
            foreach (var g in games)
            {
                done++;
                if (data.Games.Any(x => x.Id == g.Id)) { ok++; continue; }
                SetStatus($"Collection PS3 : {done}/{games.Count} — {g.Name}");
                if (await SetInCollectionAsync(data, g, true)) ok++;
            }
            SetStatus($"✔ Collection « PS3 » : {ok}/{games.Count} jeu(x).");
        }
        catch (Exception ex) { LogAdd("Collection PS3 : " + ex.Message); SetStatus("✖ " + ex.Message); }
    }

    /// <summary>Collection « RPCS3 » (rubrique PC, logo RPCS3) : tous les jeux de l'émulateur, reliés à IGDB ou non.</summary>
    internal void SyncRpcs3Collection()
    {
        try
        {
            if (ps3Cache.Entries.Count == 0) return;
            var games = new List<Game>();
            foreach (var e in ps3Cache.Entries)
            {
                if (e.Game != null) { games.Add(e.Game); continue; }
                if (string.IsNullOrWhiteSpace(e.Title)) continue;
                var id = LocalId(e.Title);
                if (lib.Games.TryGetValue(id.ToString(), out var exg)) { games.Add(exg); continue; }          // jeu déjà là (renommé à la main ?) : on garde son nom
                games.Add(new Game { Id = id, Name = e.Title, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "PlayStation 3" } });
            }
            // un seul exemplaire par jeu (même nom = même jeu), on garde la fiche IGDB quand elle existe
            games = games.GroupBy(g => NormName(g.Name)).Select(gr => gr.FirstOrDefault(x => !(x.Slug ?? "").StartsWith("loc-")) ?? gr.First()).ToList();
            var c = NewCollection("RPCS3");
            if (c != null)
            {
                var keepIds = games.Select(g => g.Id).ToHashSet(); var names = games.Select(g => NormName(g.Name)).ToHashSet();
                c.Games.RemoveAll(x => !keepIds.Contains(x.Id) && names.Contains(NormName(x.Name)));      // anciennes fiches locales remplacées par la fiche IGDB
                c.Games = c.Games.GroupBy(x => NormName(x.Name)).Select(gr => gr.First()).ToList();
                c.Games.RemoveAll(x => !keepIds.Contains(x.Id));          // la collection RPCS3 = exactement les jeux de l'émulateur
                foreach (var g in games) { var i0 = c.Games.FindIndex(x => x.Id == g.Id); if (i0 >= 0) c.Games[i0] = g.CloneForLibrary(); }      // fiches rafraîchies (nom / jaquette cohérents)
                BulkAddToCollection(c, games);
            }
        }
        catch (Exception ex) { LogAdd("Collection RPCS3 : " + ex.Message); }
    }

    /// <summary>Jeux PS3 de RPCS3 reliés à IGDB (affichés dans Ma bibliothèque > « PS3 (RPCS3) »).</summary>
    internal List<Game> Ps3Games()
    {
        var games = new List<Game>();
        foreach (var e in ps3Cache.Entries)
        {
            if (e.Game == null || games.Any(g => g.Id == e.Game.Id)) continue;
            ApplyLibStatus(e.Game);
            games.Add(e.Game);
        }
        return games;
    }

    // ---- utilisés par la fiche d'un jeu
    internal bool Rpcs3Ready => Rpcs3Library.ExePath(cfg.Rpcs3Path) != null;
    /// <summary>Entrée RPCS3 d'un jeu : par fiche IGDB reliée, sinon par le nom (jeux locaux de la collection « RPCS3 »).</summary>
    /// <summary>Dossier de trophées / succès donné à la main pour ce jeu (métadonnées) : chemin, identifiant NPWR… ou « none » ; null sans choix.</summary>
    internal string TrophyLinkOf(Game g)
    {
        try { return cfg.Ps3TrophyLinks != null && cfg.Ps3TrophyLinks.TryGetValue(Rpcs3Client.NameKey(Ps3TrophyName(g)), out var v) ? v : null; }
        catch { return null; }
    }

    /// <summary>Nom à utiliser pour retrouver les trophées d'un jeu PS3 : le titre de l'entrée RPCS3 s'il est utilisable (« PS3 » seul = titre inconnu), sinon le nom du jeu.</summary>
    internal string Ps3TrophyName(Game g)
    {
        var t = Ps3EntryOf(g)?.Title;
        if (string.IsNullOrWhiteSpace(t) || Rpcs3Client.NameKey(t) is "ps3" or "playstation3" or "") return g.Name;
        return t;
    }

    internal Rpcs3Entry Ps3EntryOf(Game g)
    {
        if (g == null || ps3Cache.Entries.Count == 0) return null;
        var byId = ps3Cache.Entries.FirstOrDefault(x => x.Game != null && x.Game.Id == g.Id);
        if (byId != null) return byId;
        var n = NormName(g.Name);
        if (n.Length < 3) return null;
        return ps3Cache.Entries.FirstOrDefault(x => NormName(x.Title) == n || (x.Game != null && NormName(x.Game.Name) == n))
            ?? ps3Cache.Entries.FirstOrDefault(x => { var t = NormName(x.Title); return AchSources.ContainsSameGame(n, t) || AchSources.ContainsSameGame(t, n); })
            ?? ps3Cache.Entries.FirstOrDefault(x => SameWords(g.Name, x.Title) || (x.Game != null && SameWords(g.Name, x.Game.Name)))
            ?? (colStore.Collections.Any(c => PlatformIcons.KeyOf(c.Name) == "rpcs3" && c.Games.Any(cg => cg.Id == g.Id))          // le jeu est dans la collection RPCS3 : un titre qui contient l'autre suffit (« 007 Blood Stone » / « James Bond 007: Blood Stone »)
                ? ps3Cache.Entries.FirstOrDefault(x => { var t = NormName(x.Title); return t.Length >= 6 && (n.Contains(t) || t.Contains(n)); })
                : null);
    }

    static readonly HashSet<string> NameNoise = new() { "the", "a", "an", "of", "and", "le", "la", "les", "de", "du", "des", "et", "edition", "game", "ps3", "playstation", "3", "hd", "remastered", "digital" };

    /// <summary>Même jeu à quelques mots près : tous les mots du titre le plus court (au moins 3 mots utiles) se retrouvent dans l'autre
    /// (« SpongeBob SquarePants: Plankton's Robotic Revenge » = « Plankton's Robotic Revenge »).</summary>
    static bool SameWords(string a, string b)
    {
        static HashSet<string> W(string t) => System.Text.RegularExpressions.Regex.Split((t ?? "").ToLowerInvariant().Replace("'", "").Replace("’", ""), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0 && !NameNoise.Contains(w)).ToHashSet();
        var x = W(a); var y = W(b);
        if (x.Count == 0 || y.Count == 0) return false;
        var small = x.Count <= y.Count ? x : y; var big = ReferenceEquals(small, x) ? y : x;
        return small.Count >= 3 && small.All(big.Contains);
    }

    /// <summary>Script AutoHotkey (.ahk) rangé dans le dossier scripts_ps3 de Sanctuary dont le nom (avant le premier tiret bas) est contenu dans le nom du jeu. Ex. : TimeCrisis_RPCS3_Sinden.ahk pour « Time Crisis: Razing Storm ».</summary>
    string Ps3ScriptFor(Game g)
    {
        try
        {
            var dir = System.IO.Path.Combine(Paths.Data, "scripts_ps3");
            System.IO.Directory.CreateDirectory(dir);
            static string Alnum(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            var gname = Alnum(g.Name);
            foreach (var f in System.IO.Directory.EnumerateFiles(dir, "*.ahk"))
            {
                var stem = System.IO.Path.GetFileNameWithoutExtension(f); int us = stem.IndexOf('_'); if (us > 0) stem = stem.Substring(0, us);
                var key = Alnum(stem);
                if (key.Length >= 4 && gname.Contains(key)) return f;
            }
        }
        catch { }
        return null;
    }

    internal string LaunchPs3(Game g)
    {
        var err = LaunchPs3Core(g);
        if (err == null) MarkPlayed(g);
        return err;
    }

    string LaunchPs3Core(Game g)
    {
        var entry = Ps3EntryOf(g);
        if (entry == null) return "Ce jeu n'est pas dans votre liste RPCS3.";
        var script = Ps3ScriptFor(g);
        if (script != null)          // script AutoHotkey du jeu (ex. pistolet Sinden) : c'est lui qui lance RPCS3
        {
            try { Process.Start(new ProcessStartInfo(script) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(script) }); LogAdd("PS3 : script lancé : " + script); return null; }
            catch (Exception exS) { return "Script AutoHotkey impossible à lancer (AutoHotkey v1 installé ?) : " + exS.Message; }
        }
        var exe = Rpcs3Library.ExePath(cfg.Rpcs3Path);
        if (exe == null) return "rpcs3.exe introuvable dans le dossier indiqué.";
        try
        {
            if (System.IO.Directory.Exists(entry.Path) && !System.IO.File.Exists(System.IO.Path.Combine(entry.Path, "USRDIR", "EBOOT.BIN")) && !System.IO.File.Exists(System.IO.Path.Combine(entry.Path, "PS3_GAME", "USRDIR", "EBOOT.BIN")) && !System.IO.File.Exists(System.IO.Path.Combine(entry.Path, "EBOOT.BIN")))
                return "Ce dossier n'est pas un jeu lançable (pas de EBOOT.BIN) : " + entry.Path + "\nC'est probablement une mise à jour, un DLC ou des données du jeu. Ajoute plutôt le dossier du jeu complet ou son ISO dans RPCS3 (Fichier > Ajouter des jeux).";
            PrepareRpcs3Pads(exe);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) };
            psi.ArgumentList.Add("--no-gui");
            psi.ArgumentList.Add(entry.Path);
            var proc = Process.Start(psi);
            if (proc != null)
            {
                BringEmulatorToFront(proc);
                proc.EnableRaisingEvents = true;
                proc.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() => { RefocusBigPicture(); Ps3Exited?.Invoke(); if (page == "home") OpenHomePage(); }));      // jeu fermé : le Big Picture reprend la main
            }
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Remet le Big Picture au premier plan (après la fermeture d'un jeu) pour que la manette le pilote de nouveau.</summary>
    internal void RefocusBigPicture()
    {
        try
        {
            var bp = bigWin; if (bp == null) return;
            if (bp.WindowState == WindowState.Minimized) bp.WindowState = WindowState.Maximized;
            bp.Show(); bp.Activate(); bp.Focus();
            SteamDialogPad.ForceForeground(new System.Windows.Interop.WindowInteropHelper(bp).Handle);
            // certains jeux mettent un moment à rendre la main : on réessaie un peu plus tard
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) => { t.Stop(); try { if (bigWin != null && !bigWin.IsActive) { bigWin.Activate(); SteamDialogPad.ForceForeground(new System.Windows.Interop.WindowInteropHelper(bigWin).Handle); } } catch { } };
            t.Start();
        }
        catch { }
    }

    // ---- tous les jeux lancés depuis le Big Picture : à la fermeture du jeu, il reprend la main
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] static extern IntPtr BpGetFg();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint BpGetPid(IntPtr h, out uint pid);
    bool bpMinimized;          // Sanctuary déjà réduit pour ce lancement
    bool bpWatch, bpSeenOther; int bpDesk; DateTime bpLaunchAt; System.Windows.Threading.DispatcherTimer bpTimer;

    internal void WatchBigPictureLaunch()
    {
        if (bigWin == null && (WindowState == WindowState.Minimized || !IsVisible)) return;          // ni Big Picture ni fenêtre visible : rien à réduire
        bpMinimized = false;
        bpWatch = true; bpSeenOther = false; bpDesk = 0; bpLaunchAt = DateTime.Now;
        bpTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bpTimer.Tick -= BpTick; bpTimer.Tick += BpTick; bpTimer.Start();
    }

    void BpTick(object s, EventArgs e)
    {
        try
        {
            if (!bpWatch || (bigWin == null && (WindowState == WindowState.Minimized || !IsVisible))) { bpWatch = false; bpTimer.Stop(); return; }
            var h = BpGetFg(); uint pid = 0; if (h != IntPtr.Zero) BpGetPid(h, out pid);
            if (pid == (uint)Environment.ProcessId) { if (bigWin.IsActive && bpSeenOther) { bpWatch = false; bpTimer.Stop(); } return; }
            string name = ""; try { if (pid != 0) name = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); } catch { }
            bool desktop = h == IntPtr.Zero || name is "explorer" or "searchhost" or "shellexperiencehost" or "startmenuexperiencehost" or "";
            if (!desktop)
            {
                bpSeenOther = true; bpDesk = 0;
                // le jeu (ou son lanceur) a gardé le premier plan plus de 4 s : Sanctuary se réduit pour ne plus apparaître derrière lui
                if (!bpMinimized && (DateTime.Now - bpLaunchAt).TotalSeconds > 4)
                {
                    bpMinimized = true;
                    try { if (bigWin != null && bigWin.WindowState != WindowState.Minimized) bigWin.WindowState = WindowState.Minimized; } catch { }
                    try { if (IsVisible && ShowInTaskbar && WindowState != WindowState.Minimized) WindowState = WindowState.Minimized; } catch { }
                }
                return;
            }
            bpDesk++;      // le bureau doit rester au premier plan quelques secondes (les changements de fenêtre au lancement d'un jeu sont brefs)
            if (bpSeenOther && bpDesk >= 4 && (DateTime.Now - bpLaunchAt).TotalSeconds > 20) { bpWatch = false; bpTimer.Stop(); RefocusBigPicture(); }
            else if (!bpSeenOther && (DateTime.Now - bpLaunchAt).TotalMinutes > 3) { bpWatch = false; bpTimer.Stop(); }
        }
        catch { }
    }

    /// <summary>Vrai quand aucun jeu n'est attendu et que rien n'a le focus (bureau / barre des tâches) : le Big Picture peut reprendre la main.</summary>
    /// <summary>Met la fenêtre de l'émulateur au premier plan (devant le Big Picture) dès qu'elle existe.</summary>
    internal void BringEmulatorToFront(Process proc)
    {
        if (proc == null) return;
        int tries = 0;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) =>
        {
            try
            {
                if (++tries > 60 || proc.HasExited) { t.Stop(); return; }
                proc.Refresh();
                var h = proc.MainWindowHandle;
                if (h == IntPtr.Zero)
                {
                    // l'émulateur peut ouvrir sa fenêtre dans un autre processus (Dolphin, DuckStation…) : on cherche par nom
                    foreach (var p in Process.GetProcesses())
                    {
                        try { var n = p.ProcessName.ToLowerInvariant(); if ((n.StartsWith("rpcs3") || n.StartsWith("duckstation") || n.StartsWith("pcsx2") || n.StartsWith("ppsspp") || n.StartsWith("snes9x") || n.StartsWith("rmg") || n.StartsWith("retroarch") || n.StartsWith("xenia") || n.StartsWith("dolphin")) && p.MainWindowHandle != IntPtr.Zero) { h = p.MainWindowHandle; break; } } catch { }
                        finally { p.Dispose(); }
                    }
                }
                if (h != IntPtr.Zero) { SteamDialogPad.ForceForeground(h); if (tries > 8) t.Stop(); }
            }
            catch { t.Stop(); }
        };
        t.Start();
    }

    internal bool BpShouldTakeFocus()
    {
        try
        {
            if (bpWatch || bigWin == null || AnyEmulatorRunning()) return false;
            var h = BpGetFg(); if (h == IntPtr.Zero) return true;
            BpGetPid(h, out var pid); if (pid == (uint)Environment.ProcessId) return false;
            var name = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
            return name is "explorer" or "searchhost" or "shellexperiencehost" or "startmenuexperiencehost";
        }
        catch { return false; }
    }

    // ---- jeux RPCS3 lancés (même directement dans RPCS3) : notés « joués récemment »
    System.Windows.Threading.DispatcherTimer rpcsWatch; string rpcsLastSerial = "";

    Game Ps3GameOfEntry(Rpcs3Entry e)
    {
        if (e == null) return null;
        if (e.Game != null) return e.Game;
        if (string.IsNullOrWhiteSpace(e.Title)) return null;
        var id = LocalId(e.Title);
        lock (lib.Lock) { if (lib.Games.TryGetValue(id.ToString(), out var g)) return g; }
        foreach (var c in colStore.Collections) { var hit = c.Games.FirstOrDefault(x => x.Id == id); if (hit != null) return hit; }
        return new Game { Id = id, Name = e.Title, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "PlayStation 3" } };
    }

    internal void StartRpcs3Watch()
    {
        rpcsWatch ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        rpcsWatch.Tick -= Rpcs3WatchTick; rpcsWatch.Tick += Rpcs3WatchTick; rpcsWatch.Start();
    }

    void Rpcs3WatchTick(object s, EventArgs ev)
    {
        try
        {
            if (ps3Cache.Entries.Count == 0) return;
            string title = null;
            foreach (var pr in Process.GetProcessesByName("rpcs3")) { try { if (!string.IsNullOrEmpty(pr.MainWindowTitle)) title = pr.MainWindowTitle; } catch { } }
            if (title == null) { rpcsLastSerial = ""; return; }
            var m = System.Text.RegularExpressions.Regex.Match(title, @"\b(B[LC][A-Z]{2}\d{5}|NP[A-Z]{2}\d{5})\b");
            if (!m.Success || m.Value == rpcsLastSerial) return;
            rpcsLastSerial = m.Value;
            var entry = ps3Cache.Entries.FirstOrDefault(x => string.Equals(x.Serial, m.Value, StringComparison.OrdinalIgnoreCase));
            var g = Ps3GameOfEntry(entry);
            if (g == null) return;
            if (cfg.LastPlayed != null && cfg.LastPlayed.TryGetValue(g.Id.ToString(), out var t) && Fr.Now - t < 120) { if (page == "home") OpenHomePage(); return; }   // déjà noté par Sanctuary
            MarkPlayed(g);
            if (page == "home") OpenHomePage();
        }
        catch { }
    }


    /// <summary>Retient les jeux de ma liste RPCS3 pour que la page Succès n'utilise jamais Exophase pour eux.</summary>
    internal void SyncPs3Keys()
    {
        try
        {
            var set = new HashSet<string>();
            foreach (var e in ps3Cache.Entries) { if (!string.IsNullOrWhiteSpace(e.Title)) set.Add(AchStore.KeyOf(e.Title)); if (e.Game != null) set.Add(AchStore.KeyOf(e.Game.Name)); }
            AchStore.Ps3Library = set;
            try { if (cfg.Ps3TrophyLinks != null && (cfg.Ps3TrophyLinks.Remove("ps3") | cfg.Ps3TrophyLinks.Remove("playstation3"))) cfg.Save(); } catch { }          // anciens choix enregistrés sous le faux nom « PS3 »
            Rpcs3Client.GamePaths.Clear();
            string K(string x) => System.Text.RegularExpressions.Regex.Replace((x ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^\p{L}\p{N}]+", "");
            foreach (var e in ps3Cache.Entries)
            {
                if (!string.IsNullOrWhiteSpace(e.Title) && K(e.Title) is not ("ps3" or "playstation3")) Rpcs3Client.GamePaths[K(e.Title)] = (e.Path, e.Serial);
                if (e.Game != null && !string.IsNullOrWhiteSpace(e.Game.Name)) Rpcs3Client.GamePaths[K(e.Game.Name)] = (e.Path, e.Serial);
            }
            achStore.Combine();
        }
        catch { }
    }

    internal List<(string Id, string Title, int Earned, int Total)> Rpcs3Sets()
    {
        try { return rpcs3.TrophySets(); } catch { return new(); }
    }
}
