using System.Windows;
using System.Diagnostics;
using System.IO;

namespace RAWGame;

/// <summary>Jeux « recompilés » : portages PC faits par des fans, rangés dans F:\Recompilés (un sous-dossier par jeu, avec son .exe).
/// Ils sont détectés au démarrage et ajoutés à la plateforme « Recompilés » de la bibliothèque. RecompLauncher (leur catalogue) peut être lancé avec Sanctuary.</summary>
public partial class MainWindow
{
    /// <summary>Dossier de mes jeux recompilés : celui des Paramètres, sinon F:\Recompilés, sinon C:\Users\nom\Recompiles.</summary>
    string RecompRoot
    {
        get
        {
            foreach (var c in new[] { cfg.RecompDir, @"F:\Recompilés", @"F:\Recompiles" })
                if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c.Trim())) return c.Trim();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recompiles");
        }
    }

    static bool RecompNotAGame(string file) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"unins|setup|install|crash|redist|updater|Sanctuary|RecompLauncher", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static string RecompCleanName(string raw) =>
        System.Text.RegularExpressions.Regex.Replace(raw, @"[\s._\-]*(recompiled|recomp)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>RecompLauncher.exe : celui des Paramètres (recomp_launcher_exe), sinon cherché dans le dossier des recompilés.</summary>
    string FindRecompLauncher()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(cfg.RecompLauncherExe) && File.Exists(cfg.RecompLauncherExe.Trim())) return cfg.RecompLauncherExe.Trim();
            var root = RecompRoot;
            if (Directory.Exists(root))
                return Directory.EnumerateFiles(root, "RecompLauncher*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault();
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
            if (Process.GetProcessesByName("RecompLauncher").Length > 0) { if (force) SetStatus("RecompLauncher est déjà ouvert."); return; }
            var exe = FindRecompLauncher();
            if (exe == null) { if (force) SetStatus("⚠ RecompLauncher.exe introuvable : mets-le dans le dossier des recompilés, ou indique son chemin dans Paramètres."); return; }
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

    void RecompBrowse_Click(object sender, RoutedEventArgs e) { var d = PickFolder(this, "Dossier des jeux recompilés"); if (d != null) RecompDirBox.Text = d; }
    void RecompLauncher_Click(object sender, RoutedEventArgs e) => StartRecompLauncher(true);

    async void RecompScan_Click(object sender, RoutedEventArgs e)
    {
        var root = RecompRoot;
        if (!Directory.Exists(root)) { SetStatus($"⚠ Recompilés : dossier introuvable ({root}). Choisis-le dans Paramètres."); return; }
        int n = await RecompScanAsync();
        if (n == 0) SetStatus($"🧩 Recompilés : aucun nouveau jeu dans {root} (un sous-dossier par jeu, avec son .exe).");
    }

    /// <summary>Parcourt le dossier des recompilés : chaque sous-dossier est un jeu, son .exe est détecté et le jeu rangé dans la plateforme « Recompilés ».</summary>
    internal async Task<int> RecompScanAsync()
    {
        int added = 0;
        try
        {
            var root = RecompRoot;
            if (!Directory.Exists(root)) return 0;
            var known = new List<string>();
            lock (lib.Lock) foreach (var g in lib.Games.Values) { var t = MetaOverrides.Get(g.Id)?.Target; if (!string.IsNullOrEmpty(t)) known.Add(t); }
            var subDirs = Directory.GetDirectories(root);
            LogAdd($"Recompilés : {subDirs.Length} sous-dossier(s) et {Directory.GetFiles(root, "*.exe").Length} .exe dans {root}.");
            // des .exe posés directement dans le dossier : chacun est un jeu
            foreach (var f in Directory.EnumerateFiles(root, "*.exe").Where(f => !RecompNotAGame(f)))
            {
                if (known.Any(t => t.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
                var fname = AbanCleanName(RecompCleanName(Path.GetFileNameWithoutExtension(f)) + ".x");
                var okf = await AbanRegisterAsync(fname, f, false, Path.GetFileNameWithoutExtension(f), "Recompilés");
                LogAdd($"Recompilés : {Path.GetFileName(f)} → « {fname} » : " + (okf ? "ajouté" : "non ajouté"));
                if (okf) added++;
            }
            foreach (var d in subDirs)
            {
                if (IsSanctuaryPath(d)) continue;
                var dd = d.TrimEnd('\\') + "\\";
                if (known.Any(t => t.StartsWith(dd, StringComparison.OrdinalIgnoreCase)))
                {
                    // déjà dans la bibliothèque (ajouté avant, ailleurs, ex. Abandonware) : on le range dans « Recompilés »
                    List<Game> have; lock (lib.Lock) have = lib.Games.Values.Where(g => MetaOverrides.Get(g.Id)?.Target is { Length: > 0 } t && t.StartsWith(dd, StringComparison.OrdinalIgnoreCase)).ToList();
                    int moved = 0;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        var rcol = NewCollection("Recompilés"); if (rcol == null) return;
                        var toAdd = have.Where(g => !rcol.Games.Any(x => x.Id == g.Id)).ToList();
                        if (toAdd.Count == 0) return;
                        foreach (var ac in colStore.Collections.Where(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase))) ac.Games.RemoveAll(x => toAdd.Any(g => g.Id == x.Id));
                        BulkAddToCollection(rcol, toAdd); colStore.Save(); BuildColList(); BuildLibPlats(); RefreshLibrary(); moved = toAdd.Count;
                    });
                    LogAdd($"Recompilés : « {Path.GetFileName(d)} » est déjà dans la bibliothèque ({have.Count} jeu(x))" + (moved > 0 ? ", rangé dans « Recompilés »." : "."));
                    added += moved; continue;
                }
                var exe = await Task.Run(() => AbanPickExe(d));
                if (exe == null || RecompNotAGame(exe)) { LogAdd($"Recompilés : aucun jeu (.exe) dans « {Path.GetFileName(d)} »."); continue; }
                var name = AbanCleanName(RecompCleanName(Path.GetFileName(d)) + ".x");
                var okd = await AbanRegisterAsync(name, exe, false, Path.GetFileName(d), "Recompilés");
                LogAdd($"Recompilés : « {Path.GetFileName(d)} » → {Path.GetFileName(exe)} → « {name} » : " + (okd ? "ajouté" : "non ajouté (déjà présent ou refusé)"));
                if (okd) added++;
            }
            if (added > 0) { LogAdd($"Recompilés : {added} jeu(x) détecté(s) dans {root}."); SetStatus($"🧩 Recompilés : {added} jeu(x) détecté(s) dans {root} et ajouté(s) à la bibliothèque."); }
        }
        catch (Exception ex) { LogAdd("Recompilés (détection) : " + ex.Message); }
        return added;
    }
}
