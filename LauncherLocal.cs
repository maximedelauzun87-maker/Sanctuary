using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RAWGame;

/// <summary>Une façon de lancer un jeu installé : boutique, nom du jeu, cible (adresse de protocole ou .exe).</summary>
public class LaunchOption
{
    public string Store { get; set; } = "";
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string WorkDir { get; set; }
    public string Args { get; set; }
    public List<string> Aliases { get; set; }       // autres noms possibles du jeu (titre lu dans le launcher), pour le rapprocher de ma bibliothèque

    /// <summary>Réglé par Sanctuary : lance Comet (succès GOG) avant un jeu GOG.</summary>
    public static Func<Task> CometHook;

    public bool Launch()
    {
        if (Store == "GOG" && CometHook != null)          // Comet d'abord (sans bloquer l'écran), puis le jeu
        {
            _ = Task.Run(async () => { try { await CometHook(); } catch { } LaunchNow(); });
            return true;
        }
        return LaunchNow();
    }

    bool LaunchNow()
    {
        if (Store == "Quest" && Target.StartsWith("quest://")) { QuestAdb.Launch(Target.Substring(8), Name); return true; }
        try
        {
            var psi = new ProcessStartInfo(Target) { UseShellExecute = true };
            if (!Target.Contains("://") && !Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(Args)) psi.Arguments = Args;
                psi.WorkingDirectory = !string.IsNullOrEmpty(WorkDir) && Directory.Exists(WorkDir) ? WorkDir : Path.GetDirectoryName(Target) ?? "";
            }
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Nom du bouton et couleurs (début, fin du dégradé) propres à chaque boutique.</summary>
    public (string Label, string From, string To) Style => Store switch
    {
        "Ubisoft" => ("UBISOFT CONNECT", "#0070ff", "#003a99"),
        "EA" => ("EA APP", "#ff4747", "#a1001a"),
        "GOG" => ("GOG", "#9a56c4", "#3b1a55"),
        "Amazon" => ("AMAZON GAMES (NILE)", "#ff9900", "#a85500"),
        "Xbox" => ("XBOX PC", "#1fa51f", "#0a4d0a"),
        "Stove" => ("STOVE", "#ff6a2b", "#8a2a00"),
        "Quest" => ("META QUEST 3 (CASQUE)", "#0a7cff", "#05306b"),
        "Oculus" => ("META HORIZON PC", "#0a7cff", "#05306b"),
        "IndieGala" => ("INDIEGALA", "#e5383b", "#7a1217"),
        "Rockstar" => ("ROCKSTAR GAMES", "#fcaf17", "#8a5a00"),
        "RPCS3" => ("RPCS3", "#2d6cdf", "#0f2a63"),
        "Perso" => ("CE PC", "#3b82f6", "#1e3a8a"),
        _ => (Store.ToUpperInvariant(), "#444444", "#111111"),
    };
}

/// <summary>Jeux installés sur ce PC pour Ubisoft Connect, EA app, GOG, Amazon Games et Xbox (PC / Game Pass).</summary>
public static class LauncherLocal
{
    static IEnumerable<RegistryKey> Open(string path)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            RegistryKey k = null;
            try { k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view).OpenSubKey(path); } catch { }
            if (k != null) yield return k;
        }
    }

    static string Leaf(string dir) => Path.GetFileName((dir ?? "").TrimEnd('\\', '/'));

    public static List<LaunchOption> Installed(Action<string> log = null)
    {
        var res = new List<LaunchOption>();
        var tasks = new List<Task>();
        void Run(string store, Func<IEnumerable<LaunchOption>> f)
        {
            // chaque launcher est lu en parallèle (Xbox, via PowerShell, est le plus lent)
            tasks.Add(Task.Run(() =>
            {
                try { var l = f().ToList(); lock (res) res.AddRange(l); log?.Invoke($"{store} : {l.Count} jeu(x) installé(s)" + (store == "Xbox" && l.Count > 0 ? " : " + string.Join(", ", l.Select(x => x.Name).Take(40)) : "")); }
                catch (Exception ex) { log?.Invoke($"{store} (jeux installés) : {ex.Message}"); }
            }));
        }
        Run("Xbox", Xbox); Run("Ubisoft", Ubisoft); Run("EA", Ea); Run("GOG", Gog); Run("Amazon", Amazon); Run("Rockstar", Rockstar); Run("Stove", Stove); Run("IndieGala", IndieGalaInstalled); Run("Oculus", Oculus); Run("Quest", QuestInstalled);
        Task.WaitAll(tasks.ToArray());
        return res;
    }

    // Ubisoft Connect : HKLM\SOFTWARE\Ubisoft\Launcher\Installs\<id>\InstallDir  →  uplay://launch/<id>/0
    static IEnumerable<LaunchOption> Ubisoft()
    {
        var seen = new HashSet<string>();
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Open(@"SOFTWARE\Ubisoft\Launcher\Installs"))
            foreach (var id in root.GetSubKeyNames())
            {
                var dir = root.OpenSubKey(id)?.GetValue("InstallDir") as string;
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || !seen.Add(id)) continue;
                dirs.Add(dir.TrimEnd('\\', '/'));
                yield return new LaunchOption { Store = "Ubisoft", Name = Leaf(dir), Target = $"uplay://launch/{id}/0" };
            }
        // Désinstalleurs « Uplay Install <id> » (jeux absents de la clé Installs)
        foreach (var root in Open(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            foreach (var key in root.GetSubKeyNames())
            {
                if (!key.StartsWith("Uplay Install ", StringComparison.OrdinalIgnoreCase)) continue;
                var id = key.Substring(14).Trim();
                var k = root.OpenSubKey(key);
                var dir = (k?.GetValue("InstallLocation") as string ?? "").TrimEnd('\\', '/');
                var name = k?.GetValue("DisplayName") as string;
                if (id.Length == 0 || string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || !seen.Add(id)) continue;
                dirs.Add(dir);
                yield return new LaunchOption { Store = "Ubisoft", Name = string.IsNullOrWhiteSpace(name) ? Leaf(dir) : name, Target = $"uplay://launch/{id}/0" };
            }
        // Dossiers « Ubisoft Game Launcher\games » (sur tous les disques) non encore vus : lancement de l'exécutable
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady) continue;
            foreach (var rel in new[] { @"Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games", @"Program Files\Ubisoft\Ubisoft Game Launcher\games", @"Ubisoft Game Launcher\games", @"Ubisoft\Ubisoft Game Launcher\games", @"Games\Ubisoft Game Launcher\games" })
            {
                var gdir = Path.Combine(drive.RootDirectory.FullName, rel);
                string[] subs; try { subs = Directory.Exists(gdir) ? Directory.GetDirectories(gdir) : Array.Empty<string>(); } catch { continue; }
                foreach (var d in subs)
                {
                    if (dirs.Contains(d.TrimEnd('\\', '/'))) continue;
                    var exe = MainExe(d);
                    if (exe == null) continue;
                    dirs.Add(d.TrimEnd('\\', '/'));
                    yield return new LaunchOption { Store = "Ubisoft", Name = Leaf(d), Target = exe, WorkDir = Path.GetDirectoryName(exe) };
                }
            }
        }
    }

    // EA app / Origin : HKLM\SOFTWARE\EA Games\<jeu>\Install Dir (et « Electronic Arts ») ; on lance l'exécutable principal du dossier
    static IEnumerable<LaunchOption> Ea()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in new[] { @"SOFTWARE\EA Games", @"SOFTWARE\Electronic Arts" })
            foreach (var root in Open(path))
                foreach (var name in root.GetSubKeyNames())
                {
                    var k = root.OpenSubKey(name);
                    var dir = (k?.GetValue("Install Dir") ?? k?.GetValue("InstallDir")) as string;
                    if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || !seen.Add(name)) continue;
                    var exe = MainExe(dir);
                    var offer = EaOfferId(name, dir);
                    if (exe != null)            // lancement direct de l'exécutable : l'application EA n'est pas ouverte à l'écran
                        yield return new LaunchOption { Store = "EA", Name = name, Target = exe, WorkDir = Path.GetDirectoryName(exe) };
                    else if (offer != null)     // à défaut, lancement par l'application EA
                        yield return new LaunchOption { Store = "EA", Name = name, Target = $"origin2://game/launch/?offerIds={Uri.EscapeDataString(offer)}&autoDownload=1" };
                }
    }

    static string ubiCache;
    /// <summary>Identifiant Ubisoft Connect d'un jeu (même installé nulle part), lu dans le cache du lanceur ; null si introuvable.</summary>
    public static string UbisoftId(string gameName, Action<string> log = null)
    {
        try
        {
            if (ubiCache == null)
            {
                ubiCache = "";
                foreach (var k in Open(@"SOFTWARE\Ubisoft\Launcher"))
                {
                    var dir = k.GetValue("InstallDir") as string;
                    var f = dir == null ? null : Path.Combine(dir, "cache", "configuration", "configurations");
                    if (f != null && File.Exists(f))
                    {
                        using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var b = new byte[fs.Length]; fs.Read(b, 0, b.Length);
                        ubiCache = System.Text.Encoding.UTF8.GetString(b);
                        log?.Invoke($"Ubisoft : cache du lanceur lu ({ubiCache.Length / 1024} Ko)");
                        break;
                    }
                }
            }
            if (ubiCache.Length == 0) { log?.Invoke("Ubisoft : cache du lanceur introuvable"); return null; }
            int at = ubiCache.IndexOf(gameName, StringComparison.OrdinalIgnoreCase);
            if (at < 0) { log?.Invoke($"Ubisoft : « {gameName} » absent du cache"); return null; }
            var win = ubiCache.Substring(Math.Max(0, at - 1500), Math.Min(3000, ubiCache.Length - Math.Max(0, at - 1500)));
            var m = System.Text.RegularExpressions.Regex.Match(win, @"(?:launcher_id|uplay_id|app_id|game_id|product_id|install_id|space_id)\s*:\s*(\d{2,7})");
            if (!m.Success) { log?.Invoke($"Ubisoft : pas d'identifiant près de « {gameName} »"); return null; }
            return m.Groups[1].Value;
        }
        catch (Exception ex) { log?.Invoke("Ubisoft : " + ex.Message); return null; }
    }

    static string Squash(string x) => new string((x ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Identifiant d'offre EA d'un jeu : lu dans les fichiers .mfst de Origin / EA app (…\LocalContent\&lt;jeu&gt;\*.mfst).</summary>
    static string EaOfferId(string name, string installDir)
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Origin", "LocalContent");
            if (!Directory.Exists(root)) return null;
            var wanted = new[] { Squash(name), Squash(Leaf(installDir)) }.Where(x => x.Length > 0).ToList();
            foreach (var d in Directory.GetDirectories(root))
            {
                var dn = Squash(Leaf(d));
                if (!wanted.Any(w => w == dn || (dn.Length > 5 && (w.Contains(dn) || dn.Contains(w))))) continue;
                foreach (var f in Directory.GetFiles(d, "*.mfst"))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), @"[?&]id=([^&\s""]+)");
                    if (m.Success) return m.Groups[1].Value;
                    var n = Path.GetFileNameWithoutExtension(f);
                    if (n.Contains(':') || n.StartsWith("OFB", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Origin.", StringComparison.OrdinalIgnoreCase)) return n;
                }
            }
        }
        catch { }
        return null;
    }

    static string MainExe(string dir)
    {
        try
        {
            var bad = new[] { "unins", "setup", "cleanup", "redist", "vcredist", "dxsetup", "touchup", "activation", "crash", "installer" };
            return Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !bad.Any(b => Path.GetFileName(f).Contains(b, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    // GOG : HKLM\SOFTWARE\GOG.com\Games\<id> : gameName, exe, path, workingDir
    static IEnumerable<LaunchOption> Gog()
    {
        var seen = new HashSet<string>();
        foreach (var root in Open(@"SOFTWARE\GOG.com\Games"))
            foreach (var id in root.GetSubKeyNames())
            {
                var k = root.OpenSubKey(id);
                var name = k?.GetValue("gameName") as string;
                var exe = k?.GetValue("exe") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe) || !File.Exists(exe) || !seen.Add(id)) continue;
                yield return new LaunchOption { Store = "GOG", Name = name, Target = exe, WorkDir = k.GetValue("workingDir") as string ?? k.GetValue("path") as string, Args = k.GetValue("launchParam") as string };
            }
        // jeux installés par gogdl (Sanctuary) : dossier + fichier goggame-<id>.info (tâche de lancement principale)
        var found = new List<LaunchOption>();
        try
        {
            var list = Json.Read<List<Dictionary<string, string>>>(MainWindow.GogInstalledFile) ?? new();
            // dossiers de jeux GOG sur tous les disques : chaque sous-dossier avec un goggame-*.info est un jeu installé
            foreach (var root in MainWindow.GogRoots())
                foreach (var sub in Directory.EnumerateDirectories(root))
                {
                    try
                    {
                        var inf = Directory.EnumerateFiles(sub, "goggame-*.info", SearchOption.AllDirectories).FirstOrDefault();
                        if (inf == null) continue;
                        var jn = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(inf));
                        var gid = jn?["gameId"]?.ToString() ?? Path.GetFileNameWithoutExtension(inf).Substring(8);
                        if (list.Any(x => x["id"] == gid)) continue;
                        list.Add(new Dictionary<string, string> { ["id"] = gid, ["title"] = jn?["name"]?.ToString() ?? Path.GetFileName(sub), ["dir"] = sub });
                    }
                    catch { }
                }
            foreach (var it in list)
            {
                try
                {
                    var dir = it["dir"]; if (!Directory.Exists(dir) || !seen.Add(it["id"])) continue;
                    string exe = null, wd = null, args = null;
                    var info = Directory.EnumerateFiles(dir, "goggame-*.info", SearchOption.AllDirectories).FirstOrDefault();
                    if (info != null)
                    {
                        var tasks = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(info))?["playTasks"] as System.Text.Json.Nodes.JsonArray;
                        var t = tasks?.FirstOrDefault(x => x?["isPrimary"]?.GetValue<bool>() == true) ?? tasks?.FirstOrDefault();
                        var rel = t?["path"]?.ToString();
                        if (!string.IsNullOrEmpty(rel)) { var baseDir = Path.GetDirectoryName(info); var c = Path.Combine(baseDir, rel); if (File.Exists(c)) { exe = c; wd = t?["workingDir"]?.ToString(); args = t?["arguments"]?.ToString(); if (!string.IsNullOrEmpty(wd)) wd = Path.Combine(baseDir, wd); } }
                    }
                    if (exe == null)      // pas de fichier .info lisible : meilleur exécutable du dossier
                    {
                        var bad = new[] { "unins", "setup", "redist", "vcredist", "dxsetup", "crash", "helper", "launcher_", "dotnet", "installer", "uninst" };
                        exe = Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories)
                            .Where(f => !bad.Any(w => Path.GetFileName(f).Contains(w, StringComparison.OrdinalIgnoreCase)) && f.IndexOf("redist", StringComparison.OrdinalIgnoreCase) < 0 && f.IndexOf("_commonredist", StringComparison.OrdinalIgnoreCase) < 0)
                            .OrderBy(f => f.Count(ch => ch == Path.DirectorySeparatorChar)).ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                    }
                    if (exe == null) continue;
                    found.Add(new LaunchOption { Store = "GOG", Name = it["title"], Target = exe, WorkDir = string.IsNullOrEmpty(wd) ? Path.GetDirectoryName(exe) : wd, Args = args });
                }
                catch { }
            }
        }
        catch { }
        foreach (var f in found) yield return f;
    }

    // IndieGala : jeux installés par Sanctuary (dossier IndieGalaGames) ou retrouvés après un installateur
    static IEnumerable<LaunchOption> IndieGalaInstalled()
    {
        var found = new List<LaunchOption>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var root = IndieGalaLibrary.InstallForm.GamesRoot;
            if (Directory.Exists(root))
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var exe = IndieGalaLibrary.InstallForm.FindExe(dir);
                    if (exe != null && seen.Add(dir)) found.Add(new LaunchOption { Store = "IndieGala", Name = Leaf(dir), Target = exe, WorkDir = Path.GetDirectoryName(exe) });
                }
            // jeux installés par le client IndieGala (IGClient) : dossier « IGClientGames » à la racine d'un disque (C:\IGClientGames par défaut)
            foreach (var dr in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var igc = Path.Combine(dr.RootDirectory.FullName, "IGClientGames");
                if (!Directory.Exists(igc)) continue;
                foreach (var dir in Directory.GetDirectories(igc))
                {
                    var exe = IndieGalaLibrary.InstallForm.FindExe(dir);
                    if (exe != null && seen.Add(dir)) found.Add(new LaunchOption { Store = "IndieGala", Name = Leaf(dir), Target = exe, WorkDir = Path.GetDirectoryName(exe) });
                }
            }
            foreach (var kv in IndieGalaLibrary.InstallForm.LoadLocations())
            {
                if (!Directory.Exists(kv.Value) || !seen.Add(kv.Value)) continue;
                var exe = IndieGalaLibrary.InstallForm.FindExe(kv.Value);
                if (exe != null) found.Add(new LaunchOption { Store = "IndieGala", Name = kv.Key, Target = exe, WorkDir = Path.GetDirectoryName(exe) });
            }
        }
        catch { }
        return found;
    }

    // STOVE (Smilegate) : jeux installés repérés par la liste « Programmes installés » de Windows (éditeur Smilegate / STOVE) et par les dossiers habituels
    // Meta Horizon (Oculus) PC : jeux Rift installés. Manifestes « Manifests\<nom>.json » dans chaque bibliothèque Oculus, jeu dans « Software\<nom> »
    static IEnumerable<LaunchOption> Oculus()
    {
        var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Oculus VR, LLC\Oculus\Libraries");
            if (k != null)
                foreach (var sub in k.GetSubKeyNames())
                {
                    using var s = k.OpenSubKey(sub);
                    var p = (s?.GetValue("OriginalPath") as string ?? "").Trim();
                    if (p.Length > 0 && Directory.Exists(p)) libs.Add(p.TrimEnd('\\', '/'));
                }
        }
        catch { }
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady) continue;
            foreach (var rel in new[] { @"Program Files\Oculus", @"Oculus", @"Oculus Library", @"Program Files (x86)\Oculus" })
            {
                var p = Path.Combine(d.RootDirectory.FullName, rel);
                try { if (Directory.Exists(Path.Combine(p, "Software"))) libs.Add(p); } catch { }
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in libs)
        {
            string[] files;
            try { var md = Path.Combine(lib, "Software", "Manifests"); files = Directory.Exists(md) ? Directory.GetFiles(md, "*.json") : Array.Empty<string>(); } catch { continue; }
            foreach (var f in files)
            {
                LaunchOption o = null;
                try
                {
                    var j = JsonNode.Parse(File.ReadAllText(f))?.AsObject();
                    var cn = j?["canonicalName"]?.GetValue<string>();
                    var lf = j?["launchFile"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(cn) || string.IsNullOrWhiteSpace(lf) || !seen.Add(cn)) continue;
                    if (j["isCore"]?.GetValue<bool>() == true) continue;
                    var dir = Path.Combine(lib, "Software", "Software", cn);
                    var exe = Path.Combine(dir, lf.Replace('/', '\\'));
                    if (!File.Exists(exe)) continue;
                    string name = null;
                    try { var vi = FileVersionInfo.GetVersionInfo(exe); name = !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName.Trim() : null; } catch { }
                    if (name == null || name.Length < 2 || name.Contains("Unity", StringComparison.OrdinalIgnoreCase) || name.Contains("Unreal", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = cn.Split('-', StringSplitOptions.RemoveEmptyEntries);
                        name = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(string.Join(" ", parts));
                    }
                    var par = j["launchParameters"]?.GetValue<string>();
                    o = new LaunchOption { Store = "Oculus", Name = name, Target = exe, WorkDir = dir, Args = string.IsNullOrWhiteSpace(par) ? null : par, Aliases = new List<string> { cn.Replace('-', ' ') } };
                }
                catch { }
                if (o != null) yield return o;
            }
        }
    }

    // Jeux du casque Quest : paquets associés par QuestAdb (quest_pkgs.json) ; lancement par ADB
    static IEnumerable<LaunchOption> QuestInstalled()
    {
        foreach (var kv in QuestAdb.Mapping())
            yield return new LaunchOption { Store = "Quest", Name = kv.Key, Target = "quest://" + kv.Value };
    }

    static IEnumerable<LaunchOption> Stove()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // méthode Playnite : clés « Stove… » (hors StoveLauncher) dans les programmes installés, l'exécutable du jeu est l'icône d'affichage
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            List<LaunchOption> found = new();
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive == Registry.LocalMachine ? Microsoft.Win32.RegistryHive.LocalMachine : Microsoft.Win32.RegistryHive.CurrentUser, view);
                using var un = bk.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall") ?? bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (un != null)
                    foreach (var sub in un.GetSubKeyNames())
                    {
                        if (!sub.StartsWith("Stove", StringComparison.OrdinalIgnoreCase) || sub.Equals("StoveLauncher", StringComparison.OrdinalIgnoreCase)) continue;
                        using var k = un.OpenSubKey(sub);
                        var dn = k?.GetValue("DisplayName") as string; var ic = (k?.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim('"');
                        if (string.IsNullOrWhiteSpace(dn) || !File.Exists(ic) || !seen.Add(Path.GetDirectoryName(ic))) continue;
                        found.Add(new LaunchOption { Store = "Stove", Name = dn.Trim(), Target = ic, WorkDir = Path.GetDirectoryName(ic) });
                    }
            }
            catch { }
            foreach (var o in found) yield return o;
        }
        var pubRx = new System.Text.RegularExpressions.Regex("smilegate|stove", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var skipRx = "unins|setup|crash|redist|installer|launcher|support|updater|stove|vc_redist|dxsetup|bugreport";
        var roots = new List<RegistryKey>();
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            try { var k = Registry.LocalMachine.OpenSubKey(path); if (k != null) roots.Add(k); } catch { }
            try { var k = Registry.CurrentUser.OpenSubKey(path); if (k != null) roots.Add(k); } catch { }
        }
        foreach (var root in roots)
            foreach (var sub in root.GetSubKeyNames())
            {
                string name = null, dir = null, pub = null, icon = null;
                try { var k = root.OpenSubKey(sub); name = k?.GetValue("DisplayName") as string; dir = k?.GetValue("InstallLocation") as string; pub = k?.GetValue("Publisher") as string; icon = k?.GetValue("DisplayIcon") as string; } catch { }
                if (string.IsNullOrWhiteSpace(name) || (!pubRx.IsMatch(pub ?? "") && !pubRx.IsMatch(sub))) continue;
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^\s*(stove|smilegate)(\s+(client|launcher))?\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;      // le client lui-même
                if (string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(icon)) { try { dir = Path.GetDirectoryName(icon.Split(',')[0].Trim('"')); } catch { } }
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || !seen.Add(dir)) continue;
                var exe = BestExe(dir, skipRx);
                if (exe != null) yield return new LaunchOption { Store = "Stove", Name = name.Trim(), Target = exe, WorkDir = dir };
            }
        // dossier réel des jeux STOVE (constaté sur le PC : C:\ProgramData\Smilegate\Games\<jeu>)
        var pdRoots = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Smilegate", "Games") };
        foreach (var d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed) pdRoots.Add(Path.Combine(d.Name, "ProgramData", "Smilegate", "Games"));
        foreach (var root in pdRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] subs;
            try { if (!Directory.Exists(root)) continue; subs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var dir in subs)
            {
                if (!seen.Add(dir)) continue;
                var exe = BestExe(dir, skipRx);
                if (exe != null) yield return new LaunchOption { Store = "Stove", Name = Path.GetFileName(dir), Target = exe, WorkDir = Path.GetDirectoryName(exe) };
            }
        }
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed) continue;
            foreach (var rel in new[] { @"Program Files\STOVE\Games", @"Program Files (x86)\STOVE\Games", @"STOVE\Games", @"Stove\Games", @"StoveGames", @"Smilegate\Games" })
            {
                string[] subs;
                try { var p = Path.Combine(d.Name, rel); if (!Directory.Exists(p)) continue; subs = Directory.GetDirectories(p); } catch { continue; }
                foreach (var dir in subs)
                {
                    if (!seen.Add(dir)) continue;
                    var exe = BestExe(dir, skipRx);
                    if (exe != null) yield return new LaunchOption { Store = "Stove", Name = Path.GetFileName(dir), Target = exe, WorkDir = dir };
                }
            }
        }
    }


    static string BestExe(string dir, string skipRx)
    {
        try
        {
            var good = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), skipRx, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            return good.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    // Rockstar Games Launcher : HKLM\SOFTWARE\Rockstar Games\<jeu>\InstallFolder  →  exécutable du jeu
    static IEnumerable<LaunchOption> Rockstar()
    {
        var seen = new HashSet<string>();
        foreach (var root in Open(@"SOFTWARE\Rockstar Games"))
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Contains("Launcher", StringComparison.OrdinalIgnoreCase) || name.Contains("Social Club", StringComparison.OrdinalIgnoreCase) || name.Contains("Rockstar Games Library", StringComparison.OrdinalIgnoreCase)) continue;
                var k = root.OpenSubKey(name);
                var dir = (k?.GetValue("InstallFolder") ?? k?.GetValue("InstallFolderSteam") ?? k?.GetValue("InstallFolderEpic")) as string;
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || !seen.Add(name)) continue;
                var exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "unins|setup|crash|redist|installer|launcher|support|updater", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
                // PlayGTAV.exe passe par le Rockstar Games Launcher, sinon le premier exécutable du dossier
                var exe = exes.FirstOrDefault(f => Path.GetFileName(f).StartsWith("Play", StringComparison.OrdinalIgnoreCase)) ?? exes.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (exe == null) continue;
                var al = RockstarAliases(name, dir);
                yield return new LaunchOption { Store = "Rockstar", Name = name, Target = exe, WorkDir = dir, Aliases = al };
            }
        // jeux installés dans les dossiers habituels, même si le registre ne les liste pas
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed) continue;
            foreach (var rel in new[] { @"Program Files\Rockstar Games", @"Program Files (x86)\Rockstar Games", "Rockstar Games" })
            {
                string[] subs;
                try { var p = Path.Combine(d.Name, rel); if (!Directory.Exists(p)) continue; subs = Directory.GetDirectories(p); } catch { continue; }
                foreach (var dir in subs)
                {
                    var name = Path.GetFileName(dir);
                    if (name.Contains("Launcher", StringComparison.OrdinalIgnoreCase) || name.Contains("Social Club", StringComparison.OrdinalIgnoreCase) || name.Contains("Library", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(name)) continue;
                    string[] exes;
                    try { exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly); } catch { continue; }
                    var good = exes.Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "unins|setup|crash|redist|installer|launcher|support|updater", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
                    var exe = good.FirstOrDefault(f => Path.GetFileName(f).StartsWith("Play", StringComparison.OrdinalIgnoreCase)) ?? good.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                    if (exe == null) continue;
                    yield return new LaunchOption { Store = "Rockstar", Name = name, Target = exe, WorkDir = dir, Aliases = RockstarAliases(name, dir) };
                }
            }
        }
    }

    /// <summary>Écrit rockstar_diag.txt : clés du registre, dossiers et jeux détectés (pour comprendre pourquoi un jeu n'est pas reconnu).</summary>
    internal static void RockstarDiag()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("== Registre SOFTWARE\\Rockstar Games ==");
            foreach (var root in Open(@"SOFTWARE\Rockstar Games"))
                foreach (var name in root.GetSubKeyNames())
                {
                    var k = root.OpenSubKey(name);
                    sb.AppendLine($"[{name}]");
                    if (k != null) foreach (var v in k.GetValueNames()) sb.AppendLine($"   {v} = {k.GetValue(v)}");
                }
            sb.AppendLine("\n== Dossiers Rockstar Games ==");
            foreach (var d in DriveInfo.GetDrives())
                foreach (var rel in new[] { @"Program Files\Rockstar Games", @"Program Files (x86)\Rockstar Games", "Rockstar Games" })
                    try { var p = Path.Combine(d.Name, rel); if (Directory.Exists(p)) foreach (var s in Directory.GetDirectories(p)) sb.AppendLine(s); } catch { }
            sb.AppendLine("\n== Jeux reconnus ==");
            foreach (var o in Rockstar()) sb.AppendLine($"{o.Name}  ->  {o.Target}   (alias : {string.Join(" | ", o.Aliases ?? new List<string>())})");
            File.WriteAllText(Path.Combine(Paths.Data, "rockstar_diag.txt"), sb.ToString());
        }
        catch { }
    }

    /// <summary>Noms sous lesquels un jeu Rockstar peut figurer dans ma bibliothèque (le registre dit « GTAV », le jeu s'appelle « Grand Theft Auto V »).</summary>
    static List<string> RockstarAliases(string key, string dir)
    {
        var al = new List<string> { Path.GetFileName(dir.TrimEnd('\\', '/')) };
        var k = (key ?? "").Replace(" ", "").ToLowerInvariant();
        if (k.Contains("gtav") && k.Contains("enhanced")) { al.Add("Grand Theft Auto V Enhanced"); al.Add("Grand Theft Auto V"); al.Add("Grand Theft Auto 5"); al.Add("GTA V Enhanced"); al.Add("GTA V"); }
        else if (k.Contains("gtav") || k.Contains("grandtheftautov")) { al.Add("Grand Theft Auto V"); al.Add("Grand Theft Auto V Legacy"); al.Add("Grand Theft Auto 5"); al.Add("GTA V"); }
        else if (k.Contains("gtaiv") || k.Contains("grandtheftautoiv")) { al.Add("Grand Theft Auto IV"); al.Add("Grand Theft Auto IV: The Complete Edition"); }
        else if (k.Contains("rdr2") || k.Contains("reddeadredemption2")) al.Add("Red Dead Redemption 2");
        else if (k.Contains("rdr") || k.Contains("reddeadredemption")) al.Add("Red Dead Redemption");
        else if (k.Contains("mp3") || k.Contains("maxpayne3")) al.Add("Max Payne 3");
        else if (k.Contains("lanoire")) al.Add("L.A. Noire");
        else if (k.Contains("bully")) al.Add("Bully: Scholarship Edition");
        return al.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
    }

    static string amazonDb;
    /// <summary>Identifiant produit Amazon (amzn1.adg.product.…) du jeu installé dans <paramref name="dir"/>, lu dans GameInstallInfo.sqlite.</summary>
    static string AmazonId(string dir)
    {
        try
        {
            if (amazonDb == null)
            {
                var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Amazon Games", "Data", "Games", "Sql", "GameInstallInfo.sqlite");
                if (!File.Exists(f)) { amazonDb = ""; return null; }
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[fs.Length]; fs.Read(bytes, 0, bytes.Length);
                amazonDb = System.Text.Encoding.Latin1.GetString(bytes);
            }
            if (amazonDb.Length == 0) return null;
            var rx = new System.Text.RegularExpressions.Regex(@"amzn1\.adg\.product\.[0-9a-fA-F\-]{36}");
            int at = amazonDb.IndexOf(Leaf(dir), StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            string best = null; int dist = int.MaxValue;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(amazonDb))
            {
                int d = Math.Abs(m.Index - at);
                if (d < dist) { dist = d; best = m.Value; }
            }
            return dist < 1500 ? best : null;
        }
        catch { return null; }
    }

    /// <summary>Textes lisibles autour du dossier du jeu dans la base Amazon (titre du produit, éditeur…) : noms candidats pour retrouver le jeu dans Sanctuary.</summary>
    static List<string> AmazonTitles(string dir)
    {
        var res = new List<string>();
        try
        {
            if (string.IsNullOrEmpty(amazonDb)) return res;
            int at = amazonDb.IndexOf(Leaf(dir), StringComparison.OrdinalIgnoreCase);
            if (at < 0) return res;
            int from = Math.Max(0, at - 500), to = Math.Min(amazonDb.Length, at + 500);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(amazonDb.Substring(from, to - from), @"[\p{L}\p{N}][\p{L}\p{N} :'’&!\-\.™®]{4,80}"))
            {
                var t = m.Value.Trim();
                if (t.Contains("amzn1") || t.Contains("\\") || t.Contains(":\\") || t.All(c => char.IsDigit(c) || c == '.' || c == '-')) continue;
                if (!res.Contains(t)) res.Add(t);
            }
        }
        catch { }
        return res;
    }

    /// <summary>Dossiers des jeux installés par Nile : tout dossier existant cité dans un fichier installed.json de Nile ou de Heroic.</summary>
    static List<string> AmazonInstalledByNile()
    {
        var res = new List<string>();
        var appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void Walk(JsonNode n)
        {
            if (n is JsonObject o) { foreach (var kv in o) { if (kv.Value is JsonValue v && v.TryGetValue<string>(out var sv) && sv.Length > 3 && sv[1] == ':' && Directory.Exists(sv)) res.Add(sv.TrimEnd('\\')); else if (kv.Value != null) Walk(kv.Value); } }
            else if (n is JsonArray a) foreach (var x in a) if (x != null) Walk(x);
        }
        foreach (var r in NileRoots())
        {
            if (!Directory.Exists(r)) continue;
            foreach (var f in Directory.EnumerateFiles(r, "installed.json", SearchOption.AllDirectories))
                try { Walk(JsonNode.Parse(File.ReadAllText(f))); } catch { }
        }
        return res;
    }

    /// <summary>Dossiers où Nile / Heroic rangent leur configuration : emplacements connus, dossier de nile.exe, et tout dossier « nile » trouvé dans AppData / .config.</summary>
    public static string NileExe;                  // chemin de nile.exe (renseigné par Sanctuary)
    public static List<string> NileRoots(string nileExe = null)
    {
        nileExe ??= NileExe;
        var roots = new List<string>();
        var appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void Add(string d) { try { if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && !roots.Contains(d, StringComparer.OrdinalIgnoreCase)) roots.Add(d); } catch { } }
        Add(Path.Combine(appdata, "heroic")); Add(Path.Combine(appdata, "Heroic"));
        Add(Path.Combine(home, ".config", "nile")); Add(Path.Combine(home, ".config", "heroic"));
        Add(Path.Combine(appdata, "nile")); Add(Path.Combine(local, "nile"));
        if (!string.IsNullOrEmpty(nileExe)) Add(Path.GetDirectoryName(nileExe));
        foreach (var top in new[] { appdata, local, Path.Combine(home, ".config"), home })
        {
            try
            {
                if (!Directory.Exists(top)) continue;
                foreach (var d in Directory.EnumerateDirectories(top, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    if (Path.GetFileName(d).Equals("nile", StringComparison.OrdinalIgnoreCase)) Add(d);
            }
            catch { }
        }
        return roots;
    }

    /// <summary>Bibliothèque Amazon Games lue chez Heroic ou Nile (library.json) : tous les jeux possédés, avec leur titre, installés ou non.</summary>
    static void AmazonFromNile(List<(string Label, string Target)> res)
    {
        try
        {
            var roots = NileRoots();
            var known = res.Select(x => x.Target).ToHashSet();
            var idRx = new System.Text.RegularExpressions.Regex(@"^amzn1\.adg\.product\.[0-9a-fA-F\-]{36}$");
            void Walk(System.Text.Json.Nodes.JsonNode n, string idHint, string titleHint)
            {
                if (n is System.Text.Json.Nodes.JsonObject o)
                {
                    string id = idHint, title = titleHint;
                    foreach (var kv in o)
                        if (kv.Value is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var sv))
                        {
                            if (idRx.IsMatch(sv) && (kv.Key.Equals("id", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("product", StringComparison.OrdinalIgnoreCase) || id == null)) id = sv;
                            if (kv.Key.Equals("title", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("productTitle", StringComparison.OrdinalIgnoreCase)) title = sv;
                        }
                    if (id != null && title != null && !MainWindow.IsJunkName(title))
                    {
                        var target = "amazon-games://play/" + id;
                        if (!known.Contains(target)) { known.Add(target); res.Add((title.Trim(), target)); }
                    }
                    foreach (var kv in o) if (kv.Value != null) Walk(kv.Value, id, title);
                }
                else if (n is System.Text.Json.Nodes.JsonArray a) foreach (var x in a) if (x != null) Walk(x, null, null);
            }
            foreach (var r in roots)
                foreach (var f in Directory.EnumerateFiles(r, "*.json", SearchOption.AllDirectories))
                {
                    var fname = Path.GetFileName(f).ToLowerInvariant();
                    if (fname.Contains("user") || fname.Contains("token") || fname.Contains("auth") || fname.Contains("cred")) continue;        // jamais les fichiers de connexion
                    try
                    {
                        var fi = new FileInfo(f); if (fi.Length < 20 || fi.Length > 50_000_000) continue;
                        var root = JsonNode.Parse(File.ReadAllText(f));
                        // format de Nile : [{ "id": …, "product": { "id": "<identifiant du jeu>", "title": "<nom>" } }, …] — l'identifiant n'est pas toujours de la forme amzn1.adg.product…
                        if (root is JsonArray list)
                            foreach (var e in list)
                                if (e is JsonObject eo && eo["product"] is JsonObject po)
                                {
                                    var pid = po["id"]?.ToString(); var pt = po["title"]?.ToString();
                                    if (string.IsNullOrWhiteSpace(pid) || string.IsNullOrWhiteSpace(pt) || MainWindow.IsJunkName(pt)) continue;
                                    var target = "amazon-games://play/" + pid;
                                    if (known.Add(target)) res.Add((pt.Trim(), target));
                                }
                        Walk(root, null, null);
                    }
                    catch { }
                }
        }
        catch { }
    }

    /// <summary>Complète la liste avec les jeux trouvés dans les fichiers texte/JSON de l'application Amazon Games (catalogue de ma bibliothèque).</summary>
    static void AmazonFromJson(string root, List<(string Label, string Target)> res)
    {
        try
        {
            var known = res.Select(x => x.Target).ToHashSet();
            var idRx = new System.Text.RegularExpressions.Regex(@"amzn1\.adg\.product\.[0-9a-fA-F\-]{36}");
            var titleRx = new System.Text.RegularExpressions.Regex("\"(?:ProductTitle|productTitle|title|Title|name|Name)\"\\s*:\\s*\"([^\"]{2,80})\"");
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".sqlite" or ".dll" or ".exe" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".ico" or ".log") continue;
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Length > 30_000_000 || fi.Length < 60) continue;
                    string text;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, System.Text.Encoding.UTF8)) text = sr.ReadToEnd();
                    foreach (System.Text.RegularExpressions.Match m in idRx.Matches(text))
                    {
                        var target = "amazon-games://play/" + m.Value;
                        if (known.Contains(target)) continue;
                        int from = Math.Max(0, m.Index - 800), to = Math.Min(text.Length, m.Index + 800);
                        string best = null; int dist = int.MaxValue;
                        foreach (System.Text.RegularExpressions.Match t in titleRx.Matches(text.Substring(from, to - from)))
                        {
                            var v = t.Groups[1].Value.Trim();
                            if (v.Contains("amzn1") || v.StartsWith("http") || v.Contains("\\")) continue;
                            int d = Math.Abs(from + t.Index - m.Index);
                            if (d < dist) { dist = d; best = v; }
                        }
                        if (best == null || MainWindow.IsJunkName(best)) continue;
                        known.Add(target);
                        res.Add((best, target));
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>Lit les bases SQLite d'Amazon Games : toute ligne qui contient un identifiant « amzn1.adg.product… » donne un jeu ; le titre vient de la colonne Title/Name de la même ligne.</summary>
    static List<(string Label, string Target)> AmazonFromSqlite(string data)
    {
        var res = new List<(string Label, string Target)>();
        var seen = new Dictionary<string, int>();
        var idRx = new System.Text.RegularExpressions.Regex(@"amzn1\.adg\.product\.[0-9a-fA-F\-]{36}");
        foreach (var f in Directory.EnumerateFiles(data, "*.sqlite", SearchOption.AllDirectories))
        {
            string tmp = Path.Combine(Path.GetTempPath(), "rawgame_amz_" + Guid.NewGuid().ToString("N") + ".sqlite");
            try
            {
                File.Copy(f, tmp, true);                       // copie : la base est ouverte par l'application Amazon
                using var cn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                cn.Open();
                var tables = new List<string>();
                using (var c = cn.CreateCommand())
                {
                    c.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
                    using var r = c.ExecuteReader(); while (r.Read()) tables.Add(r.GetString(0));
                }
                foreach (var t in tables)
                {
                    using var c = cn.CreateCommand();
                    c.CommandText = $"SELECT * FROM \"{t.Replace("\"", "")}\"";
                    using var r = c.ExecuteReader();
                    var names = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToList();
                    while (r.Read())
                    {
                        string id = null; string title = null; string any = null;
                        for (int i = 0; i < r.FieldCount; i++)
                        {
                            if (r.IsDBNull(i) || r.GetFieldType(i) != typeof(string)) continue;
                            var v = r.GetString(i);
                            var m = idRx.Match(v);
                            if (m.Success && id == null) id = m.Value;
                            var nm = names[i];
                            if (title == null && v.Length >= 2 && !v.Contains("amzn1") && !v.Contains(":\\") && !v.StartsWith("http")
                                && (nm.Contains("Title", StringComparison.OrdinalIgnoreCase) || nm.Equals("Name", StringComparison.OrdinalIgnoreCase) || nm.Contains("ProductName", StringComparison.OrdinalIgnoreCase)))
                                title = v;
                            if (any == null && v.Length >= 3 && v.Contains(' ') && !System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}") && !v.Contains("amzn1") && !v.Contains("\\") && !v.StartsWith("http")) any = v;
                        }
                        if (id == null) continue;
                        title ??= any;
                        if (title == null) continue;
                        if (seen.ContainsKey(id)) continue;
                        seen[id] = res.Count;
                        res.Add((title.Trim(), "amazon-games://play/" + id));
                    }
                }
            }
            catch { }
            finally { try { File.Delete(tmp); } catch { } }
        }
        return res.Where(x => !MainWindow.IsJunkName(x.Label)).OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Tous les jeux connus de l'application Amazon Games (installés ou non) : identifiants relevés dans ses bases locales, avec le titre lu à côté. Sert au choix manuel d'un lien.</summary>
    public static List<(string Label, string Target)> AmazonAll()
    {
        var res = new List<(string Label, string Target)>();
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Amazon Games", "Data");
            if (!Directory.Exists(data)) return res;
            res = AmazonFromSqlite(data);              // lecture propre des bases : vrais titres
            AmazonFromNile(res);                       // bibliothèque complète exportée par Heroic / Nile (noms de tous les jeux)
            AmazonFromJson(Path.GetDirectoryName(data), res);      // caches JSON de l'application : jeux possédés mais non installés
            if (res.Count > 0) return res.OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
            var seen = new HashSet<string>();
            var idRx = new System.Text.RegularExpressions.Regex(@"amzn1\.adg\.product\.[0-9a-fA-F\-]{36}");
            var txtRx = new System.Text.RegularExpressions.Regex(@"[\p{L}\p{N}][\p{L}\p{N} :'’&!\-\.™®,]{3,80}");
            foreach (var f in Directory.EnumerateFiles(data, "*.sqlite", SearchOption.AllDirectories))
            {
                string text;
                try
                {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = new byte[fs.Length]; fs.Read(bytes, 0, bytes.Length);
                    text = System.Text.Encoding.UTF8.GetString(bytes);
                }
                catch { continue; }
                foreach (System.Text.RegularExpressions.Match m in idRx.Matches(text))
                {
                    if (!seen.Add(m.Value)) continue;
                    int from = Math.Max(0, m.Index - 400), to = Math.Min(text.Length, m.Index + 600);
                    string best = null;
                    foreach (System.Text.RegularExpressions.Match t in txtRx.Matches(text.Substring(from, to - from)))
                    {
                        var v = t.Value.Trim();
                        if (v.Contains("amzn1") || v.Contains("\\") || v.Contains("http") || v.All(c => char.IsDigit(c) || c == '.' || c == '-') || v.Length < 4) continue;
                        if (!v.Any(char.IsLetter)) continue;
                        if (best == null || (v.Contains(' ') && !best.Contains(' ')) || (v.Contains(' ') == best.Contains(' ') && Math.Abs(v.Length - 20) < Math.Abs(best.Length - 20))) best = v;
                    }
                    if (best == null || !best.Any(char.IsLetter)) continue;          // pas de titre lisible : on ne propose pas une suite de chiffres
                    res.Add((best + "  (" + m.Value.Substring(m.Value.Length - 6) + ")", "amazon-games://play/" + m.Value));
                }
            }
        }
        catch { }
        return res;
    }

    // Amazon Games : <dossier bibliothèque>\<jeu>\fuel.json  (Main.Command = exécutable)
    static IEnumerable<LaunchOption> Amazon()
    {
        amazonDb = null;                                        // relire la base : un jeu vient peut-être d'être installé
        var roots = new List<string>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType != DriveType.CDRom))
            roots.Add(Path.Combine(d.RootDirectory.FullName, "Amazon Games", "Library"));
        var dirs = new List<string>();
        foreach (var root in roots.Where(Directory.Exists)) dirs.AddRange(Directory.GetDirectories(root));
        // dossier d'installation personnalisé : chemins relevés dans la base de l'application Amazon Games
        try
        {
            AmazonId("\\");                                   // charge la base
            if (!string.IsNullOrEmpty(amazonDb))
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(amazonDb, @"[A-Za-z]:\\[^\x00-\x1f""<>|?*]{3,200}"))
                {
                    var p = m.Value.TrimEnd('\\', ' ');
                    for (int i = 0; i < 2 && p.Length > 3; i++, p = Path.GetDirectoryName(p) ?? "")
                        if (p.Length > 3 && Directory.Exists(p) && File.Exists(Path.Combine(p, "fuel.json"))) { if (!dirs.Contains(p, StringComparer.OrdinalIgnoreCase)) dirs.Add(p); break; }
                }
        }
        catch { }
        // jeux installés par Nile (installed.json) : dossier d'installation de chaque jeu, sans besoin de l'application Amazon Games
        try { foreach (var d in AmazonInstalledByNile()) if (!dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d); } catch { }
        // registre Windows : Amazon Games y inscrit chaque jeu installé (clé « AmazonGames/<titre> ») avec son vrai titre et son dossier
        var regTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var un = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (un == null) continue;
                    foreach (var kn in un.GetSubKeyNames().Where(n => n.StartsWith("AmazonGames", StringComparison.OrdinalIgnoreCase)))
                    {
                        using var k = un.OpenSubKey(kn);
                        var loc = (k?.GetValue("InstallLocation") as string)?.Trim().TrimEnd('\\');
                        var title = (k?.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrEmpty(loc) || !Directory.Exists(loc)) continue;
                        if (!dirs.Contains(loc, StringComparer.OrdinalIgnoreCase)) dirs.Add(loc);
                        if (!string.IsNullOrEmpty(title)) regTitle[loc] = title;
                    }
                }
                catch { }
            }
        // titres de ma bibliothèque Amazon (Nile / bases locales) par identifiant : le jeu installé prend son vrai nom et se relie tout seul à Sanctuary
        var titleById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var a in AmazonAll())
            {
                var id0 = a.Target.Substring(a.Target.LastIndexOf('/') + 1);
                var t0 = System.Text.RegularExpressions.Regex.Replace(a.Label, @"\s*\([0-9a-fA-F\-]{6}\)\s*$", "").Trim();
                if (t0.Length > 0) titleById[id0] = t0;
            }
        }
        catch { }
        foreach (var dir in dirs)
        {
            string exe = null;
            var fuel = Path.Combine(dir, "fuel.json");
            try
            {
                if (File.Exists(fuel))
                {
                    var cmd = JsonNode.Parse(File.ReadAllText(fuel))?["Main"]?["Command"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(cmd) && File.Exists(Path.Combine(dir, cmd))) exe = Path.Combine(dir, cmd);
                }
            }
            catch { }
            exe ??= MainExe(dir);                              // sans fuel.json lisible : l'exécutable principal du dossier
            if (exe == null) continue;
            var id = AmazonId(dir);
            if (MainWindow.IsJunkName(Leaf(dir)) || (regTitle.TryGetValue(dir, out var jt) && MainWindow.IsJunkName(jt))) continue;
            var titles = AmazonTitles(dir);
            if (regTitle.TryGetValue(dir, out var rt)) titles.Insert(0, rt);
            // lancement par Amazon Games (ouvre l'application, puis le jeu) ; à défaut l'exécutable directement
            var name = regTitle.TryGetValue(dir, out var rn) ? rn : Leaf(dir);
            if (id != null && titleById.TryGetValue(id, out var nt)) { titles.Insert(0, nt); if (!regTitle.ContainsKey(dir)) name = nt; }
            if (titles.Count > 0 && !titles.Contains(Leaf(dir))) titles.Add(Leaf(dir));
            yield return id != null
                ? new LaunchOption { Store = "Amazon", Name = name, Target = "amazon-games://play/" + id, Aliases = titles }
                : new LaunchOption { Store = "Amazon", Name = name, Target = exe, WorkDir = Path.GetDirectoryName(exe), Aliases = titles };
        }
    }

    // Xbox PC / Game Pass : applications installées dans …\XboxGames\<jeu>\Content ; lancement par shell:AppsFolder\<PackageFamilyName>!<AppId>
    /// <summary>« PackageFamilyName!AppId » → nom affiché (Get-StartApps).</summary>
    static Dictionary<string, string> StartAppNames()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var psi = new ProcessStartInfo("powershell", "-NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-StartApps | ForEach-Object { $_.AppID + '|' + $_.Name }\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
            using var p = Process.Start(psi);
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(20000);
            foreach (var line in o.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var a = line.Trim().Split('|', 2); if (a.Length == 2 && a[0].Contains('!')) d[a[0]] = a[1]; }
        }
        catch { }
        return d;
    }

    static List<LaunchOption> xboxCache; static int xboxEmpty;

    /// <summary>Jeux Xbox installés. PowerShell répond parfois « rien » (lecture simultanée, lenteur) : on réessaie une fois, puis on garde le dernier résultat non vide tant que ça ne se répète pas 4 fois (sinon le bouton JOUER repassait à INSTALLER).</summary>
    static IEnumerable<LaunchOption> Xbox()
    {
        List<LaunchOption> l = null;
        try { l = XboxScanOnce().ToList(); } catch { }
        if (l == null || l.Count == 0) { Thread.Sleep(1500); try { l = XboxScanOnce().ToList(); } catch { } }
        if (l != null && l.Count > 0) { xboxCache = l; xboxEmpty = 0; return l; }
        xboxEmpty++;
        if (xboxCache != null && xboxEmpty < 4) return xboxCache;
        xboxCache = null; return new List<LaunchOption>();
    }

    /// <summary>Jeux Xbox / Game Pass installés, lus dans le registre (dépôt des paquets Windows) : rapide, sans PowerShell ni droits administrateur.</summary>
    static List<(string pfn, string loc)> XboxFromRegistry()
    {
        var res = new List<(string pfn, string loc)>();
        using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        if (k == null) return res;
        foreach (var name in k.GetSubKeyNames())
        {
            try
            {
                var parts = name.Split('_');          // Editeur.Jeu_1.2.3.4_x64__8wekyb3d8bbwe
                if (parts.Length < 5 || parts[3].Length > 0) continue;          // paquets de ressources ignorés
                using var sk = k.OpenSubKey(name);
                var loc = sk?.GetValue("PackageRootFolder") as string;
                if (string.IsNullOrWhiteSpace(loc)) continue;
                bool xg = loc.IndexOf("XboxGames", StringComparison.OrdinalIgnoreCase) >= 0;
                bool game = xg || (loc.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(Path.Combine(loc, "MicrosoftGame.config")));
                if (game) res.Add((parts[0] + "_" + parts[^1], loc));
            }
            catch { }
        }
        return res;
    }

    static IEnumerable<LaunchOption> XboxScanOnce()
    {
        Dictionary<string, string> startApps = null;
        var psi = new ProcessStartInfo("powershell", "-NoProfile -NonInteractive -Command \"Get-AppxPackage | Where-Object { $_.InstallLocation -like '*XboxGames*' -or ($_.InstallLocation -like '*WindowsApps*' -and -not $_.IsFramework -and (Test-Path (Join-Path $_.InstallLocation 'MicrosoftGame.config'))) } | ForEach-Object { $_.PackageFamilyName + '|' + $_.InstallLocation }\"")
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        var items = new List<(string pfn, string loc)>(); var seenPfn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var p = Process.Start(psi);
            var rd = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } }          // PowerShell trop lent : on se rabat sur le registre ci-dessous
            string output = ""; try { if (rd.Wait(3000)) output = rd.Result; } catch { }
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split('|', 2);
                if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1])) continue;
                if (seenPfn.Add(parts[0])) items.Add((parts[0], parts[1]));
            }
        }
        catch { }
        try { foreach (var it in XboxFromRegistry()) if (seenPfn.Add(it.pfn)) items.Add(it); } catch { }          // registre des paquets installés : complète (ou remplace) la liste de PowerShell
        foreach (var (pfn, loc) in items)
        {
            string appId = "Game";
            try
            {
                var manifest = Path.Combine(loc, "AppxManifest.xml");
                if (File.Exists(manifest))
                {
                    var doc = XDocument.Load(manifest);
                    appId = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Application")?.Attribute("Id")?.Value ?? appId;
                }
            }
            catch { }
            string game = null;
            try      // nom affiché du jeu, lu dans MicrosoftGame.config (jeux Game Pass du Microsoft Store, hors dossier XboxGames)
            {
                var cfgFile = Path.Combine(loc, "MicrosoftGame.config");
                if (File.Exists(cfgFile))
                {
                    var dn = XDocument.Load(cfgFile).Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals")?.Attribute("DefaultDisplayName")?.Value;
                    if (!string.IsNullOrWhiteSpace(dn) && !dn.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) game = dn.Trim();
                }
            }
            catch { }
            if (game == null)          // nom affiché dans le menu Démarrer (jeux dont le nom est une ressource ms-resource)
            {
                startApps ??= StartAppNames();
                if (startApps.TryGetValue(pfn + "!" + appId, out var sn) && !string.IsNullOrWhiteSpace(sn)) game = sn.Trim();
            }
            if (game == null)
            {
                game = Leaf(Path.GetDirectoryName(loc.TrimEnd('\\', '/')));          // …\XboxGames\<jeu>\Content
                if (string.IsNullOrWhiteSpace(game) || game.Equals("XboxGames", StringComparison.OrdinalIgnoreCase)) game = Leaf(loc);
                if (loc.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;          // nom introuvable : on n'ajoute pas un nom technique
            }
            yield return new LaunchOption { Store = "Xbox", Name = game, Target = $"shell:AppsFolder\\{pfn}!{appId}" };
        }
    }
}
