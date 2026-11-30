using System.IO;
using System.IO.Compression;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace RAWGame;

/// <summary>Abandonware : le jeu téléchargé dans la section est décompressé, ajouté à la bibliothèque (collection « Abandonware ») et se lance par son bouton Jouer ; les jeux DOS passent par DOSBox.</summary>
public partial class MainWindow
{
    /// <summary>Dossier des jeux abandonware choisi dans Paramètres > Launchers (vide tant que tu n'en as pas choisi).</summary>
    string AbanDir => (cfg.AbanGames ?? "").Trim();

    /// <summary>Le dossier des jeux ; s'il n'est pas encore choisi, on te le demande (une seule fois) et il est enregistré dans les paramètres.</summary>
    string AbanDirAsk()
    {
        if (AbanDir.Length > 0) return AbanDir;
        string d = null;
        Dispatcher.Invoke(() => { d = PickFolder(this, "Dossier où ranger mes jeux abandonware (les jeux avec leur .exe)"); if (!string.IsNullOrWhiteSpace(d)) { cfg.AbanGames = d; cfg.Save(); try { AbanGamesBox.Text = d; } catch { } } });
        return string.IsNullOrWhiteSpace(d) ? null : d;
    }

    /// <summary>Les archives téléchargées vont dans le dossier Téléchargements de Windows ; les jeux décompressés vont dans le dossier choisi dans les paramètres.</summary>
    string AbanDownloads
    {
        get
        {
            try { if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0) { var d = System.Runtime.InteropServices.Marshal.PtrToStringUni(p); System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p); if (!string.IsNullOrEmpty(d)) return d; } } catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");          // le vrai dossier Téléchargements de Windows (même déplacé)
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    void AbanDownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            // Free Download Manager installé : c'est lui qui télécharge (le dossier surveillé ci-dessous récupère ensuite le jeu)
            var fdm = FindFdm();
            if (fdm != null && !string.IsNullOrEmpty(e.DownloadOperation?.Uri))
            {
                e.Cancel = true;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fdm, "\"" + e.DownloadOperation.Uri + "\"") { UseShellExecute = true });
                StartAbanWatch();
                SetStatus($"⬇ Envoyé à Free Download Manager — dans FDM, garde le dossier de téléchargement de Windows ({AbanDownloads}) : le jeu arrive alors tout seul dans Sanctuary.");
                return;
            }
            var name = Path.GetFileName(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(name)) name = "jeu.zip";
            var dir = AbanDownloads; Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            e.ResultFilePath = path; e.Handled = true;          // pas de boîte « Enregistrer sous » : tout va dans le dossier Abandonware de Sanctuary
            SetStatus($"⬇ Téléchargement de « {name} » dans {AbanDownloads}…");
            var op = e.DownloadOperation;
            abanPaused = false; abanPauseBtn.Content = "⏸  Pause";
            abanPause = () => { try { op.Pause(); } catch { } }; abanResume = () => { try { op.Resume(); } catch { } };
            abanStop = () => { try { op.Cancel(); } catch { } ShowAbanBar($"⏹  Téléchargement arrêté : {name}", 0, false); };
            ShowAbanBar($"⬇  {name}", 0, true);
            op.BytesReceivedChanged += (_, _) =>
            {
                long tot = (long)(op.TotalBytesToReceive ?? 0), got = (long)op.BytesReceived;
                double pc = tot > 0 ? got * 100.0 / tot : 0;
                ShowAbanBar($"⬇  {name}  —  {got / 1048576.0:0.0}" + (tot > 0 ? $" / {tot / 1048576.0:0.0} Mo  ({pc:0} %)" : " Mo"), pc, tot <= 0);
            };
            op.StateChanged += (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed) { ShowAbanBar($"✔  {name} téléchargé — installation dans la bibliothèque…", 100, false); _ = AbanFinishAsync(path).ContinueWith(_ => Dispatcher.InvokeAsync(async () => { await Task.Delay(3000); if (abanBarBox != null) abanBarBox.Visibility = Visibility.Collapsed; })); }
                else if (op.State == CoreWebView2DownloadState.Interrupted) { ShowAbanBar($"✖  Téléchargement interrompu : {name}", 0, false); SetStatus($"✖ Téléchargement interrompu : {name}"); }
            };
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
    }

    static string FindFdm()
    {
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") };
        foreach (var r in roots)
            foreach (var p in new[] { Path.Combine(r, "Softdeluxe", "Free Download Manager", "fdm.exe"), Path.Combine(r, "Free Download Manager", "fdm.exe"), Path.Combine(r, "FreeDownloadManager.ORG", "Free Download Manager", "fdm.exe") })
                if (File.Exists(p)) return p;
        return null;
    }

    FileSystemWatcher abanWatch; readonly HashSet<string> abanSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Surveille le dossier des téléchargements : tout jeu terminé (par FDM ou à la main) est décompressé et ajouté à la bibliothèque.</summary>
    void StartAbanWatch()
    {
        try
        {
            if (abanWatch != null) return;
            var dir = AbanDownloads; Directory.CreateDirectory(dir);
            abanWatch = new FileSystemWatcher(dir) { EnableRaisingEvents = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            async void Handle(string f)
            {
                try
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is not (".zip" or ".exe" or ".com" or ".bat" or ".7z" or ".rar")) return;          // les fichiers en cours (.fdmdownload…) sont ignorés
                    lock (abanSeen) { if (!abanSeen.Add(f)) return; }
                    for (int i = 0; i < 60; i++)          // attend que le fichier soit complètement écrit
                    {
                        await Task.Delay(2000);
                        try { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None); break; } catch (IOException) { }
                    }
                    await Dispatcher.InvokeAsync(() => AbanFinishAsync(f)).Task.Unwrap();
                }
                catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
            }
            abanWatch.Created += (_, e) => Handle(e.FullPath);
            abanWatch.Renamed += (_, e) => Handle(e.FullPath);
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
    }

    void ShowAbanBar(string text, double pc, bool indeterminate)
    {
        if (abanBarBox == null) return;
        abanBarBox.Visibility = Visibility.Visible; abanBarText.Text = text;
        abanBar.IsIndeterminate = indeterminate; if (!indeterminate) abanBar.Value = pc;
    }

    static string AbanCleanName(string file)
    {
        var n = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Replace('.', ' ');
        n = System.Text.RegularExpressions.Regex.Replace(n, @"[\(\[].*?[\)\]]|\bv?\d+\s\d+\b|\b(dos|win|windows|english|fr|eng|abandonware|download|setup|portable)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        n = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
        return n.Length == 0 ? Path.GetFileNameWithoutExtension(file) : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(n.ToLowerInvariant());
    }

    async Task AbanFinishAsync(string file)
    {
        try
        {
            var name = AbanCleanName(file);
            var root0 = AbanDirAsk();
            if (root0 == null) { SetStatus("⚠ Choisis d'abord le dossier de tes jeux abandonware (Paramètres > Launchers > Abandonware)."); return; }
            var dest = Path.Combine(root0, string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));
            Directory.CreateDirectory(dest);
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!cfg.AbanExtract && ext == ".zip") { SetStatus($"✔ « {name} » téléchargé dans {Path.GetDirectoryName(file)} (décompression automatique désactivée dans les paramètres)."); return; }
            if (ext == ".zip") { await Task.Run(() => ZipFile.ExtractToDirectory(file, dest, true)); if (cfg.AbanDelZip) { try { File.Delete(file); } catch { } } }
            else if (ext is ".exe" or ".com" or ".bat") File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
            else
            {
                SetStatus($"⚠ Format « {ext} » non géré : extrais l'archive toi-même dans le dossier qui vient de s'ouvrir, puis choisis l'exécutable dans « Éditer les métadonnées ».");
                OpenUrl(dest); return;
            }
            var exe = AbanPickExe(dest);
            if (exe == null) { SetStatus($"⚠ Aucun exécutable trouvé dans « {name} » : le dossier s'ouvre."); OpenUrl(dest); return; }

            if (!cfg.AbanAddLib) { SetStatus($"✔ « {name} » décompressé dans {dest} (ajout à la bibliothèque désactivé dans les paramètres)."); return; }
            await AbanRegisterAsync(name, exe, true, Path.GetFileNameWithoutExtension(file));
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); SetStatus("✖ Abandonware : " + ex.Message); }
    }

    /// <summary>Crée (ou retrouve) la fiche du jeu, mémorise son exécutable et le range dans la collection Abandonware ; false si le jeu y était déjà.</summary>
    async Task<bool> AbanRegisterAsync(string name, string exe, bool say, string raw = null, string coll = "Abandonware")
    {
        if (IsSanctuaryPath(exe) || name.Trim().Equals("Sanctuary", StringComparison.OrdinalIgnoreCase)) return false;
        // fiche du jeu : IGDB si on le retrouve, sinon une fiche locale
            Game g = null;
            try { g = await AbanMatchAsync(name, raw, exe); } catch { }
            lock (lib.Lock)
            {
                if (g == null) { var id = LocalId(name); g = new Game { Id = id, Name = name, Slug = "loc-" + Math.Abs(id) }; }
                if (!lib.Games.TryGetValue(g.Id.ToString(), out var have)) { lib.Games[g.Id.ToString()] = g; } else g = have;
                if (g.Platforms == null) g.Platforms = new();
                if (!g.Platforms.Contains("PC")) g.Platforms.Add("PC");
                g.Status = string.IsNullOrEmpty(g.Status) || g.Status == "toplay" ? "owned" : g.Status;
                if (g.Added <= 0) g.Added = Fr.Now;
            }
            lib.Save();
            var me = MetaOverrides.Get(g.Id) ?? new MetaEdit();
            me.Target = exe; MetaOverrides.Set(g.Id, me);
            await Dispatcher.InvokeAsync(() =>
            {
                var col = NewCollection(coll); if (col != null) BulkAddToCollection(col, new[] { g });
                ApplyLaunch(g); BuildColList(); BuildLibPlats(); RefreshLibrary();
                bool dos = IsDosProgram(exe);
                if (say) SetStatus(dos && FindDosBox() == null
                    ? $"✔ « {g.Name} » ajouté, mais c'est un jeu DOS : installe DOSBox (dosbox.com) pour pouvoir le lancer."
                    : $"✔ « {g.Name} » est dans ta bibliothèque (collection Abandonware) : prêt à jouer.");
            });
        return true;
    }

    /// <summary>Retrouve le bon jeu sur IGDB. Les indices viennent du fichier .exe lui-même (nom du produit et description dans ses propriétés, nom du fichier)
    /// et du nom du dossier ; plusieurs requêtes, puis le meilleur score (nom identique, mots communs, année, jeu PC / DOS ancien, numéro de suite cohérent).
    /// Null si rien de convaincant : fiche locale plutôt qu'un mauvais jeu.</summary>
    async Task<Game> AbanMatchAsync(string name, string raw, string exe = null)
    {
        var R = System.Text.RegularExpressions.Regex.Match(raw ?? name ?? "", @"(?<!\d)(19[789]\d|20[01]\d)(?!\d)");
        int? year = R.Success ? int.Parse(R.Value) : null;
        string Clean(string t) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(t ?? "", @"\b(19[789]\d|20[01]\d)\b|\bv?\d+(\.\d+)+\b|\b(cd|dvd)\s?\d*\b|[®™©]", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase), @"\s+", " ").Trim();
        var baseName = Clean(name); if (baseName.Length == 0) baseName = name;
        // indices propres à l'exécutable
        var exeNames = new List<string>();
        try
        {
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var generic = new System.Text.RegularExpressions.Regex(@"^$|microsoft|windows|dosbox|setup|install|launcher|loader|^(game|start|run|play|main|launch|go|app|client|win|dos)$|unknown", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                foreach (var t in new[] { vi.ProductName, vi.FileDescription, vi.InternalName })
                {
                    var n = Clean((t ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(t) : t);
                    if (n.Length >= 3 && !generic.IsMatch(n) && !exeNames.Contains(n, StringComparer.OrdinalIgnoreCase)) exeNames.Add(n);
                }
                var fn = Clean(Path.GetFileNameWithoutExtension(exe).Replace('_', ' ').Replace('-', ' '));
                if (fn.Length >= 4 && !generic.IsMatch(fn) && !exeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)) exeNames.Add(fn);
            }
        }
        catch { }
        var names = new List<string> { baseName }; names.AddRange(exeNames);
        var queries = new List<string>(names);
        if (!string.Equals(baseName, name, StringComparison.OrdinalIgnoreCase)) queries.Add(name);
        var sub = System.Text.RegularExpressions.Regex.Split(baseName, @"\s[:\-–]\s|:")[0].Trim();
        if (sub.Length > 2 && !string.Equals(sub, baseName, StringComparison.OrdinalIgnoreCase)) queries.Add(sub);
        var seen = new HashSet<int>(); var cands = new List<Game>();
        foreach (var q in queries.Distinct(StringComparer.OrdinalIgnoreCase).Take(5))
        {
            try { var (res, _, _) = await igdb.SearchAsync(q, 1, "", "", ""); foreach (var g in res) if (seen.Add(g.Id)) cands.Add(g); } catch { }
        }
        static HashSet<string> Tok(string t) => System.Text.RegularExpressions.Regex.Matches((t ?? "").ToLowerInvariant(), @"[a-z0-9]+").Select(m => m.Value).Where(w => w != "the" && w != "of" && w != "a").ToHashSet();
        double NameScore(Game g, string nm)
        {
            var qt = Tok(nm); var ct = Tok(g.Name); double sc;
            if (NormName(g.Name) == NormName(nm)) return 100;
            int inter = qt.Intersect(ct).Count(), uni = qt.Union(ct).Count();
            sc = uni == 0 ? 0 : 70.0 * inter / uni;
            if (qt.Count > 0 && qt.IsSubsetOf(ct)) sc += 12;
            foreach (var w in qt) if (w.All(char.IsDigit) && !ct.Contains(w)) sc -= 25;       // « 2 » demandé mais absent du titre trouvé
            foreach (var w in ct) if (w.All(char.IsDigit) && w.Length <= 4 && !qt.Contains(w)) sc -= 20;       // le titre trouvé est une suite qu'on ne demande pas
            return sc;
        }
        Game best = null; double bestScore = 0; string via = "";
        foreach (var g in cands)
        {
            double sc = 0; string v = "";
            foreach (var nm in names) { var x = NameScore(g, nm); if (nm != baseName) x += 6; if (x > sc) { sc = x; v = nm; } }       // le nom lu dans l'exécutable pèse un peu plus que celui du dossier
            var ry = System.Text.RegularExpressions.Regex.Match(g.Released ?? "", @"(19|20)\d\d");
            if (ry.Success)
            {
                int y = int.Parse(ry.Value);
                if (year.HasValue) sc += y == year ? 25 : Math.Abs(y - year.Value) <= 1 ? 10 : Math.Abs(y - year.Value) > 3 ? -15 : 0;
                else if (y <= 2010) sc += 8;
            }
            if ((g.Platforms ?? new()).Any(p => p != null && System.Text.RegularExpressions.Regex.IsMatch(p, @"PC|DOS|Windows|Mac", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) sc += 8;
            if (!string.IsNullOrEmpty(g.Image)) sc += 5;
            if (sc > bestScore) { bestScore = sc; best = g; via = v; }
        }
        LogAdd($"Abandonware : « {raw ?? name} »" + (exeNames.Count > 0 ? " (exe : " + string.Join(" / ", exeNames) + ")" : "") + $" → {(best != null && bestScore >= 55 ? best.Name + " via « " + via + " »" : "aucune correspondance")} (score {bestScore:0})");
        return best != null && bestScore >= 55 ? best : null;
    }

    static string AbanRematchFile => Path.Combine(Paths.Data, "aban_rematch.json");

    /// <summary>Jeu abandonware ajouté sans fiche IGDB (fiche locale) : on retente une seule fois de retrouver le bon jeu pour lui donner son vrai nom et sa jaquette.</summary>
    async Task AbanRematchAsync(string dir)
    {
        try
        {
            Game g = null;
            lock (lib.Lock) g = lib.Games.Values.FirstOrDefault(x => x.Slug != null && x.Slug.StartsWith("loc-") && (MetaOverrides.Get(x.Id)?.Target ?? "").StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            if (g == null) return;
            var tried = Json.Read<List<int>>(AbanRematchFile) ?? new List<int>();
            if (tried.Contains(g.Id)) return;
            tried.Add(g.Id); Json.Write(AbanRematchFile, tried);
            var m = await AbanMatchAsync(AbanCleanName(Path.GetFileName(dir) + ".x"), Path.GetFileName(dir), MetaOverrides.Get(g.Id)?.Target);
            if (m == null) return;
            lock (lib.Lock)
            {
                g.Name = m.Name; if (!string.IsNullOrEmpty(m.Image)) g.Image = m.Image;
                if (!string.IsNullOrEmpty(m.Released)) g.Released = m.Released;
                if (m.Genres?.Count > 0) g.Genres = m.Genres; if (m.Rating.HasValue) g.Rating = m.Rating;
                g.CoverChecked = false;
            }
            lib.Save();
            await Dispatcher.InvokeAsync(() => { BuildColList(); RefreshLibrary(); });
        }
        catch (Exception ex) { LogAdd("Abandonware (réidentification) : " + ex.Message); }
    }

    /// <summary>Vrai pour Sanctuary lui-même (son dossier, son exécutable ou un dossier nommé Sanctuary) : jamais un jeu abandonware.</summary>
    static bool IsSanctuaryPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var p = path.Trim().Trim('"');
            if (System.Text.RegularExpressions.Regex.IsMatch(p, @"sanctuary", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            var me = AppContext.BaseDirectory.TrimEnd('\\');
            return p.StartsWith(me + "\\", StringComparison.OrdinalIgnoreCase) || p.Equals(me, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Retire de la collection Abandonware et de la bibliothèque les « jeux » qui sont en fait Sanctuary.</summary>
    void AbanPurgeSanctuary()
    {
        try
        {
            var bad = new List<Game>();
            lock (lib.Lock) foreach (var g in lib.Games.Values) { var t = MetaOverrides.Get(g.Id)?.Target; if (!string.IsNullOrEmpty(t) && IsSanctuaryPath(t) && g.Slug != null && g.Slug.StartsWith("loc-")) bad.Add(g); }
            bool changed = false;
            foreach (var c in colStore.Collections.Where(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase)))
                foreach (var g in c.Games.Where(x => x.Name.Trim().Equals("Sanctuary", StringComparison.OrdinalIgnoreCase) || bad.Any(b => b.Id == x.Id)).ToList()) { c.Games.Remove(g); changed = true; }
            if (bad.Count > 0) { lock (lib.Lock) foreach (var g in bad) { lib.Games.Remove(g.Id.ToString()); if (!lib.Tombstones.Contains(g.Id)) lib.Tombstones.Add(g.Id); } lib.Save(); changed = true; }
            if (changed) { colStore.Updated = Fr.Now; colStore.Save(); Dispatcher.Invoke(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); }); }
        }
        catch (Exception ex) { LogAdd("Abandonware : " + ex.Message); }
    }

    /// <summary>Parcourt le dossier des jeux abandonware : chaque sous-dossier est un jeu, son exécutable est détecté et le jeu ajouté à la bibliothèque s'il n'y est pas déjà.</summary>
    internal async Task<int> AbanScanAsync(bool auto)
    {
        int added = 0;
        try
        {
            var root = AbanDir;
            if (root.Length == 0) { if (!auto) SetStatus("⚠ Choisis d'abord le dossier de tes jeux abandonware (Paramètres > Launchers > Abandonware)."); return 0; }
            var jeux = Path.Combine(root, "jeux");
            AbanPurgeSanctuary();
            var dirs = new List<string>();
            if (Directory.Exists(jeux)) dirs.AddRange(Directory.GetDirectories(jeux));
            if (Directory.Exists(root)) dirs.AddRange(Directory.GetDirectories(root).Where(d => !new[] { "jeux", "telechargements", "dosbox" }.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)));
            var known = new List<string>();
            lock (lib.Lock) foreach (var g in lib.Games.Values) { var t = MetaOverrides.Get(g.Id)?.Target; if (!string.IsNullOrEmpty(t)) known.Add(t); }
            foreach (var d in dirs.Distinct())
            {
                if (IsSanctuaryPath(d) || Directory.EnumerateFiles(d, "Sanctuary*.exe", SearchOption.TopDirectoryOnly).Any()) continue;          // pas Sanctuary lui-même
                if (known.Any(t => t.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) { await AbanRematchAsync(d); continue; }
                var exe = await Task.Run(() => AbanPickExe(d));
                if (exe == null) continue;
                if (await AbanRegisterAsync(AbanCleanName(Path.GetFileName(d) + ".x"), exe, false, Path.GetFileName(d))) added++;
            }
            // les .exe posés directement dans le dossier (sans sous-dossier) sont aussi des jeux
            if (Directory.Exists(root))
                foreach (var f in Directory.EnumerateFiles(root).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".com", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
                {
                    if (IsSanctuaryPath(f) || known.Any(t => t.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
                    if (await AbanRegisterAsync(AbanCleanName(Path.GetFileName(f)), f, false)) added++;
                }
            if (!auto || added > 0) SetStatus(added > 0 ? $"🕹 Abandonware : {added} jeu(x) détecté(s) dans {root} et ajouté(s) à la bibliothèque." : $"🕹 Abandonware : aucun nouveau jeu dans {root}.");
        }
        catch (Exception ex) { LogAdd("Abandonware (détection) : " + ex.Message); if (!auto) SetStatus("✖ Abandonware : " + ex.Message); }
        return added;
    }

    /// <summary>L'exécutable du jeu parmi les fichiers extraits (sans installateurs ni utilitaires).</summary>
    static string AbanPickExe(string dir)
    {
        var bad = new System.Text.RegularExpressions.Regex(@"setup|install|unins|uninst|config|setsound|readme|dosbox|vcredist|dxsetup|redist|crack|patch|update|help", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var all = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".com", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)).ToList();
        var good = all.Where(f => !bad.IsMatch(Path.GetFileName(f))).ToList();
        var pool = good.Count > 0 ? good : all;
        return pool.OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(f => f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault();
    }

    /// <summary>Programme DOS : .com / .bat, ou .exe sans en-tête Windows (PE).</summary>
    static bool IsDosProgram(string path)
    {
        try
        {
            var e = Path.GetExtension(path).ToLowerInvariant();
            if (e is ".com" or ".bat") return true;
            if (e != ".exe") return false;
            using var fs = File.OpenRead(path);
            var h = new byte[64]; if (fs.Read(h, 0, 64) < 64 || h[0] != 'M' || h[1] != 'Z') return false;
            int pe = BitConverter.ToInt32(h, 0x3C);
            if (pe <= 0 || pe > fs.Length - 4) return true;
            fs.Seek(pe, SeekOrigin.Begin); var sig = new byte[4]; fs.Read(sig, 0, 4);
            return !(sig[0] == 'P' && sig[1] == 'E' && sig[2] == 0 && sig[3] == 0);
        }
        catch { return false; }
    }

    string FindDosBox()
    {
        if (!string.IsNullOrWhiteSpace(cfg.DosBoxExe) && File.Exists(cfg.DosBoxExe.Trim())) return cfg.DosBoxExe.Trim();          // choisi dans Paramètres > Launchers > Abandonware
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Paths.Data, Path.Combine(AbanDir, "dosbox") };
        foreach (var r in roots.Where(Directory.Exists))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(r, "DOSBox*", SearchOption.TopDirectoryOnly).Concat(new[] { r }))
                    foreach (var exe in new[] { "DOSBox.exe", "dosbox-x.exe", "dosbox-staging.exe" })
                    { var p = Path.Combine(d, exe); if (File.Exists(p)) return p; }
            }
            catch { }
        }
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            try { var p = Path.Combine(d.Trim(), "dosbox.exe"); if (File.Exists(p)) return p; } catch { }
        return null;
    }

    /// <summary>Option de lancement d'un programme choisi à la main ; les programmes DOS passent par DOSBox.</summary>
    LaunchOption PersoOption(string name, string target)
    {
        var t = target.Trim('"');
        if (!t.Contains("://") && File.Exists(t) && IsDosProgram(t) && FindDosBox() is string dbx)
            return new LaunchOption { Store = "Perso", Name = name, Target = dbx, WorkDir = Path.GetDirectoryName(t), Args = $"\"{t}\" -exit" + (string.IsNullOrWhiteSpace(cfg.DosBoxArgs) ? "" : " " + cfg.DosBoxArgs.Trim()) };
        return new LaunchOption { Store = "Perso", Name = name, Target = target, WorkDir = target.Contains("://") ? null : Path.GetDirectoryName(target) };
    }
}
