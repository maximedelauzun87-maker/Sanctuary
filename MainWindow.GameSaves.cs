using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Sauvegarde des jeux PC qui n'ont pas de sauvegarde dans le cloud : Sanctuary lance Ludusavi (gratuit) et lui donne un dossier OneDrive, rangé par jeu.</summary>
public partial class MainWindow
{
    static string GameBackDirFile => Path.Combine(Paths.Data, "sauvegarde_jeux_dossier.txt");
    static string GameBackExeFile => Path.Combine(Paths.Data, "ludusavi_exe.txt");
    static string GameBackOffFile => Path.Combine(Paths.Data, "sauvegarde_jeux_off.txt");
    bool gameBackBusy; StackPanel gameSaveCard;

    static string OneDriveRoot()
    {
        foreach (var v in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
        {
            var p = Environment.GetEnvironmentVariable(v);
            try { if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p; } catch { }
        }
        return "";
    }

    /// <summary>Dossier choisi, sinon « OneDrive\Sanctuary\Sauvegardes de jeux » s'il existe un dossier OneDrive sur ce PC.</summary>
    static string GameBackDir
    {
        get
        {
            try { if (File.Exists(GameBackDirFile)) { var d = File.ReadAllText(GameBackDirFile).Trim(); if (d.Length > 0) return d; } } catch { }
            var od = OneDriveRoot();
            return od.Length > 0 ? Path.Combine(od, "Sanctuary", "Sauvegardes de jeux") : "";
        }
    }

    static string FindLudusavi()
    {
        try { if (File.Exists(GameBackExeFile)) { var p = File.ReadAllText(GameBackExeFile).Trim(); if (File.Exists(p)) return p; } } catch { }
        var cands = new List<string>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        cands.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "ludusavi.exe"));
        cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ludusavi", "ludusavi.exe"));
        cands.Add(Path.Combine(local, "Programs", "Ludusavi", "ludusavi.exe"));
        cands.Add(Path.Combine(home, "scoop", "apps", "ludusavi", "current", "ludusavi.exe"));
        try
        {
            var pk = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pk)) foreach (var d in Directory.GetDirectories(pk, "mtkennerly.Ludusavi*")) cands.Add(Path.Combine(d, "ludusavi.exe"));
        }
        catch { }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) { try { if (dir.Trim().Length > 0) cands.Add(Path.Combine(dir.Trim(), "ludusavi.exe")); } catch { } }
        foreach (var c in cands) { try { if (File.Exists(c)) return c; } catch { } }
        return "";
    }

    string RunGameBackup(bool say)
    {
        if (gameBackBusy) return "Une sauvegarde de jeux est déjà en cours.";
        gameBackBusy = true; string msg = null; string detail = null;
        try
        {
            var dest = GameBackDir;
            if (dest.Length == 0) { msg = "Choisis d'abord le dossier de sauvegarde (aucun dossier OneDrive trouvé sur ce PC)."; return msg; }
            Directory.CreateDirectory(dest);
            int shots = BackupScreenshots(dest);
            string emuMsg = ""; try { var em = RunEmuBackup(false); if (em != null && em.StartsWith("💾")) emuMsg = " · sauvegardes des émulateurs et de Recompilation copiées"; } catch { }
            string shotMsg = (shots > 0 ? " · " + shots + " capture(s) d'écran copiée(s)" : "") + emuMsg;
            var exe = FindLudusavi();
            if (exe.Length == 0) { msg = "Captures d'écran sauvegardées" + (shots > 0 ? " (" + shots + " nouvelle(s))" : " (rien de nouveau)") + ". Ludusavi est introuvable : installe-le (bouton « Installer Ludusavi ») ou choisis son ludusavi.exe pour sauvegarder aussi les jeux."; return msg; }
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "backup", "--force", "--path", dest }) psi.ArgumentList.Add(a);
            using var pr = Process.Start(psi);
            var outTask = pr.StandardOutput.ReadToEndAsync(); var errTask = pr.StandardError.ReadToEndAsync();
            if (!pr.WaitForExit(40 * 60 * 1000)) { try { pr.Kill(true); } catch { } msg = "La sauvegarde des jeux a pris plus de 40 minutes : arrêtée."; return msg; }
            var txt = (outTask.Result + "\n" + errTask.Result).Trim();
            detail = string.Join(" | ", txt.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(6));
            msg = pr.ExitCode == 0 ? "💾 Sauvegarde des jeux PC terminée → " + dest + shotMsg : "Ludusavi a signalé un problème (code " + pr.ExitCode + ") : voir le Journal.";
            return msg;
        }
        catch (Exception ex) { msg = "Sauvegarde des jeux impossible : " + ex.Message; return msg; }
        finally
        {
            gameBackBusy = false; var m = msg; var d = detail;
            try { Dispatcher.BeginInvoke(new Action(() => { LogAdd(m); if (!string.IsNullOrEmpty(d)) LogAdd("Ludusavi : " + d); if (say) SetStatus(m); })); } catch { }
        }
    }

    /// <summary>Copie les captures d'écran dans « Captures d'écran\&lt;Jeu&gt;\ » : celles de Sanctuary, de la barre de jeu Windows (Vidéos\Captures) et de Steam. Rien n'est jamais supprimé ni écrasé.</summary>
    int BackupScreenshots(string dest)
    {
        var root = Path.Combine(dest, "Captures d'écran"); int copied = 0;
        string Safe(string n) { var t = new string((n ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.'); return t.Length == 0 ? "Autres" : t; }
        void CopyShot(string file, string game)
        {
            try
            {
                var fi = new FileInfo(file); var to = Path.Combine(root, Safe(game), fi.Name); var ti = new FileInfo(to);
                if (ti.Exists && ti.Length == fi.Length) return;
                Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(file, to, true); copied++;
            }
            catch { }
        }
        try
        {
            var d = Path.Combine(Paths.Data, "Captures");
            if (Directory.Exists(d))
                foreach (var f in Directory.EnumerateFiles(d, "*.png"))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(f), @"^(.*)_\d{8}_\d{6}$");
                    CopyShot(f, m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Autres");
                }
        }
        catch { }
        try
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");
            if (Directory.Exists(d))
                foreach (var f in Directory.EnumerateFiles(d, "*.png"))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(f), @"^(.*?)\s+\d{4}_\d{2}_\d{2}_\d{2}_\d{2}_\d{2}");
                    CopyShot(f, m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Autres");
                }
        }
        catch { }
        try
        {
            var ud = Path.Combine(SteamLocal.SteamPath(), "userdata");
            if (Directory.Exists(ud))
            {
                Dictionary<int, string> names; lock (lib.Lock) names = lib.Games.Values.Where(g => g.SteamApp > 0).GroupBy(g => g.SteamApp).ToDictionary(x => x.Key, x => x.First().Name);
                foreach (var user in Directory.GetDirectories(ud))
                {
                    var rem = Path.Combine(user, "760", "remote");
                    if (!Directory.Exists(rem)) continue;
                    foreach (var app in Directory.GetDirectories(rem))
                    {
                        var sh = Path.Combine(app, "screenshots");
                        if (!Directory.Exists(sh)) continue;
                        int.TryParse(Path.GetFileName(app), out var appId);
                        var gameName = names.TryGetValue(appId, out var nm) ? nm : "Steam " + Path.GetFileName(app);
                        foreach (var f in Directory.EnumerateFiles(sh).Where(x => x.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".png", StringComparison.OrdinalIgnoreCase))) CopyShot(f, gameName);
                    }
                }
            }
        }
        catch { }
        return copied;
    }

    /// <summary>Au démarrage : une sauvegarde automatique par jour, en arrière-plan, si le dossier et Ludusavi sont prêts.</summary>
    void GameSaveAutoStart()
    {
        try
        {
            if (File.Exists(GameBackOffFile) || GameBackDir.Length == 0) return;
            _ = Task.Run(async () =>
            {
                await Task.Delay(120000);          // laisse d'abord Sanctuary finir de démarrer
                if (!StartupDue("jeuxsave", 24) || AnyEmulatorRunning()) return;
                RunGameBackup(false);
            });
        }
        catch { }
    }

    void EnsureGameSaveCard()
    {
        try
        {
            if (gameSaveCard != null || BackupPanel == null) return;
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(new TextBlock { Text = "Sauvegarde des jeux PC et des captures d'écran (OneDrive)", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 4) });
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }; try { hint.Style = (Style)FindResource("Hint"); } catch { }
            hint.Text = "Sanctuary lance Ludusavi (gratuit, open source) qui trouve les sauvegardes de tous tes jeux PC (avec ou sans cloud) et les copie dans un dossier OneDrive, un sous-dossier par jeu. Tes captures d'écran (celles de Sanctuary, de la barre de jeu Windows et de Steam) sont copiées dans « Captures d'écran », rangées par jeu, sans jamais rien supprimer. Garde dans Ludusavi (écran « Autre ») l'exclusion des jeux compatibles cloud DÉSACTIVÉE : c'est son réglage par défaut.";
            box.Children.Add(hint);
            var exeTxt = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            var dirTxt = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
            void Paint()
            {
                var e = FindLudusavi(); exeTxt.Text = e.Length > 0 ? "Ludusavi : trouvé (" + e + ")" : "Ludusavi : pas trouvé sur ce PC";
                var d = GameBackDir; dirTxt.Text = d.Length > 0 ? "Dossier de sauvegarde : " + d : "Dossier de sauvegarde : aucun dossier OneDrive trouvé, choisis-en un";
            }
            Paint(); box.Children.Add(exeTxt); box.Children.Add(dirTxt);
            var auto = new CheckBox { Content = "Sauvegarder automatiquement une fois par jour (en arrière-plan, 2 minutes après le démarrage)", IsChecked = !File.Exists(GameBackOffFile), Margin = new Thickness(0, 0, 0, 8) };
            auto.Click += (_, _) => { try { if (auto.IsChecked == true) File.Delete(GameBackOffFile); else File.WriteAllText(GameBackOffFile, "1"); } catch { } };
            box.Children.Add(auto);
            var row = new WrapPanel();
            Button B(string text) => new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
            var bInstall = B("Installer Ludusavi");
            bInstall.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/k winget install -e --id mtkennerly.ludusavi") { UseShellExecute = true }); SetStatus("Installation de Ludusavi : suis la fenêtre qui s'est ouverte, puis reviens ici."); }
                catch (Exception ex) { SetStatus("Installation impossible : " + ex.Message + " — télécharge Ludusavi sur github.com/mtkennerly/ludusavi"); }
            };
            var bExe = B("J'ai déjà Ludusavi : choisir ludusavi.exe…");
            bExe.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "ludusavi.exe", Filter = "ludusavi.exe|ludusavi.exe|Programmes|*.exe" };
                if (dlg.ShowDialog(this) == true) { try { File.WriteAllText(GameBackExeFile, dlg.FileName); Paint(); } catch { } }
            };
            var bDir = B("Choisir le dossier…");
            bDir.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier OneDrive où ranger les sauvegardes de jeux" };
                if (dlg.ShowDialog(this) == true) { try { File.WriteAllText(GameBackDirFile, dlg.FolderName); Paint(); } catch { } }
            };
            var bRun = B("Sauvegarder maintenant");
            bRun.Click += async (_, _) => { bRun.IsEnabled = false; SetStatus("Sauvegarde des jeux PC…"); try { var r = await Task.Run(() => RunGameBackup(true)); SetStatus(r); } finally { bRun.IsEnabled = true; } };
            var bOpen = B("Ouvrir Ludusavi");
            bOpen.Click += (_, _) => { try { var e = FindLudusavi(); if (e.Length > 0) Process.Start(new ProcessStartInfo(e) { UseShellExecute = true }); else SetStatus("Ludusavi est introuvable."); } catch { } };
            var bFolder = B("Ouvrir le dossier");
            bFolder.Click += (_, _) => { try { var d = GameBackDir; if (d.Length > 0 && Directory.Exists(d)) Process.Start(new ProcessStartInfo(d) { UseShellExecute = true }); else SetStatus("Le dossier n'existe pas encore : fais une première sauvegarde."); } catch { } };
            foreach (var b in new[] { bInstall, bExe, bDir, bRun, bOpen, bFolder }) row.Children.Add(b);
            box.Children.Add(row);
            gameSaveCard = box; BackupPanel.Children.Add(box);
        }
        catch { }
    }
}
