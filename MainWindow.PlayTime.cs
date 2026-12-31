using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Temps de jeu (mesuré depuis les lancements faits par Sanctuary) et sauvegardes de jeux (Ludusavi).</summary>
public partial class MainWindow
{
    // ------------------------------------------------------------ temps de jeu
    readonly HashSet<int> playTracking = new();
    int playSaveTick;

    internal static string PlayFmt(double min) => min >= 60 ? $"{(int)(min / 60)} h {(int)(min % 60):00}" : $"{(int)min} min";

    /// <summary>Temps joué sur ce jeu, ou null si rien n'a encore été mesuré.</summary>
    internal string PlayTimeText(Game g)
    {
        var t = PlayMinutesTotal(g);
        return t >= 1 ? PlayFmt(t) : null;
    }

    /// <summary>Temps de jeu pour la fiche du jeu : total (le plus fiable des sources) et détail (session en cours, lancements, dernière partie, sources).</summary>
    internal (string Total, string Detail) PlayTimeInfo(Game g)
    {
        try
        {
            var key = g.Id.ToString();
            double total = PlayMinutesTotal(g);
            var parts = new List<string>();
            DateTime st; bool has; lock (liveStart) has = liveStart.TryGetValue(g.Id, out st);
            if (has) parts.Add("Session en cours : " + PlayFmt((DateTime.Now - st).TotalMinutes));
            if (g.Added > 1e9)          // depuis quand le jeu est dans ma bibliothèque Sanctuary
            {
                var since = DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(g.Added, Fr.Now)).LocalDateTime; var span = DateTime.Now - since;
                int mo = (int)(span.TotalDays / 30.44), yr = mo / 12; mo %= 12;
                string dur = yr > 0 ? yr + (yr > 1 ? " ans" : " an") + (mo > 0 ? " " + mo + " mois" : "") : mo > 0 ? mo + " mois" : span.TotalDays >= 1 ? (int)span.TotalDays + (span.TotalDays >= 2 ? " jours" : " jour") : "aujourd'hui";
                parts.Add("Dans ma bibliothèque depuis : " + dur + "  (" + since.ToString("dd/MM/yyyy") + ")");
            }
            try
            {
                if (cfg.LastPlayed != null && cfg.LastPlayed.TryGetValue(key, out var lp0) && lp0 > 1e9)
                    parts.Add("Dernière partie : " + DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(lp0, Fr.Now)).LocalDateTime.ToString("dd/MM/yyyy"));
            }
            catch { }
            var src = new List<string>();
            int sm = SteamMinutes(g); if (sm > 0) src.Add("Steam " + PlayFmt(sm));
            double gg = GogMinutes(g); if (gg > 0) src.Add("GOG " + PlayFmt(gg));
            double ep = EpicMinutes(g); if (ep > 0) src.Add("Epic " + PlayFmt(ep));
            double xb = XboxMinutes(g); if (xb > 0) src.Add("Xbox " + PlayFmt(xb));
            double ex = ExoMinutes(g); if (ex > 0) src.Add("Exophase " + PlayFmt(ex));
            if (EmuEntryOf(g) != null || EmuConsoleOf(g) is "wii" or "gc") { double rtm = RetroMinutes(g); if (rtm > 0) src.Add("Exophase RA " + PlayFmt(rtm)); }
            double rp = Rpcs3Minutes(g); if (rp > 0) src.Add("RPCS3 " + PlayFmt(rp));
            double em = EmuMinutes(g); if (em > 0) src.Add((EmuEntryOf(g)?.Console == "ps1" ? "DuckStation " : "PCSX2 ") + PlayFmt(em));
            if (cfg.PlayMin != null && cfg.PlayMin.TryGetValue(key, out var own0) && own0 >= 1 && (EmuEntryOf(g) != null || src.Count == 0)) src.Add("Sanctuary " + PlayFmt(own0));
            if (cfg.PlayManual != null && cfg.PlayManual.ContainsKey(key)) { src.Clear(); src.Add("Sanctuary " + PlayFmt(total)); }          // temps saisi à la main : affiché comme temps Sanctuary
            if (src.Count > 0) parts.Add("Sources : " + string.Join("  ·  ", src));
            return (total >= 1 ? PlayFmt(total) : "—", string.Join("\n", parts));
        }
        catch { return ("—", ""); }
    }

    /// <summary>Note à la main la date de dernière partie d'un jeu (consoles dont aucune source ne donne la date) : « Joués récemment » et « Reprendre » en tiennent compte.</summary>
    internal void MarkPlayedAt(Game g, int daysAgo)
    {
        try
        {
            cfg.LastPlayed ??= new(); cfg.LastPlayed[g.Id.ToString()] = Fr.Now - daysAgo * 86400.0; cfg.Save();
            if (page == "home") OpenHomePage();
        }
        catch { }
    }

    Dictionary<string, HashSet<string>> aliasMap = new(); int aliasSig = -1;
    /// <summary>Toutes les fiches d'un même jeu (bibliothèque, collection, jeu détecté de l'émulateur) : même nom = même jeu, donc même temps sur le bureau et dans le Big Picture.</summary>
    internal List<string> AliasIds(Game g)
    {
        var res = new List<string> { g.Id.ToString() };
        try
        {
            int sig = lib.Games.Count * 31 + emuCache.Entries.Count * 7 + colStore.Collections.Sum(c => c.Games.Count);
            if (sig != aliasSig)
            {
                var map = new Dictionary<string, HashSet<string>>();
                void Put(string pname, int pid) { var pk = NormName(Emulators.CleanName(pname ?? "")); if (pk.Length == 0) return; if (!map.TryGetValue(pk, out var phs)) map[pk] = phs = new(); phs.Add(pid.ToString()); }
                lock (lib.Lock) foreach (var x in lib.Games.Values) Put(x.Name, x.Id);
                foreach (var c in colStore.Collections.ToList()) foreach (var cg in c.Games.ToList()) Put(cg.Name, cg.Id);
                foreach (var e in emuCache.Entries.ToList()) { Put(e.Title, LocalId(e.Title + "|" + e.Console)); if (e.Game != null) Put(e.Title, e.Game.Id); }
                aliasMap = map; aliasSig = sig;
            }
            if (EmuEntryOf(g) != null && aliasMap.TryGetValue(NormName(Emulators.CleanName(g.Name ?? "")), out var set)) foreach (var id in set) if (!res.Contains(id)) res.Add(id);          // seulement pour les jeux d'émulation
        }
        catch { }
        return res;
    }

    /// <summary>Temps total passé sur un jeu, en minutes : la plus grande des sources (Sanctuary, Steam en direct, Exophase, RPCS3) pour ne rien compter deux fois.</summary>
    internal double PlayMinutesTotal(Game g)
    {
        double auto = PlayMinutesAuto(g);
        try
        {
            var k = g.Id.ToString();
            if (cfg.PlayManual != null) foreach (var ak in AliasIds(g)) if (cfg.PlayManual.ContainsKey(ak)) { k = ak; break; }
            if (cfg.PlayManual != null && cfg.PlayManual.TryGetValue(k, out var man))          // temps saisi : on repart de cette valeur et on ajoute ce qui est joué ensuite
                return man + Math.Max(0, auto - (cfg.PlayManualBase != null && cfg.PlayManualBase.TryGetValue(k, out var b0) ? b0 : 0));
        }
        catch { }
        return auto;
    }

    /// <summary>Corrige à la main le temps de jeu d'un jeu (minutes). null = revient au temps automatique.</summary>
    internal void SetManualPlay(Game g, double? minutes)
    {
        cfg.PlayManual ??= new(); cfg.PlayManualBase ??= new();
        double baseNow = minutes == null ? 0 : PlayMinutesAuto(g);
        foreach (var k in AliasIds(g))          // toutes les fiches du même jeu reçoivent la valeur
        {
            if (minutes == null) { cfg.PlayManual.Remove(k); cfg.PlayManualBase.Remove(k); }
            else { cfg.PlayManual[k] = Math.Max(0, minutes.Value); cfg.PlayManualBase[k] = baseNow; }
        }
        try { cfg.Save(); } catch { }
        try { LiveTimeChanged?.Invoke(g.Id); } catch { }
    }

    /// <summary>Lit « 3h19 », « 3:19 », « 3 h », « 45 min », « 199 » (minutes) ou « 3,5h ». Renvoie null si illisible.</summary>
    internal static double? ParsePlayText(string t)
    {
        t = (t ?? "").Trim().ToLowerInvariant().Replace(',', '.'); if (t.Length == 0) return null;
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(\d+(?:\.\d+)?)\s*(?:h|:|heures?)\s*(\d+)?\s*(?:min|m)?$");
        if (m.Success) return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * 60 + (m.Groups[2].Success ? double.Parse(m.Groups[2].Value) : 0);
        m = System.Text.RegularExpressions.Regex.Match(t, @"^(\d+(?:\.\d+)?)\s*(?:min|m|minutes?)?$");
        if (m.Success) return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }

    double PlayMinutesAuto(Game g)
    {
        try
        {
            cfg.PlayMin ??= new();
            double mine = 0; foreach (var ak in AliasIds(g)) if (cfg.PlayMin.TryGetValue(ak, out var m) && m > mine) mine = m;          // la valeur la plus grande des fiches du même jeu
            double live; lock (liveSince) live = liveSince.GetValueOrDefault(g.Id);
            int st = SteamMinutes(g);
            // seule la plateforme du jeu compte : Steam, GOG, Epic ou RPCS3 (le premier qui donne un temps) ; sinon Exophase ; sinon le suivi de Sanctuary
            if (st > 0) return st + live;
            double gog = GogMinutes(g); if (gog > 0) return gog;
            double epic = EpicMinutes(g); if (epic > 0) return epic;
            double xbx = XboxMinutes(g); if (xbx > 0) return xbx;
            double rp3 = Rpcs3Minutes(g); if (rp3 > 0) return rp3;
            double exo = ExoMinutes(g);
            if (EmuEntryOf(g) != null || EmuConsoleOf(g) is "wii" or "gc")          // jeu d'émulateur (Wii compris, même s'il n'est que dans la collection) : la plus grande valeur entre PCSX2, Sanctuary (depuis qu'il suit le jeu) et Exophase
            {
                double own = mine;
                if (EmuEntryOf(g)?.Console is "snes" or "n64" or "md" or "sms" or "saturn" or "dc" or "nes" or "neo" or "pce") return RetroMinutes(g) + own;          // RetroArch : Exophase ne connaît pas ces parties, elles s'ajoutent au temps déjà lu chez Exophase
                return Math.Max(Math.Max(Math.Max(EmuMinutes(g), own), exo), RetroMinutes(g));
            }
            return Math.Max(exo, mine);          // jeux sans plateforme (Recompilation, abandonware, exe seuls) : Exophase, sinon le temps mesuré par Sanctuary
        }
        catch { return 0; }
    }

    /// <summary>Temps de jeu d'un jeu émulé lu sur ton profil Exophase Retro, 0 si absent.</summary>
    double RetroMinutes(Game g)
    {
        try
        {
            var ln = AchLoose(g.Name);
            return (achStore?.RetroTimes ?? new()).Where(kv => AchLoose(kv.Key) == ln).Select(kv => kv.Value).DefaultIfEmpty(0).Max();
        }
        catch { return 0; }
    }

    /// <summary>Temps de jeu lu sur ton profil Exophase (toutes plateformes), 0 si absent.</summary>
    Dictionary<string, double> exoMinMap; int exoMinSig; long exoMinAt; readonly object exoMinLock = new();

    double ExoMinutes(Game g)
    {
        try
        {
            var list = achStore?.Exo; if (list == null) return 0;
            lock (exoMinLock)
            {
                int sig = list.Count ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(list); long now = Environment.TickCount64;
                if (exoMinMap == null || sig != exoMinSig || now - exoMinAt > 5000)          // table nom → minutes refaite au plus toutes les 5 s (avant : toute la liste relue pour chaque jeu, très lent sur la page Statistiques)
                {
                    var map = new Dictionary<string, double>();
                    foreach (var a in list.ToList()) { if (!(a.Minutes > 0)) continue; var k = AchLoose(a.Name); if (!map.TryGetValue(k, out var old) || a.Minutes > old) map[k] = a.Minutes; }
                    exoMinMap = map; exoMinSig = sig; exoMinAt = now;
                }
                return exoMinMap.TryGetValue(AchLoose(g.Name), out var v) ? v : 0;
            }
        }
        catch { return 0; }
    }

    /// <summary>Fin de partie (tous les jeux) : relit le temps des plateformes (Steam…), met à jour les fiches ouvertes et affiche le temps total dans la barre d'état.</summary>
    async Task ReportTotalAfterGameAsync(Game g)
    {
        try
        {
            if (g.SteamLaunchId > 0) await Task.Delay(4000);          // Steam enregistre le temps quelques secondes après la fermeture
            steamPlayAt = DateTime.MinValue; try { await RefreshSteamPlayAsync(); } catch { }
            LiveTimeChanged?.Invoke(g.Id);
            var tot = PlayFmt(PlayMinutesTotal(g));
            LogAdd($"Temps de jeu : « {g.Name} » : temps total {tot}.");
            await Dispatcher.InvokeAsync(() => SetStatus($"⏱ « {g.Name} » : temps total {tot}"));
        }
        catch { }
    }

    void StartPlayTracking(Game g)
    {
        if (g == null) return;
        lock (playTracking) if (!playTracking.Add(g.Id)) return;
        try { cfg.PlayCount ??= new(); var k = g.Id.ToString(); cfg.PlayCount[k] = (cfg.PlayCount.TryGetValue(k, out var c) ? c : 0) + 1; } catch { }
        _ = Task.Run(async () =>
        {
            bool played = false;
            try { played = await TrackSessionAsync(g); }
            catch { }
            finally { lock (playTracking) playTracking.Remove(g.Id); try { cfg.Save(); } catch { } steamPlayAt = DateTime.MinValue; _ = RefreshSteamPlayAsync(); }
            if (played) _ = Dispatcher.BeginInvoke(new Action(RefocusBigPicture));      // jeu réellement lancé puis fermé : le Big Picture reprend la main
            if (played) await ReportTotalAfterGameAsync(g);          // jeu fermé : le temps total est recalculé et affiché
            if (played && cfg.BackupAuto && !string.IsNullOrWhiteSpace(cfg.BackupDir))
            {
                var res = await RunBackupAsync("backup", new[] { g.Name }, _ => { });
                await Dispatcher.InvokeAsync(() => SetStatus(res.StartsWith("OK") ? $"💾 Sauvegarde de « {g.Name} » faite." : $"💾 Sauvegarde de « {g.Name} » : {res.Split('\n')[0]}"));
            }
        });
    }

    /// <summary>Renvoie une fonction « le jeu tourne-t-il ? », ou null quand Sanctuary ne peut pas le savoir (alors seul le nombre de lancements est compté).</summary>
    Func<bool> RunningProbe(Game g)
    {
        if (g.SteamLaunchId > 0)
        {
            var id = g.SteamLaunchId;
            return () => { try { return Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + id, "Running", 0) ?? 0) == 1; } catch { return false; } };
        }
        string exe = null;
        foreach (var o in g.ExtraLaunch ?? new())
            if (!string.IsNullOrEmpty(o.Target) && o.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { exe = Path.GetFileNameWithoutExtension(o.Target); break; }
        exe ??= EpicExeName(g);
        if (string.IsNullOrEmpty(exe))
        {
            // jeu émulé (PS1, PS2, PSP, SNES, Wii…) : le temps compte tant que l'émulateur tourne
            try
            {
                if (EmuEntryOf(g) is { } ee && Emulators.Of(ee.Console) is { } def)
                {
                    var names = def.Exes.Select(x => Path.GetFileNameWithoutExtension(x)).ToList();
                    return () => { try { return names.Any(n => Process.GetProcessesByName(n).Length > 0); } catch { return false; } };
                }
            }
            catch { }
            // raccourci, .bat, lanceur… : on surveille tout programme lancé depuis le dossier de la cible
            foreach (var o in g.ExtraLaunch ?? new())
            {
                try
                {
                    var tgt = o.Target;
                    if (string.IsNullOrWhiteSpace(tgt) || !File.Exists(tgt)) continue;
                    var dir = Path.GetDirectoryName(tgt);
                    if (string.IsNullOrEmpty(dir) || dir.Length < 4) continue;
                    var prefix = dir.TrimEnd('\\') + "\\";
                    return () =>
                    {
                        try
                        {
                            foreach (var p in Process.GetProcesses())
                            {
                                try { var pth = p.MainModule?.FileName; if (pth != null && pth.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true; } catch { }
                                finally { p.Dispose(); }
                            }
                        }
                        catch { }
                        return false;
                    };
                }
                catch { }
            }
            return null;
        }
        var name = exe;
        return () => { try { return Process.GetProcessesByName(name).Length > 0; } catch { return false; } };
    }

    string EpicExeName(Game g)
    {
        try
        {
            if (string.IsNullOrEmpty(g.EpicLaunchUri)) return null;
            var list = Json.Read<List<Dictionary<string, string>>>(EpicLibFile) ?? new();
            var n = LooseName(g.Name);
            var app = list.FirstOrDefault(x => LooseName(x["title"]) == n)?["app"];
            if (app == null) return null;
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "legendary", "installed.json");
            if (!File.Exists(f)) return null;
            var js = JsonNode.Parse(File.ReadAllText(f));
            var ex = js?[app]?["executable"]?.ToString();
            return string.IsNullOrEmpty(ex) ? null : Path.GetFileNameWithoutExtension(ex);
        }
        catch { return null; }
    }

    /// <summary>Jeu émulé : le temps ne compte que si la fenêtre de l'émulateur est au premier plan. Un émulateur oublié en arrière-plan, l'overlay ou le Big Picture devant (jeu en pause) ne font plus grimper le temps.</summary>
    bool EmuPlayingNow(Game g)
    {
        try
        {
            if (!(EmuEntryOf(g) is { } ee) || !(Emulators.Of(ee.Console) is { } def)) return true;          // pas un jeu émulé : aucune règle
            var h = BpGetFg(); if (h == IntPtr.Zero) return false;
            BpGetPid(h, out var pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return false;
            string pn; using (var pr = Process.GetProcessById((int)pid)) pn = pr.ProcessName;
            return def.Exes.Any(x => pn.StartsWith(Path.GetFileNameWithoutExtension(x), StringComparison.OrdinalIgnoreCase));
        }
        catch { return true; }
    }

    async Task<bool> TrackSessionAsync(Game g)
    {
        var running = RunningProbe(g);
        if (running == null) { LogAdd($"Temps de jeu : « {g.Name} » : aucun moyen de savoir si le jeu tourne, seul le lancement est compté."); return false; }
        for (int i = 0; i < 36 && !running(); i++) await Task.Delay(5000);      // attend le démarrage (3 min au plus)
        if (!running()) { LogAdd($"Temps de jeu : « {g.Name} » : le jeu n'a pas été détecté en cours d'exécution après 3 min, temps non compté."); return false; }
        LogAdd($"Temps de jeu : suivi de « {g.Name} » démarré.");
        var key = g.Id.ToString();
        var t0 = DateTime.Now; double counted = 0, idle = 0;
        while (running())
        {
            await Task.Delay(30000);
            if (!EmuPlayingNow(g)) { idle += 0.5; continue; }          // émulateur pas au premier plan : pas de temps compté
            cfg.PlayMin ??= new(); cfg.PlayMin[key] = (cfg.PlayMin.TryGetValue(key, out var m) ? m : 0) + 0.5; counted += 0.5;
            lock (liveSince) liveSince[g.Id] = liveSince.GetValueOrDefault(g.Id) + 0.5; LiveTimeChanged?.Invoke(g.Id);
            if (++playSaveTick % 4 == 0) { try { cfg.Save(); } catch { } }
        }
        double rest = Math.Max(0, (DateTime.Now - t0).TotalMinutes - counted - idle);          // fin de partie : la minute entamée est comptée aussi
        if (rest > 0.05) { cfg.PlayMin[key] = cfg.PlayMin.GetValueOrDefault(key) + rest; counted += rest; try { cfg.Save(); } catch { } LiveTimeChanged?.Invoke(g.Id); }
        LogAdd($"Temps de jeu : « {g.Name} » +{counted:0.#} min (total mesuré par Sanctuary : {cfg.PlayMin.GetValueOrDefault(key):0.#} min).");
        try { LiveTimeChanged?.Invoke(g.Id); } catch { }
        return true;
    }

    // ------------------------------------------------------------ sauvegardes (Ludusavi)
    static string LudusaviExe() => Path.Combine(Paths.Data, "tools", "ludusavi", "ludusavi.exe");

    async Task<string> EnsureLudusaviAsync(Action<string> say)
    {
        var exe = LudusaviExe();
        if (File.Exists(exe)) return exe;
        try
        {
            say("Téléchargement de Ludusavi (une seule fois)…");
            var js = JsonNode.Parse(await freeHttp.GetStringAsync("https://api.github.com/repos/mtkennerly/ludusavi/releases/latest"));
            var url = (js?["assets"] as JsonArray ?? new()).Select(a => (Name: a?["name"]?.ToString() ?? "", Url: a?["browser_download_url"]?.ToString()))
                .FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && a.Name.Contains("win64", StringComparison.OrdinalIgnoreCase)).Url;
            if (url == null) return null;
            var dir = Path.GetDirectoryName(exe); Directory.CreateDirectory(dir);
            var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_ludusavi.zip");
            File.WriteAllBytes(tmp, await freeHttp.GetByteArrayAsync(url));
            await Task.Run(() => ZipFile.ExtractToDirectory(tmp, dir, true));
            try { File.Delete(tmp); } catch { }
            return File.Exists(exe) ? exe : null;
        }
        catch { return null; }
    }

    static async Task<(int Code, string Output)> RunToolAsync(string exe, string args, int timeoutMs)
    {
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
                using var p = Process.Start(psi);
                ChildJob.Add(p);
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-2, "délai dépassé"); }
                return (p.ExitCode, (o.Result + "\n" + e.Result).Trim());
            }
            catch (Exception ex) { return (-1, ex.Message); }
        });
    }

    /// <summary>verb = « backup » ou « restore » ; games vide = tous les jeux détectés par Ludusavi.</summary>
    async Task<string> RunBackupAsync(string verb, IEnumerable<string> games, Action<string> say)
    {
        if (string.IsNullOrWhiteSpace(cfg.BackupDir)) return "Choisis d'abord un dossier de sauvegarde.";
        var exe = await EnsureLudusaviAsync(say);
        if (exe == null) return "Ludusavi est introuvable et n'a pas pu être téléchargé.";
        try { Directory.CreateDirectory(cfg.BackupDir); } catch (Exception ex) { return "Dossier de sauvegarde inutilisable : " + ex.Message; }
        var args = $"{verb} --force --path \"{cfg.BackupDir}\"" + string.Concat(games.Select(n => " \"" + n.Replace("\"", "") + "\""));
        say(verb == "backup" ? "Sauvegarde en cours…" : "Restauration en cours…");
        var (code, output) = await RunToolAsync(exe, args, 1800000);
        if (code == 0 && verb == "backup") { cfg.BackupLast = Fr.Now; try { cfg.Save(); } catch { } }
        var tail = output.Length > 1800 ? "…" + output[^1800..] : output;
        return code == 0 ? "OK\n" + tail : $"Échec (code {code})\n{tail}";
    }

    void BuildBackupPage()
    {
        BackupPanel.Children.Clear();
        var output = new TextBox { IsReadOnly = true, Height = 170, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12 };
        void Say(string t) => Dispatcher.BeginInvoke(() => { output.Text = t; });

        var dirTxt = TlText(string.IsNullOrWhiteSpace(cfg.BackupDir) ? "Aucun dossier choisi" : cfg.BackupDir, 14, true);
        var dirRow = new StackPanel();
        dirRow.Children.Add(TlText("Dossier des sauvegardes", 12, false, true)); dirRow.Children.Add(dirTxt);
        var b1 = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        b1.Children.Add(TlBtn("📁  Choisir le dossier…", () =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Dossier où copier les sauvegardes de jeux", ShowNewFolderButton = true };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            cfg.BackupDir = dlg.SelectedPath; cfg.Save(); dirTxt.Text = cfg.BackupDir;
        }, true));
        var auto = new CheckBox { Content = "Sauvegarder automatiquement un jeu quand je le quitte (si Sanctuary l'a lancé)", IsChecked = cfg.BackupAuto, Margin = new Thickness(0, 10, 0, 0), Foreground = Res("TextBrush") };
        auto.Click += (_, _) => { cfg.BackupAuto = auto.IsChecked == true; cfg.Save(); };
        dirRow.Children.Add(b1); dirRow.Children.Add(auto);
        BackupPanel.Children.Add(TlCard(dirRow));

        List<string> names; lock (lib.Lock) names = lib.Games.Values.Where(g => g.Status != "toplay").Select(g => g.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        var combo = new ComboBox { MinWidth = 320, Margin = new Thickness(0, 0, 10, 6), ItemsSource = names, IsEditable = true };
        var actRow = new WrapPanel();
        actRow.Children.Add(combo);
        actRow.Children.Add(TlBtn("💾  Sauvegarder ce jeu", async () => { if (combo.Text.Length > 0) Say(await RunBackupAsync("backup", new[] { combo.Text }, Say)); }, true));
        actRow.Children.Add(TlBtn("♻  Restaurer ce jeu", async () =>
        {
            if (combo.Text.Length == 0) return;
            if (MessageBox.Show(this, $"Restaurer la dernière sauvegarde de « {combo.Text} » ?\n\nLes sauvegardes actuelles du jeu seront remplacées.", "Restaurer", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Say(await RunBackupAsync("restore", new[] { combo.Text }, Say));
        }));
        var allBtn = TlBtn("📦  Sauvegarder tous les jeux détectés", async () => Say(await RunBackupAsync("backup", Array.Empty<string>(), Say)));
        var col = new StackPanel(); col.Children.Add(TlText("Un jeu", 12, false, true)); col.Children.Add(actRow);
        col.Children.Add(TlText("Tout", 12, false, true)); col.Children.Add(allBtn);
        if (cfg.BackupLast > 0) col.Children.Add(TlText("Dernière sauvegarde : " + DateTimeOffset.FromUnixTimeSeconds((long)cfg.BackupLast).LocalDateTime.ToString("dd/MM/yyyy HH:mm"), 12, false, true));
        col.Children.Add(output);
        BackupPanel.Children.Add(TlCard(col));
    }
}
