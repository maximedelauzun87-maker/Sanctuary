using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Jeux « recompilés » : portages PC faits par des fans à partir de jeux console (N64…), téléchargés depuis leur page GitHub officielle.
/// Chaque portage demande ta propre copie du jeu (ROM) à son premier lancement : Sanctuary ne la fournit pas.</summary>
public partial class MainWindow
{
    sealed record RecompDef(string Key, string Title, string Repo, string Console, string Desc);

    static readonly RecompDef[] RecompCatalog =
    {
        new("zelda-mm", "The Legend of Zelda: Majora's Mask", "Zelda64Recomp/Zelda64Recomp", "Nintendo 64", "Zelda 64: Recompiled : 60+ images/s, écran large, mods, support manette."),
        new("banjo", "Banjo-Kazooie", "BanjoRecomp/BanjoRecomp", "Nintendo 64", "BanjoRecomp : Banjo-Kazooie en natif sur PC, avec options graphiques modernes."),
        new("dino", "Dinosaur Planet", "Francessco121/dino-recomp", "Nintendo 64", "Dinosaur Planet: Recompiled : le jeu Rare abandonné (futur Star Fox Adventures)."),
        new("starfox", "Star Fox 64", "HarbourMasters/Starship", "Nintendo 64", "Starship : portage PC de Star Fox 64."),
        new("mk64", "Mario Kart 64", "sonicdcer/MarioKart64Recomp", "Nintendo 64", "MarioKart64Recomp : Mario Kart 64 recompilé pour PC."),
        new("goemon", "Mystical Ninja Starring Goemon", "klorfmorf/Goemon64Recomp", "Nintendo 64", "Goemon64Recomp : Goemon sur Nintendo 64, en natif."),
        new("megaman64", "Mega Man 64", "MegaMan64Recomp/MegaMan64Recompiled", "Nintendo 64", "MegaMan64Recompiled : Mega Man 64 sur PC."),
        new("dnzh", "Duke Nukem: Zero Hour", "sonicdcer/DNZHRecomp", "Nintendo 64", "Duke Nukem Zero Hour: Recompiled."),
    };

    /// <summary>Dossier de mes jeux recompilés : F:\Recompilés (ou celui de recomp_dir dans config.json) ; à défaut C:\Users\nom\Recompiles.</summary>
    string RecompRoot
    {
        get
        {
            foreach (var c in new[] { cfg.RecompDir, @"F:\Recompilés", @"F:\Recompiles", @"F:\Recompilés" })
                if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c.Trim())) return c.Trim();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recompiles");
        }
    }

    static RecompDef RecompByFolder(string folder)
    {
        var f = NormName(folder);
        var d = RecompCatalog.FirstOrDefault(x => f == NormName(x.Key) || f.Contains(NormName(x.Title)));
        if (d != null) return d;
        string key = f.Contains("zelda") ? "zelda-mm" : f.Contains("banjo") ? "banjo" : f.Contains("dino") ? "dino" : f.Contains("starship") || f.Contains("starfox") ? "starfox"
            : f.Contains("mariokart") || f.Contains("mk64") ? "mk64" : f.Contains("goemon") ? "goemon" : f.Contains("megaman") ? "megaman64" : f.Contains("duke") || f.Contains("dnzh") ? "dnzh" : null;
        return key == null ? null : RecompCatalog.First(x => x.Key == key);
    }

    /// <summary>RecompLauncher (catalogue de portages) : lancé avec Sanctuary, réduit dans la zone de notification s'il le permet. Son .exe est cherché dans le dossier des recompilés (ou recomp_launcher_exe dans config.json).</summary>
    internal void StartRecompLauncher()
    {
        try
        {
            if (Process.GetProcessesByName("RecompLauncher").Length > 0) return;
            var exe = cfg.RecompLauncherExe;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                var root = RecompRoot;
                exe = Directory.Exists(root) ? Directory.EnumerateFiles(root, "RecompLauncher*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault() : null;
            }
            if (exe == null) return;
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized });
            LogAdd("RecompLauncher lancé (zone de notification) : " + exe);
        }
        catch (Exception ex) { LogAdd("RecompLauncher : " + ex.Message); }
    }

    /// <summary>Parcourt mon dossier de jeux recompilés : chaque sous-dossier est un jeu, son .exe est détecté et le jeu rangé dans la plateforme « Recompilés ».</summary>
    void RecompDir_Changed(object sender, RoutedEventArgs e)
    {
        if (abanLoading || RecompDirBox == null) return;
        cfg.RecompDir = RecompDirBox.Text.Trim(); cfg.Save();
    }

    void RecompBrowse_Click(object sender, RoutedEventArgs e) { var d = PickFolder(this, "Dossier des jeux recompilés"); if (d != null) RecompDirBox.Text = d; }

    async void RecompScan_Click(object sender, RoutedEventArgs e)
    {
        var root = RecompRoot;
        if (!Directory.Exists(root)) { SetStatus($"⚠ Recompilés : dossier introuvable ({root}). Choisis-le dans Paramètres."); return; }
        int n = await RecompScanAsync();
        if (n == 0) SetStatus($"🧩 Recompilés : aucun nouveau jeu dans {root} (un sous-dossier par jeu, avec son .exe).");
    }

    internal async Task<int> RecompScanAsync()
    {
        int added = 0;
        try
        {
            // les anciens portages du catalogue (jamais installés, sans .exe) sont retirés de la plateforme et de la bibliothèque
            var catCol = colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals("Recompilés", StringComparison.OrdinalIgnoreCase));
            if (catCol != null)
            {
                var gone = catCol.Games.Where(x => RecompCatalog.Any(d => NormName(d.Title) == NormName(x.Name)) && string.IsNullOrEmpty(MetaOverrides.Get(x.Id)?.Target)).ToList();
                if (gone.Count > 0)
                {
                    foreach (var x in gone) catCol.Games.RemoveAll(y => y.Id == x.Id);
                    lock (lib.Lock) foreach (var x in gone) lib.Games.Remove(x.Id.ToString());
                    colStore.Save(); lib.Save();
                    await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); });
                    LogAdd($"Recompilés : {gone.Count} portage(s) du catalogue retiré(s).");
                }
            }
            var root = RecompRoot;
            if (!Directory.Exists(root) || root.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase) && !Directory.EnumerateDirectories(root).Any()) return 0;
            var known = new List<string>();
            lock (lib.Lock) foreach (var g in lib.Games.Values) { var t = MetaOverrides.Get(g.Id)?.Target; if (!string.IsNullOrEmpty(t)) known.Add(t); }
            var subDirs = Directory.GetDirectories(root);
            LogAdd($"Recompilés : {subDirs.Length} sous-dossier(s) et {Directory.GetFiles(root, "*.exe").Length} .exe dans {root}.");
            // des .exe posés directement dans le dossier : chacun est un jeu (sauf RecompLauncher, installeurs, etc.)
            foreach (var f in Directory.EnumerateFiles(root, "*.exe").Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"unins|setup|install|crash|redist|updater|Sanctuary|RecompLauncher", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            {
                if (known.Any(t => t.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
                var fdef = RecompByFolder(Path.GetFileNameWithoutExtension(f));
                var fname = fdef?.Title ?? AbanCleanName(System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(f), @"[\s._\-]*(recompiled|recomp)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase) + ".x");
                var okf = await AbanRegisterAsync(fname, f, false, Path.GetFileNameWithoutExtension(f), "Recompilés");
                LogAdd($"Recompilés : {Path.GetFileName(f)} → « {fname} » : " + (okf ? "ajouté" : "non ajouté"));
                if (okf) added++;
            }
            foreach (var d in subDirs)
            {
                if (IsSanctuaryPath(d)) continue;
                if (known.Any(t => t.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) { LogAdd($"Recompilés : « {Path.GetFileName(d)} » est déjà dans la bibliothèque."); continue; }          // déjà dans la bibliothèque
                var exe = await Task.Run(() => AbanPickExe(d));
                if (exe == null || Path.GetFileName(exe).StartsWith("RecompLauncher", StringComparison.OrdinalIgnoreCase)) { LogAdd($"Recompilés : aucun jeu (.exe) dans « {Path.GetFileName(d)} »."); continue; }          // RecompLauncher n'est pas un jeu
                var def = RecompByFolder(Path.GetFileName(d));
                var name = def?.Title ?? AbanCleanName(System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(d), @"[\s._\-]*(recompiled|recomp)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase) + ".x");
                if (def != null) { cfg.RecompExes ??= new(); cfg.RecompExes[def.Key] = exe; cfg.Save(); }
                var okd = await AbanRegisterAsync(name, exe, false, Path.GetFileName(d), "Recompilés");
                LogAdd($"Recompilés : « {Path.GetFileName(d)} » → {Path.GetFileName(exe)} → « {name} » : " + (okd ? "ajouté" : "non ajouté (déjà présent ou refusé)"));
                if (okd) added++;
            }
            if (added > 0) { LogAdd($"Recompilés : {added} jeu(x) détecté(s) dans {root}."); SetStatus($"🧩 Recompilés : {added} jeu(x) détecté(s) dans {root} et ajouté(s) à la bibliothèque."); }
        }
        catch (Exception ex) { LogAdd("Recompilés (détection) : " + ex.Message); }
        return added;
    }
    readonly HashSet<string> recompBusy = new();

    string RecompExe(string key) => cfg.RecompExes != null && cfg.RecompExes.TryGetValue(key, out var p) && File.Exists(p) ? p : null;

    /// <summary>Le jeu est un portage recompilé du catalogue (rangé dans la plateforme « Recompilés ») ?</summary>
    RecompDef RecompOf(Game g)
    {
        if (g == null) return null;
        var n = NormName(g.Name);
        var def = RecompCatalog.FirstOrDefault(d => NormName(d.Title) == n);
        if (def == null) return null;
        return colStore.Collections.Any(c => c.Name.Trim().Equals("Recompilés", StringComparison.OrdinalIgnoreCase) && c.Games.Any(x => x.Id == g.Id)) ? def : null;
    }

    /// <summary>La plateforme « Recompilés » de la bibliothèque contient les jeux du catalogue (jaquettes IGDB) : Jouer sur un jeu pas encore installé le télécharge.</summary>
    async Task SeedRecompAsync()
    {
        try
        {
            var col = NewCollection("Recompilés"); if (col == null) return;
            var add = new List<Game>();
            foreach (var d in RecompCatalog)
            {
                if (col.Games.Any(x => NormName(x.Name) == NormName(d.Title))) continue;
                Game g = null;
                try { g = await AbanMatchAsync(d.Title, null, null); } catch { }
                lock (lib.Lock)
                {
                    if (g == null) { var id = LocalId(d.Title); g = new Game { Id = id, Name = d.Title, Slug = "loc-" + Math.Abs(id) }; }
                    if (!lib.Games.TryGetValue(g.Id.ToString(), out var have)) lib.Games[g.Id.ToString()] = g; else g = have;
                    if (g.Platforms == null) g.Platforms = new();
                    if (!g.Platforms.Contains("PC")) g.Platforms.Add("PC");
                    if (string.IsNullOrEmpty(g.Status)) g.Status = "toplay";
                    if (g.Added <= 0) g.Added = Fr.Now;
                }
                add.Add(g);
            }
            if (add.Count == 0) return;
            lib.Save();
            await Dispatcher.InvokeAsync(() => { BulkAddToCollection(col, add); BuildColList(); BuildLibPlats(); RefreshLibrary(); });
        }
        catch (Exception ex) { LogAdd("Recompilés : " + ex.Message); }
    }

    void OpenRecompPage()
    {
        RecompStatus.Text = "Portages PC faits par des fans, à partir de jeux console. Chacun te demandera ta propre copie du jeu (ROM) à son premier lancement.";
        BuildRecompList();
    }

    void BuildRecompList()
    {
        RecompList.Children.Clear();
        foreach (var d in RecompCatalog)
        {
            var def = d; var exe = RecompExe(def.Key); bool busy = recompBusy.Contains(def.Key);
            var title = new TextBlock { Text = def.Title, FontSize = 16, FontWeight = FontWeights.Bold };
            var sub = new TextBlock { Text = def.Console + "  ·  " + def.Desc, Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            var info = new StackPanel(); info.Children.Add(title); info.Children.Add(sub);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button Mk(string text, RoutedEventHandler h) { var b = new Button { Content = text, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(8, 0, 0, 0) }; b.Click += h; return b; }
            if (busy) btns.Children.Add(new TextBlock { Text = "⏳  Installation…", Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
            else if (exe != null)
            {
                btns.Children.Add(Mk("▶  Jouer", (_, _) => RecompPlay(def)));
                btns.Children.Add(Mk("🗑", (_, _) => RecompRemove(def)));
            }
            else
            {
                btns.Children.Add(Mk("⬇  Installer", async (_, _) => await RecompInstallAsync(def)));
                btns.Children.Add(Mk("📁  Je l'ai déjà", (_, _) => RecompPick(def)));
            }
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(btns, Dock.Right); row.Children.Add(btns); row.Children.Add(info);
            RecompList.Children.Add(new Border { Child = row, Background = Res("CardBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 10) });
        }
    }

    void RecompPlay(RecompDef d)
    {
        var exe = RecompExe(d.Key); if (exe == null) { BuildRecompList(); return; }
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true }); SetStatus($"▶ Lancement de « {d.Title} »…"); }
        catch (Exception ex) { SetStatus("✖ " + ex.Message); }
    }

    void RecompRemove(RecompDef d)
    {
        var exe = RecompExe(d.Key);
        var inRoot = exe != null && exe.StartsWith(RecompRoot, StringComparison.OrdinalIgnoreCase);
        var ask = inRoot ? $"Désinstaller « {d.Title} » ? Le dossier du portage sera supprimé (ta ROM n'est pas touchée)." : $"Retirer « {d.Title} » de cette page ? Les fichiers du jeu ne seront pas supprimés.";
        if (MessageBox.Show(this, ask, "Recompilés", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { if (inRoot) Directory.Delete(Path.Combine(RecompRoot, d.Key), true); } catch (Exception ex) { LogAdd("Recompilés : " + ex.Message); }
        cfg.RecompExes?.Remove(d.Key); cfg.Save(); BuildRecompList();
    }

    void RecompPick(RecompDef d)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"Programme de « {d.Title} » (recompilé)", Filter = "Programme (*.exe)|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        cfg.RecompExes ??= new(); cfg.RecompExes[d.Key] = dlg.FileName; cfg.Save();
        _ = AbanRegisterAsync(d.Title, dlg.FileName, true, null, "Recompilés");
        BuildRecompList();
    }

    async Task RecompInstallAsync(RecompDef d)
    {
        lock (recompBusy) if (!recompBusy.Add(d.Key)) return;
        BuildRecompList();
        string err = null;
        try
        {
            SetStatus($"⬇ Téléchargement de « {d.Title} »…");
            using var http = EmuHttp();
            var url = await GitHubAssetAsync(http, d.Repo, n => (n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) && !System.Text.RegularExpressions.Regex.IsMatch(n, @"linux|mac|osx|android|source|src|flatpak|appimage|arm", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && (System.Text.RegularExpressions.Regex.IsMatch(n, @"win", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
            url ??= await GitHubAssetAsync(http, d.Repo, n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(n, @"linux|mac|osx|android|source|src", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (url == null) err = $"Aucun téléchargement Windows trouvé pour « {d.Title} » (le projet n'a peut-être pas encore de version publiée). Utilise « Je l'ai déjà » si tu l'as installé.";
            else
            {
                var dir = Path.Combine(RecompRoot, d.Key);
                var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_recomp_" + d.Key + ".zip");
                await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
                if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
                Directory.CreateDirectory(dir);
                await Task.Run(() => ZipFile.ExtractToDirectory(tmp, dir, true));
                try { File.Delete(tmp); } catch { }
                var exe = Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories)
                    .Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"unins|crash|vc_?redist|updater|setup", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (exe == null) err = $"« {d.Title} » téléchargé, mais son programme est introuvable dans l'archive.";
                else
                {
                    cfg.RecompExes ??= new(); cfg.RecompExes[d.Key] = exe; cfg.Save();
                    await AbanRegisterAsync(d.Title, exe, false, null, "Recompilés");
                    SetStatus($"✔ « {d.Title} » installé : au premier lancement, indique ta propre copie du jeu (ROM).");
                }
            }
        }
        catch (Exception ex) { err = $"{d.Title} : {ex.Message}"; }
        finally { lock (recompBusy) recompBusy.Remove(d.Key); }
        if (err != null) { LogAdd("Recompilés : " + err); SetStatus("✖ " + err); }
        if (page == "recomp") BuildRecompList();
    }
}
