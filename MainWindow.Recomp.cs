using System.Windows;
using System.Diagnostics;
using System.IO;

namespace RAWGame;

/// <summary>Jeux « recompilation » : portages PC faits par des fans, installés par RecompLauncher dans F:\Recompilation (un sous-dossier par jeu, avec son .exe).
/// Ils sont détectés au démarrage et ajoutés à la plateforme « Recompilation » de la bibliothèque. RecompLauncher (leur catalogue) peut être lancé avec Sanctuary.</summary>
public partial class MainWindow
{
    /// <summary>Dossier de mes jeux recompilation : celui des Paramètres, sinon F:\Recompilation, sinon C:\Users\nom\Recompiles.</summary>
    string RecompRoot
    {
        get
        {
            foreach (var c in new[] { cfg.RecompDir, @"F:\Recompilation" })
                if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c.Trim())) return c.Trim();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recompiles");
        }
    }

    static bool RecompNotAGame(string file) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"unins|setup|install|crash|redist|updater|Sanctuary|RecompLauncher", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static string RecompCleanName(string raw) =>
        System.Text.RegularExpressions.Regex.Replace(raw, @"[\s._\-]*(recompiled|recomp)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>RecompLauncher.exe : celui des Paramètres (recomp_launcher_exe), sinon cherché dans le dossier des recompilation.</summary>
    string FindRecompLauncher()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(cfg.RecompLauncherExe) && File.Exists(cfg.RecompLauncherExe.Trim())) return cfg.RecompLauncherExe.Trim();
            foreach (var root in new[] { RecompRoot, @"F:\RecompLauncher", RecompLauncherDir })
            if (Directory.Exists(root))
                { var found = Directory.EnumerateFiles(root, "*RecompLauncher*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault(); if (found != null) return found; }
        }
        catch { }
        return null;
    }

    /// <summary>Lance RecompLauncher (réduit) s'il n'est pas déjà ouvert.</summary>
    internal void StartRecompLauncher(bool force = false)
    {
        try
        {
            if (!force && !cfg.RecompLauncherAuto) return;
            if (Process.GetProcesses().Any(p => p.ProcessName.Contains("RecompLauncher", StringComparison.OrdinalIgnoreCase))) { if (force) SetStatus("RecompLauncher est déjà ouvert."); return; }
            var exe = FindRecompLauncher();
            if (exe == null) { var inst = InstallRecompLauncherAsync(force); return; }
            if (exe == null) { if (force) SetStatus("⚠ RecompLauncher.exe introuvable : mets-le dans le dossier des recompilation, ou indique son chemin dans Paramètres."); return; }
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true, WindowStyle = force ? ProcessWindowStyle.Normal : ProcessWindowStyle.Minimized });
            LogAdd("RecompLauncher lancé : " + exe);
        }
        catch (Exception ex) { LogAdd("RecompLauncher : " + ex.Message); }
    }

    void RecompDir_Changed(object sender, RoutedEventArgs e)
    {
        if (abanLoading || RecompDirBox == null) return;
        cfg.RecompDir = RecompDirBox.Text.Trim(); cfg.Save();
    }

    void RecompAuto_Changed(object sender, RoutedEventArgs e)
    {
        if (abanLoading || RecompLauncherAutoCheck == null) return;
        cfg.RecompLauncherAuto = RecompLauncherAutoCheck.IsChecked == true; cfg.Save();
    }

    void RecompBrowse_Click(object sender, RoutedEventArgs e) { var d = PickFolder(this, "Dossier des jeux recompilation"); if (d != null) RecompDirBox.Text = d; }
    /// <summary>Dossier où Sanctuary installe RecompLauncher : F:\RecompLauncher si le disque F: existe, sinon %APPDATA%\Sanctuary\RecompLauncher.</summary>
    string RecompLauncherDir => Directory.Exists(@"F:\") ? @"F:\RecompLauncher" : Path.Combine(Paths.Data, "RecompLauncher");

    bool recompInstalling;

    /// <summary>Télécharge la dernière version de RecompLauncher (GitHub : SirDiabo/N64RecompLauncher), la décompresse et la lance.</summary>
    internal async Task InstallRecompLauncherAsync(bool launch)
    {
        if (recompInstalling) return;
        recompInstalling = true;
        try
        {
            SetStatus("⬇ RecompLauncher : téléchargement…");
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Sanctuary/1.0");
            var js = System.Text.Json.Nodes.JsonNode.Parse(await http.GetStringAsync("https://api.github.com/repos/SirDiabo/N64RecompLauncher/releases/latest"));
            string url = null; long best = -1;
            foreach (var a in (js?["assets"] as System.Text.Json.Nodes.JsonArray) ?? new System.Text.Json.Nodes.JsonArray())
            {
                var name = a?["name"]?.ToString() ?? ""; var u = a?["browser_download_url"]?.ToString();
                if (u == null || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"linux|mac|osx|arm|deck|appimage", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                long score = System.Text.RegularExpressions.Regex.IsMatch(name, @"win|x64|x86_64", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 2 : 1;
                if (score > best) { best = score; url = u; }
            }
            if (url == null) { SetStatus("⚠ RecompLauncher : aucune archive Windows trouvée dans la dernière version GitHub."); LogAdd("RecompLauncher : pas d'archive .zip Windows dans la release"); return; }
            var tmp = Path.Combine(Path.GetTempPath(), "RecompLauncher_" + Guid.NewGuid().ToString("N") + ".zip");
            using (var r = await http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead))
            {
                r.EnsureSuccessStatusCode();
                using var fs = File.Create(tmp); await r.Content.CopyToAsync(fs);
            }
            var dir = RecompLauncherDir; Directory.CreateDirectory(dir);
            await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(tmp, dir, true));
            try { File.Delete(tmp); } catch { }
            var exe = Directory.EnumerateFiles(dir, "*RecompLauncher*.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null) { SetStatus("⚠ RecompLauncher : archive décompressée dans " + dir + " mais aucun .exe trouvé."); LogAdd("RecompLauncher : aucun .exe dans " + dir); return; }
            cfg.RecompLauncherExe = exe; cfg.Save();
            LogAdd("RecompLauncher installé : " + exe);
            SetStatus("✔ RecompLauncher installé dans " + dir);
            if (launch) StartRecompLauncher(true);
        }
        catch (Exception ex) { LogAdd("RecompLauncher (installation) : " + ex.Message); SetStatus("⚠ RecompLauncher : installation impossible (" + ex.Message + ")"); }
        finally { recompInstalling = false; }
    }

    void RecompInstall_Click(object sender, RoutedEventArgs e) { var t = InstallRecompLauncherAsync(true); }

    void RecompLauncher_Click(object sender, RoutedEventArgs e) => StartRecompLauncher(true);

    async void RecompScan_Click(object sender, RoutedEventArgs e)
    {
        var root = RecompRoot;
        if (!Directory.Exists(root)) { SetStatus($"⚠ Recompilation : dossier introuvable ({root}). Choisis-le dans Paramètres."); return; }
        int n = await RecompScanAsync();
        if (n == 0) SetStatus($"🧩 Recompilation : aucun nouveau jeu dans {root} (un sous-dossier par jeu, avec son .exe).");
    }

    /// <summary>Parcourt le dossier des recompilation : chaque sous-dossier est un jeu, son .exe est détecté et le jeu rangé dans la plateforme « Recompilation ».</summary>
    internal async Task<int> RecompScanAsync()
    {
        int total = 0;
        var roots = RecompRoots();
        LogAdd("Recompilation : dossier(s) parcouru(s) : " + (roots.Count == 0 ? "aucun (dossier introuvable : " + RecompRoot + ")" : string.Join(" ; ", roots)));
        foreach (var r in roots) total += await RecompScanRootAsync(r);
        // jeux déjà dans la bibliothèque dont l'exe est dans un dossier « recomp… » (ex. F:\RecompLauncher\Black) : rangés dans Recompilation
        try
        {
            List<Game> have; lock (lib.Lock) have = lib.Games.Values.Where(g => MetaOverrides.Get(g.Id)?.Target is { Length: > 0 } t && System.Text.RegularExpressions.Regex.IsMatch(t, @"[\\/][^\\/]*recomp[^\\/]*[\\/]", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !RecompNotAGame(t)).ToList();
            int moved = 0;
            await Dispatcher.InvokeAsync(() =>
            {
                var rcol = NewCollection("Recompilation"); if (rcol == null) return;
                var toAdd = have.Where(g => !rcol.Games.Any(x => x.Id == g.Id)).ToList();
                if (toAdd.Count == 0) return;
                foreach (var ac in colStore.Collections.Where(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase))) ac.Games.RemoveAll(x => toAdd.Any(g => g.Id == x.Id));
                BulkAddToCollection(rcol, toAdd); colStore.Save(); BuildColList(); BuildLibPlats(); RefreshLibrary(); moved = toAdd.Count;
            });
            if (moved > 0) { LogAdd($"Recompilation : {moved} jeu(x) déjà présent(s) rangé(s) d'après leur dossier : " + string.Join(", ", have.Select(g => g.Name).Take(8))); total += moved; }
        }
        catch (Exception ex) { LogAdd("Recompilation (rangement) : " + ex.Message); }
        return total;
    }

    /// <summary>Dossiers à parcourir : celui des recompilation, F:\Recompilation (et son dossier « Games »), et le dossier de RecompLauncher.exe.</summary>
    List<string> RecompRoots()
    {
        var res = new List<string>();
        void Add(string p)
        {
            try { if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p.Trim()) && !res.Any(x => x.TrimEnd('\\').Equals(p.Trim().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) res.Add(p.Trim()); } catch { }
        }
        Add(RecompRoot);
        var bases = new List<string> { @"F:\Recompilation" };
        try { var ex = FindRecompLauncher(); if (ex != null) bases.Add(Path.GetDirectoryName(ex)); } catch { }
        foreach (var b in bases)
        {
            if (!Directory.Exists(b)) continue;
            Add(b);
            foreach (var sub in new[] { "Games", "games", "Jeux", "Recomps", "Apps" }) Add(Path.Combine(b, sub));
        }
        return res;
    }

    async Task<int> RecompScanRootAsync(string root)
    {
        int added = 0;
        try
        {
            if (!Directory.Exists(root)) return 0;
            // ancienne plateforme « Recompilation » : renommée « Recompilation »
            await Dispatcher.InvokeAsync(() =>          // accès aux collections : toujours depuis le thread de l'interface
            {
            var olds = colStore.Collections.Where(c => System.Text.RegularExpressions.Regex.IsMatch(c.Name.Trim(), @"^recomp(il[ée]s?)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();          // anciens noms : « Recomp », « Recompilés »
            if (olds.Count > 0)
            {
                var newCol = colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals("Recompilation", StringComparison.OrdinalIgnoreCase));
                if (newCol == null) { olds[0].Name = "Recompilation"; newCol = olds[0]; olds.RemoveAt(0); }
                foreach (var oc in olds) { foreach (var og in oc.Games) if (!newCol.Games.Any(x => x.Id == og.Id)) newCol.Games.Add(og); colStore.Collections.Remove(oc); }
                colStore.Save(); BuildColList(); BuildLibPlats(); RefreshLibrary();
            }
            });
            var known = new List<string>();
            lock (lib.Lock) foreach (var g in lib.Games.Values) { var t = MetaOverrides.Get(g.Id)?.Target; if (!string.IsNullOrEmpty(t)) known.Add(t); }
            var subDirs = Directory.GetDirectories(root).Where(d => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^(games|jeux|recomps|apps|logs?|config|cache|data|runtimes?|resources|temp|tmp|updates?|assets|libs?|plugins?|\.[^\\]*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToArray();
            LogAdd($"Recompilation : {subDirs.Length} sous-dossier(s) et {Directory.GetFiles(root, "*.exe").Length} .exe dans {root}.");
            // des .exe posés directement dans le dossier : chacun est un jeu
            foreach (var f in Directory.EnumerateFiles(root, "*.exe").Where(f => !RecompNotAGame(f)))
            {
                if (known.Any(t => t.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
                var fname = AbanCleanName(RecompCleanName(Path.GetFileNameWithoutExtension(f)) + ".x");
                var okf = await AbanRegisterAsync(fname, f, false, Path.GetFileNameWithoutExtension(f), "Recompilation");
                LogAdd($"Recompilation : {Path.GetFileName(f)} → « {fname} » : " + (okf ? "ajouté" : "non ajouté"));
                if (okf) added++;
            }
            foreach (var d in subDirs)
            {
                if (IsSanctuaryPath(d)) continue;
                var dd = d.TrimEnd('\\') + "\\";
                if (known.Any(t => t.StartsWith(dd, StringComparison.OrdinalIgnoreCase)))
                {
                    // déjà dans la bibliothèque (ajouté avant, ailleurs, ex. Abandonware) : on le range dans « Recompilation »
                    List<Game> have; lock (lib.Lock) have = lib.Games.Values.Where(g => MetaOverrides.Get(g.Id)?.Target is { Length: > 0 } t && t.StartsWith(dd, StringComparison.OrdinalIgnoreCase)).ToList();
                    int moved = 0;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        var rcol = NewCollection("Recompilation"); if (rcol == null) return;
                        var toAdd = have.Where(g => !rcol.Games.Any(x => x.Id == g.Id)).ToList();
                        if (toAdd.Count == 0) return;
                        foreach (var ac in colStore.Collections.Where(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase))) ac.Games.RemoveAll(x => toAdd.Any(g => g.Id == x.Id));
                        BulkAddToCollection(rcol, toAdd); colStore.Save(); BuildColList(); BuildLibPlats(); RefreshLibrary(); moved = toAdd.Count;
                    });
                    LogAdd($"Recompilation : « {Path.GetFileName(d)} » est déjà dans la bibliothèque ({have.Count} jeu(x))" + (moved > 0 ? ", rangé dans « Recompilation »." : "."));
                    added += moved; continue;
                }
                var exe = await Task.Run(() => AbanPickExe(d));
                if (exe == null || RecompNotAGame(exe))          // repli : le plus gros .exe du dossier (hors installateurs / RecompLauncher)
                    exe = await Task.Run(() => { try { return Directory.EnumerateFiles(d, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Where(x => !RecompNotAGame(x)).OrderByDescending(x => new FileInfo(x).Length).FirstOrDefault(); } catch { return null; } });
                if (exe == null || RecompNotAGame(exe)) { LogAdd($"Recompilation : aucun jeu (.exe) dans « {Path.GetFileName(d)} »."); continue; }
                var name = AbanCleanName(RecompCleanName(Path.GetFileName(d)) + ".x");
                var okd = await AbanRegisterAsync(name, exe, false, Path.GetFileName(d), "Recompilation");
                LogAdd($"Recompilation : « {Path.GetFileName(d)} » → {Path.GetFileName(exe)} → « {name} » : " + (okd ? "ajouté" : "non ajouté (déjà présent ou refusé)"));
                if (okd) added++;
            }
            if (added > 0) { LogAdd($"Recompilation : {added} jeu(x) détecté(s) dans {root}."); SetStatus($"🧩 Recompilation : {added} jeu(x) détecté(s) dans {root} et ajouté(s) à la bibliothèque."); }
        }
        catch (Exception ex) { LogAdd("Recompilation (détection) : " + ex.Message); }
        return added;
    }
}
