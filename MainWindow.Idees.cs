using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Sauvegarde des sauvegardes d'émulateurs (à la fermeture d'un émulateur, ou sur demande), boutiques d'un jeu et bilan de l'année.</summary>
public partial class MainWindow
{
    /// <summary>Télécharge TeknoParrot (version officielle publiée sur GitHub) dans le dossier des émulateurs de Sanctuary. Renvoie null si tout va bien.</summary>
    async Task<string> InstallTeknoParrotAsync()
    {
        const string manual = "TeknoParrot : téléchargement automatique impossible. Télécharge-le sur teknoparrot.com, dézippe-le, puis choisis TeknoParrotUi.exe avec le bouton 📂 de la ligne Arcade.";
        using var http = EmuHttp();
        await Dispatcher.InvokeAsync(() => SetStatus("⬇ Téléchargement de TeknoParrot…"));
        var url = await GitHubAssetAsync(http, "teknogods/TeknoParrotUI", n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && n.Contains("TeknoParrot", StringComparison.OrdinalIgnoreCase));
        if (url == null) return manual;
        var dir = EmuDir("teknoparrot");
        var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_teknoparrot.zip");
        await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
        if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
        Directory.CreateDirectory(dir);
        await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(tmp, dir, true));
        try { File.Delete(tmp); } catch { }
        var exe = Directory.EnumerateFiles(dir, "TeknoParrotUi.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (exe == null) return manual;
        cfg.EmuExes["arcade"] = exe; cfg.Save();
        await Dispatcher.InvokeAsync(() => SetStatus("✔ TeknoParrot installé : lance-le une fois pour y ajouter tes jeux."));
        return null;
    }

    /// <summary>Télécharge MAME (version officielle publiée sur GitHub, archive auto-extractible 7-Zip) et le range dans le dossier des émulateurs. Renvoie null si tout va bien.</summary>
    async Task<string> InstallMameAsync()
    {
        const string manual = "MAME : téléchargement automatique impossible. Télécharge-le sur mamedev.org, extrais-le, puis choisis mame.exe avec le bouton 📂 de la ligne Arcade.";
        using var http = EmuHttp();
        await Dispatcher.InvokeAsync(() => SetStatus("⬇ Téléchargement de MAME…"));
        var url = await GitHubAssetAsync(http, "mamedev/mame", n => n.EndsWith("_64bit.exe", StringComparison.OrdinalIgnoreCase));
        if (url == null) return manual;
        var dir = EmuDir("mame");
        var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_mame.exe");
        await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
        if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
        Directory.CreateDirectory(dir);
        await Dispatcher.InvokeAsync(() => SetStatus("Installation de MAME…"));
        var psi = new ProcessStartInfo(tmp) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-o" + dir); psi.ArgumentList.Add("-y");
        using (var p = Process.Start(psi)) { if (p != null) await Task.Run(() => p.WaitForExit(300000)); }
        try { File.Delete(tmp); } catch { }
        var exe = Directory.EnumerateFiles(dir, "mame.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (exe == null) return manual;
        cfg.EmuExes["mame"] = exe; cfg.Save();
        await Dispatcher.InvokeAsync(() => SetStatus("✔ MAME installé."));
        return null;
    }

    /// <summary>Lance un jeu d'arcade avec MAME : le nom du zip est le nom du jeu, le dossier du zip est le dossier des ROM (les disques .chd se rangent dans un sous-dossier du même nom que le jeu).</summary>
    string LaunchMame(Game g, string mameExe, EmuEntry entry)
    {
        try
        {
            var rom = Path.GetFileNameWithoutExtension(entry.Path);
            var romDir = Path.GetDirectoryName(entry.Path);
            var psi = new ProcessStartInfo(mameExe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(mameExe) };
            psi.ArgumentList.Add(rom); psi.ArgumentList.Add("-rompath"); psi.ArgumentList.Add(romDir); psi.ArgumentList.Add("-skip_gameinfo");
            var proc = Process.Start(psi);
            if (proc == null) return "MAME n'a pas démarré.";
            lastEmuGame = g; lastEmuGameAt = DateTime.Now;
            MarkPlayed(g);
            BringEmulatorToFront(proc);
            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() => { RefocusBigPicture(); if (page == "home") OpenHomePage(); }));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ------------------------------------------------------------ sauvegarde des sauvegardes d'émulateurs
    static string EmuBackDirFile => Path.Combine(Paths.Data, "sauvegarde_emus_dossier.txt");
    static string EmuBackOffFile => Path.Combine(Paths.Data, "sauvegarde_emus_off.txt");
    static string EmuBackDir { get { try { return File.Exists(EmuBackDirFile) ? File.ReadAllText(EmuBackDirFile).Trim() : ""; } catch { return ""; } } }
    bool emuBackWasRunning, emuBackBusy; DateTime emuBackLast = DateTime.MinValue;
    StackPanel emuSaveCard;

    /// <summary>Dossiers de sauvegardes (cartes mémoire, états, saves) des émulateurs trouvés sur ce PC : nom, dossier.</summary>
    List<(string Name, string Dir)> EmuSaveSources()
    {
        var res = new List<(string, string)>();
        void Add(string name, string dir) { try { if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && !res.Any(r => string.Equals(r.Item2, dir, StringComparison.OrdinalIgnoreCase))) res.Add((name, dir)); } catch { } }
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var exes = new List<string>();
        try { exes.AddRange((cfg.EmuExes ?? new()).Values.Where(v => !string.IsNullOrEmpty(v))); } catch { }
        foreach (var exe in exes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string dir = null, fn = (Path.GetFileName(exe) ?? "").ToLowerInvariant();
            try { dir = Path.GetDirectoryName(exe); } catch { }
            if (dir == null) continue;
            if (fn.StartsWith("rpcs3")) { try { foreach (var h in Directory.GetDirectories(Path.Combine(dir, "dev_hdd0", "home"))) Add("RPCS3", Path.Combine(h, "savedata")); } catch { } }
            else if (fn.StartsWith("cemu")) Add("Cemu", Path.Combine(dir, "mlc01", "usr", "save"));
            else if (fn.StartsWith("retroarch")) { Add("RetroArch (saves)", Path.Combine(dir, "saves")); Add("RetroArch (états)", Path.Combine(dir, "states")); }
            else if (fn.StartsWith("duckstation")) { Add("DuckStation (cartes)", Path.Combine(dir, "memcards")); Add("DuckStation (états)", Path.Combine(dir, "savestates")); }
            else if (fn.StartsWith("pcsx2")) { Add("PCSX2 (cartes)", Path.Combine(dir, "memcards")); Add("PCSX2 (états)", Path.Combine(dir, "sstates")); }
            else if (fn.StartsWith("ppsspp")) Add("PPSSPP", Path.Combine(dir, "memstick", "PSP", "SAVEDATA"));
        }
        Add("DuckStation (cartes)", Path.Combine(docs, "DuckStation", "memcards")); Add("DuckStation (états)", Path.Combine(docs, "DuckStation", "savestates"));
        Add("PCSX2 (cartes)", Path.Combine(docs, "PCSX2", "memcards")); Add("PCSX2 (états)", Path.Combine(docs, "PCSX2", "sstates"));
        Add("Dolphin", Path.Combine(app, "Dolphin Emulator", "GC")); Add("Dolphin (Wii)", Path.Combine(app, "Dolphin Emulator", "Wii"));
        Add("PPSSPP", Path.Combine(docs, "PPSSPP", "PSP", "SAVEDATA"));
        return res;
    }

    /// <summary>Appelé par la surveillance des émulateurs : quand le dernier émulateur vient de se fermer, une copie du jour est faite (si un dossier est choisi).</summary>
    void EmuBackupTick()
    {
        bool run = AnyEmulatorRunning();
        bool closed = emuBackWasRunning && !run; emuBackWasRunning = run;
        if (!closed || File.Exists(EmuBackOffFile) || string.IsNullOrEmpty(EmuBackDir) || emuBackBusy) return;
        if (DateTime.Now - emuBackLast < TimeSpan.FromMinutes(10)) return;
        _ = Task.Run(() => RunEmuBackup(false));
    }

    string RunEmuBackup(bool say)
    {
        if (emuBackBusy) return "Une sauvegarde est déjà en cours.";
        emuBackBusy = true; string msg = null;
        try
        {
            var dest = EmuBackDir;
            if (string.IsNullOrEmpty(dest)) { msg = "Choisis d'abord le dossier de sauvegarde."; return msg; }
            var sources = EmuSaveSources();
            if (sources.Count == 0) { msg = "Aucune sauvegarde d'émulateur trouvée sur ce PC."; return msg; }
            string day = Path.Combine(dest, "Sanctuary_saves_emulateurs", DateTime.Now.ToString("yyyy-MM-dd"));
            int files = 0, skipped = 0;
            foreach (var (name, src) in sources)
            {
                string full; try { full = Path.GetFullPath(src); } catch { continue; }
                if (Path.GetFullPath(dest).StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;          // le dossier de copie ne doit pas être dans la source
                string target = Path.Combine(day, new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()));
                IEnumerable<string> list; try { list = Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories).ToList(); } catch { continue; }
                foreach (var f in list)
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        if (fi.Length > 200L * 1024 * 1024) { skipped++; continue; }
                        var to = Path.Combine(target, Path.GetRelativePath(full, f));
                        var ti = new FileInfo(to);
                        if (ti.Exists && ti.Length == fi.Length && ti.LastWriteTimeUtc >= fi.LastWriteTimeUtc) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        File.Copy(f, to, true); files++;
                    }
                    catch { skipped++; }
                }
            }
            try
            {
                var root = Path.Combine(dest, "Sanctuary_saves_emulateurs");
                foreach (var old in Directory.GetDirectories(root).OrderByDescending(d => d).Skip(7)) { try { Directory.Delete(old, true); } catch { } }          // on garde les 7 derniers jours
            }
            catch { }
            emuBackLast = DateTime.Now;
            msg = $"💾 Sauvegardes d'émulateurs : {files} fichier(s) copié(s) vers {day}" + (skipped > 0 ? $" ({skipped} ignoré(s))" : "");
            return msg;
        }
        catch (Exception ex) { msg = "Sauvegarde d'émulateurs impossible : " + ex.Message; return msg; }
        finally { emuBackBusy = false; var m = msg; try { Dispatcher.BeginInvoke(new Action(() => { LogAdd(m); if (say) SetStatus(m); })); } catch { } }
    }

    void EnsureEmuSaveCard()
    {
        try
        {
            if (emuSaveCard != null || BackupPanel == null) return;
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(new TextBlock { Text = "Sauvegardes des émulateurs", Style = (Style)FindResource("SubTitle"), Margin = new Thickness(0, 0, 0, 4) });
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }; try { hint.Style = (Style)FindResource("Hint"); } catch { }
            var src = EmuSaveSources();
            hint.Text = "Copie les sauvegardes de RPCS3, Cemu, RetroArch, DuckStation, PCSX2, Dolphin et PPSSPP dans un dossier (un sous-dossier par jour, les 7 derniers sont gardés), à la fermeture de l'émulateur. Trouvé sur ce PC : " + (src.Count == 0 ? "rien pour l'instant" : string.Join(", ", src.Select(s => s.Name).Distinct())) + ".";
            box.Children.Add(hint);
            var dirTxt = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap, Text = string.IsNullOrEmpty(EmuBackDir) ? "Dossier : pas encore choisi" : "Dossier : " + EmuBackDir };
            box.Children.Add(dirTxt);
            var auto = new CheckBox { Content = "Sauvegarder automatiquement quand je ferme un émulateur", IsChecked = !File.Exists(EmuBackOffFile), Margin = new Thickness(0, 0, 0, 8) };
            auto.Click += (_, _) => { try { if (auto.IsChecked == true) File.Delete(EmuBackOffFile); else File.WriteAllText(EmuBackOffFile, "1"); } catch { } };
            box.Children.Add(auto);
            var row = new WrapPanel();
            var b1 = new Button { Content = "Choisir le dossier…", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
            b1.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier où copier les sauvegardes des émulateurs" };
                if (dlg.ShowDialog(this) == true) { try { File.WriteAllText(EmuBackDirFile, dlg.FolderName); dirTxt.Text = "Dossier : " + dlg.FolderName; } catch { } }
            };
            var b2 = new Button { Content = "Sauvegarder maintenant", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
            b2.Click += async (_, _) => { b2.IsEnabled = false; SetStatus("Sauvegarde des émulateurs…"); try { var r = await Task.Run(() => RunEmuBackup(true)); SetStatus(r); } finally { b2.IsEnabled = true; } };
            row.Children.Add(b1); row.Children.Add(b2); box.Children.Add(row);
            emuSaveCard = box; BackupPanel.Children.Add(box);
        }
        catch { }
    }

    // ------------------------------------------------------------ bilan de l'année
    FrameworkElement BuildYearCard(List<Game> games)
    {
        var box = new StackPanel { Orientation = Orientation.Horizontal };
        box.Children.Add(new TextBlock { Text = "📅  Bilan de l'année", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        var btn = new Button { Content = "Voir mon " + DateTime.Now.Year, Padding = new Thickness(16, 6, 16, 6) };
        btn.Click += (_, _) => ShowYearReview(games);
        box.Children.Add(btn);
        return new Border { CornerRadius = new CornerRadius(12), Background = Res("CardBrush"), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 14, 0, 0), Child = box };
    }

    void ShowYearReview(List<Game> games)
    {
        try
        {
            int yr = DateTime.Now.Year;
            bool InYear(double sec) => sec > 1e9 && DateTimeOffset.FromUnixTimeSeconds((long)sec).LocalDateTime.Year == yr;
            var played = new List<(Game G, double Min)>();
            foreach (var g in games)
            {
                double last = 0;
                try { foreach (var k in AliasIds(g)) if (cfg.LastPlayed != null && cfg.LastPlayed.TryGetValue(k, out var v) && v > last) last = v; } catch { }
                if (last == 0 && cfg.LastPlayed != null) cfg.LastPlayed.TryGetValue(g.Id.ToString(), out last);
                if (InYear(last)) played.Add((g, PlayMinutesTotal(g)));
            }
            var added = games.Where(g => InYear(g.Added)).ToList();
            var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            TextBlock T(string s, double size, bool bold = false, bool muted = false, double top = 0) => new TextBlock { Text = s, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = muted ? Res("MutedBrush") : Res("TextBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            panel.Children.Add(T("📅  Ton " + yr, 24, true));
            panel.Children.Add(T($"{played.Count:N0} jeu(x) lancé(s) cette année", 16, true, false, 14));
            double tot = played.Sum(p => p.Min);
            if (tot >= 1) panel.Children.Add(T("Temps cumulé de ces jeux : " + PlayFmt(tot), 14, false, false, 4));
            int fin = played.Count(p => p.G.Status == "beat" || p.G.Status == "dropped");
            if (fin > 0) panel.Children.Add(T($"{fin} d'entre eux terminé(s) (selon leur statut actuel)", 14, false, false, 4));
            var best = played.Where(p => p.Min >= 1).OrderByDescending(p => p.Min).Take(5).ToList();
            if (best.Count > 0)
            {
                panel.Children.Add(T("Les plus joués", 14, true, false, 14));
                int i = 1; foreach (var p in best) panel.Children.Add(T($"{i++}.  {p.G.Name}  —  {PlayFmt(p.Min)}", 14, false, false, 2));
            }
            panel.Children.Add(T($"{added.Count:N0} jeu(x) ajouté(s) à ta bibliothèque cette année", 14, false, false, 14));
            var gen = played.SelectMany(p => p.G.Genres ?? new()).GroupBy(x => x).OrderByDescending(x => x.Count()).Take(3).Select(x => Fr.Genre(x.Key)).ToList();
            if (gen.Count > 0) panel.Children.Add(T("Genres préférés : " + string.Join(", ", gen), 14, false, false, 4));
            panel.Children.Add(T("Sanctuary ne garde que la date du dernier lancement de chaque jeu et son temps total : un jeu relancé l'an prochain passera dans l'année suivante, et son temps est celui de toute sa vie.", 11, false, true, 16));
            var w = new Window
            {
                Title = "Bilan " + yr, Width = 520, Height = 560, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.FromRgb(18, 20, 28)), Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel }
            };
            w.ShowDialog();
        }
        catch (Exception ex) { SetStatus("Bilan impossible : " + ex.Message); }
    }
}
