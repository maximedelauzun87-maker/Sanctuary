using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Meta Quest 3 : lecture des jeux installés sur le casque par ADB (mode développeur), rangés dans la collection « Meta Quest 3 ».</summary>
public partial class MainWindow
{
    static string QuestAdbDir => Path.Combine(Paths.Data, "adb");
    static string QuestNamesFile => Path.Combine(Paths.Data, "quest_names.txt");          // « paquet=Nom du jeu » : noms écrits à la main pour les paquets non reconnus
    static string QuestResolvedFile => Path.Combine(Paths.Data, "quest_resolved.json");
    bool questBusy;

    /// <summary>Ajoute les jeux à la bibliothèque (« Pas joué », sauf jeux retirés à la main) et à la collection « Meta Quest 3 » ; renvoie le nombre ajouté à la bibliothèque.</summary>
    int QuestAddToLibrary(List<Game> games)
    {
        var uniq = games.GroupBy(g => g.Id).Select(x => x.First()).ToList(); games.Clear(); games.AddRange(uniq);
        int added = 0;
        lock (lib.Lock)
        {
            var libByName = new Dictionary<string, Game>(); foreach (var lg in lib.Games.Values) libByName.TryAdd(NormName(lg.Name), lg);
            var excl = ExcludedSet();
            for (int i = 0; i < games.Count; i++)
            {
                var qg = games[i];
                if (lib.Games.ContainsKey(qg.Id.ToString())) continue;
                if (libByName.TryGetValue(NormName(qg.Name), out var same)) { games[i] = same; continue; }
                if (excl.Contains(NormName(qg.Name))) continue;
                var ng = qg.CloneForLibrary(); ng.Status = "owned"; ng.Added = Fr.Now + added; lib.Games[ng.Id.ToString()] = ng; libByName[NormName(ng.Name)] = ng; added++;
            }
        }
        if (added > 0) lib.Save();
        if (games.Count > 0)
        {
            var col = NewCollection("Meta Quest 3");
            if (col != null) { BulkAddToCollection(col, games); platKeyMap = null; BuildColList(); RefreshLibrary(); }
        }
        return added;
    }

    /// <summary>Liste collée par l'utilisateur (un titre par ligne) : chaque titre est cherché chez IGDB (version Quest de préférence) puis ajouté.</summary>
    async void QuestPaste_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (FindName("QuestPasteBox") is not TextBox tb) return;
            var rawLines = tb.Text.Replace("\r", "").Split('\n').Select(x => x.Trim().TrimStart('-', '•', '*', ' ')).Where(x => x.Length >= 1).ToList();
            List<string> picked;
            var statusWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Acheté", "Remboursé", "Annulé", "Bought", "Purchased", "Refunded" };
            if (rawLines.Any(statusWords.Contains))          // page « Mes achats » de Meta copiée en entier : le titre est la ligne juste avant « Acheté »
            {
                picked = new List<string>();
                for (int li = 1; li < rawLines.Count; li++) if (statusWords.Contains(rawLines[li]) && !statusWords.Contains(rawLines[li - 1])) picked.Add(rawLines[li - 1]);
            }
            else picked = rawLines;
            var names = picked.Where(x => x.Length >= 2 && !x.Contains('€')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count == 0) { QuestSay("Colle d'abord ta liste (un jeu par ligne)."); return; }
            if (!igdb.HasIgdb) { QuestSay("✖ Les identifiants IGDB sont nécessaires pour trouver les jaquettes."); return; }
            QuestSay($"Recherche de {names.Count} jeux…");
            var found = new Game[names.Count];
            var gate = new SemaphoreSlim(3);
            await Task.WhenAll(names.Select(async (title, i) =>
            {
                await gate.WaitAsync();
                try
                {
                    var (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "");
                    var n = NormName(title);
                    bool Quest(Game g) => (g.Platforms ?? new()).Any(p => p != null && (p.Contains("Quest", StringComparison.OrdinalIgnoreCase) || p.Contains("Oculus", StringComparison.OrdinalIgnoreCase)));
                    found[i] = res.FirstOrDefault(g => NormName(g.Name) == n && Quest(g)) ?? res.FirstOrDefault(g => NormName(g.Name) == n) ?? res.FirstOrDefault(g => { var gn = NormName(g.Name); return gn.Length >= 4 && n.Length >= 4 && (gn.Contains(n) || n.Contains(gn)) && Quest(g); });
                }
                catch { }
                finally { gate.Release(); }
            }));
            var games = new List<Game>(); var miss = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                if (found[i] != null) games.Add(found[i]);
                else { var id = LocalId(names[i] + "|quest"); games.Add(new Game { Id = id, Name = names[i], Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "Meta Quest 3" } }); miss.Add(names[i]); }          // inconnu d'IGDB : fiche locale sans jaquette
            }
            int added = QuestAddToLibrary(games);
            LogAdd($"Quest (liste collée) : {games.Count} jeux, {added} ajoutés à la bibliothèque" + (miss.Count > 0 ? " ; sans fiche IGDB : " + string.Join(", ", miss) : "") + ".");
            QuestSay($"✔ {games.Count} jeux dans « Meta Quest 3 »" + (miss.Count > 0 ? $" · {miss.Count} sans fiche IGDB (ajoutés sans jaquette : voir le Journal)." : "."));
        }
        catch (Exception ex) { LogAdd("Quest (liste collée) : " + ex.Message); QuestSay("✖ " + ex.Message); }
    }

    static string FindAdb()
    {
        var c = new List<string> { Path.Combine(QuestAdbDir, "platform-tools", "adb.exe") };
        try
        {
            var la = Environment.GetEnvironmentVariable("LOCALAPPDATA"); if (!string.IsNullOrEmpty(la)) c.Add(Path.Combine(la, "Android", "Sdk", "platform-tools", "adb.exe"));
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
                if (!string.IsNullOrEmpty(pf)) { c.Add(Path.Combine(pf, "Meta Quest Developer Hub", "resources", "bin", "adb.exe")); c.Add(Path.Combine(pf, "Android", "platform-tools", "adb.exe")); }
            c.Add(@"C:\platform-tools\adb.exe"); c.Add(@"C:\adb\adb.exe");
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)) { try { c.Add(Path.Combine(d.Trim(), "adb.exe")); } catch { } }
        }
        catch { }
        return c.FirstOrDefault(File.Exists);
    }

    static async Task<string> AdbRun(string adb, string args, int ms = 20000)
    {
        var psi = new ProcessStartInfo(adb, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi);
        var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(ms);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return ""; }
        return (await so) + (await se.ContinueWith(t => t.Result.Contains("daemon") ? "" : t.Result));
    }

    void QuestSay(string text) { try { if (FindName("QuestLabel") is TextBlock tb) tb.Text = text; } catch { } }

    async void QuestInstallAdb_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            QuestSay("Téléchargement d'ADB (outils Android officiels de Google)…");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_platform_tools.zip");
            await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync("https://dl.google.com/android/repository/platform-tools-latest-windows.zip"));
            Directory.CreateDirectory(QuestAdbDir);
            await Task.Run(() => ZipFile.ExtractToDirectory(tmp, QuestAdbDir, true));
            try { File.Delete(tmp); } catch { }
            QuestSay(FindAdb() != null ? "✔ ADB installé. Branche le casque, accepte le débogage USB dedans, puis clique sur « Lire mon casque »." : "✖ ADB téléchargé mais introuvable.");
        }
        catch (Exception ex) { QuestSay("✖ Téléchargement impossible : " + ex.Message); }
    }

    void QuestOpenMeta_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.meta.com/my/orders/?order_type=digital_products&timeFilter=ALL_TIME");

    async void QuestScan_Click(object sender, RoutedEventArgs e) => await QuestScanAsync(false);

    /// <summary>Lecture automatique au démarrage : seulement si ADB est déjà là et un casque autorisé branché.</summary>
    internal async Task QuestAutoAsync()
    {
        try
        {
            var mark = Path.Combine(Paths.Data, "quest_scan.ok");
            if (FindAdb() == null) return;
            if (File.Exists(mark) && (DateTime.Now - File.GetLastWriteTime(mark)).TotalHours < 6) return;
            await QuestScanAsync(true);
        }
        catch { }
    }

    static string QuestHumanize(string seg)
    {
        var s = Regex.Replace(seg ?? "", @"([a-z])([A-Z])", "$1 $2");
        s = Regex.Replace(s, @"([A-Za-z])(\d)", "$1 $2").Replace('_', ' ').Replace('-', ' ');
        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "vr", "quest", "oculus", "android", "app", "game", "games", "mobile", "playstore", "unity", "meta", "release", "prod" };
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !drop.Contains(w))).Trim();
    }

    async Task QuestScanAsync(bool quiet)
    {
        if (questBusy) return; questBusy = true;
        try
        {
            var adb = FindAdb();
            if (adb == null) { if (!quiet) QuestSay("✖ ADB introuvable : clique sur « Installer ADB »."); return; }
            if (!quiet) QuestSay("Recherche du casque…");
            var dev = await AdbRun(adb, "devices");
            string serial = null; bool unauthorized = false;
            foreach (var line in dev.Split('\n').Skip(1))
            {
                var parts = line.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries); if (parts.Length < 2) continue;
                if (parts[1] == "unauthorized") { unauthorized = true; continue; }
                if (parts[1] != "device") continue;
                var model = (await AdbRun(adb, $"-s {parts[0]} shell getprop ro.product.model")).Trim().ToLowerInvariant();
                var manu = (await AdbRun(adb, $"-s {parts[0]} shell getprop ro.product.manufacturer")).Trim().ToLowerInvariant();
                if (model.Contains("quest") || manu.Contains("oculus") || manu.Contains("meta")) { serial = parts[0]; break; }
            }
            if (serial == null)
            {
                if (unauthorized) { LogAdd("Quest : casque non autorisé : mets le casque et accepte « Autoriser le débogage USB »."); if (!quiet) QuestSay("✖ Casque non autorisé : mets-le et accepte « Autoriser le débogage USB » (coche « Toujours autoriser »)."); }
                else if (!quiet) QuestSay("✖ Aucun casque détecté : branche-le en USB, active le mode développeur (app Meta Horizon sur le téléphone > Paramètres du casque > Mode développeur) et allume-le.");
                return;
            }
            var raw = await AdbRun(adb, $"-s {serial} shell pm list packages -3");
            var skip = new[] { "com.oculus.", "com.meta.", "com.facebook.", "com.android.", "android.", "com.qualcomm", "com.google.", "horizonos.", "com.samsung." };
            var pkgs = raw.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("package:")).Select(l => l.Substring(8).Trim()).Where(p => p.Length > 0 && !skip.Any(s => p.StartsWith(s, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
            LogAdd("Quest : " + pkgs.Count + " application(s) installée(s) sur le casque : " + string.Join(", ", pkgs.Take(80)));
            if (pkgs.Count == 0) { if (!quiet) QuestSay("Casque trouvé, mais aucune application tierce installée."); return; }
            if (!quiet) QuestSay($"{pkgs.Count} applications lues, recherche des titres…");

            var manual = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { if (File.Exists(QuestNamesFile)) foreach (var l in File.ReadAllLines(QuestNamesFile)) { var i = l.IndexOf('='); if (i > 0 && !l.TrimStart().StartsWith("#")) manual[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch { }
            var resolved = Json.Read<Dictionary<string, string>>(QuestResolvedFile) ?? new();
            var games = new List<Game>(); var unknown = new List<string>();
            foreach (var pkg in pkgs)
            {
                string name = manual.TryGetValue(pkg, out var mn) && mn.Length > 0 ? mn : resolved.TryGetValue(pkg, out var rn) ? rn : null;
                Game hit = null;
                if (igdb.HasIgdb)
                {
                    var segs = pkg.Split('.').Skip(1).ToList();
                    var cands = new List<string>();
                    if (name != null) cands.Add(name);
                    else
                    {
                        if (segs.Count > 0) cands.Add(QuestHumanize(segs[^1]));
                        if (segs.Count > 1) cands.Add(QuestHumanize(segs[^2]) + " " + QuestHumanize(segs[^1]));
                    }
                    foreach (var cand in cands.Where(x => x.Length >= 3).Distinct())
                    {
                        try
                        {
                            var (res, _, _) = await igdb.SearchAsync(cand, 1, "-added", "", "");
                            var n = NormName(cand);
                            hit = res.FirstOrDefault(g => NormName(g.Name) == n && (name != null || (g.Platforms ?? new()).Any(p => p != null && (p.Contains("Quest", StringComparison.OrdinalIgnoreCase) || p.Contains("Oculus", StringComparison.OrdinalIgnoreCase) || p.Contains("Meta", StringComparison.OrdinalIgnoreCase)))));
                            if (hit != null) { resolved[pkg] = hit.Name; break; }
                        }
                        catch { }
                    }
                }
                if (hit == null && name != null) { var id = LocalId(name + "|quest"); hit = new Game { Id = id, Name = name, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "Meta Quest 3" } }; }          // nom écrit à la main : fiche locale si IGDB ne le connaît pas
                if (hit != null) games.Add(hit); else unknown.Add(pkg);
            }
            try { Json.Write(QuestResolvedFile, resolved); } catch { }
            if (unknown.Count > 0) LogAdd("Quest : " + unknown.Count + " paquet(s) non reconnu(s). Pour les nommer, écris une ligne « paquet=Nom du jeu » dans quest_names.txt (dossier de données de Sanctuary) : " + string.Join(", ", unknown));
            int added = QuestAddToLibrary(games);
            LogAdd($"Quest : {games.Count} jeu(x) dans la collection « Meta Quest 3 » ({added} ajouté(s) à la bibliothèque) : " + string.Join(", ", games.Select(g => g.Name)));
            try { File.WriteAllText(Path.Combine(Paths.Data, "quest_scan.ok"), DateTime.Now.ToString("s")); } catch { }
            if (!quiet) QuestSay($"✔ {games.Count} jeux dans « Meta Quest 3 »" + (unknown.Count > 0 ? $" · {unknown.Count} non reconnus (voir le Journal)." : "."));
        }
        catch (Exception ex) { LogAdd("Quest : erreur — " + ex.Message); if (!quiet) QuestSay("✖ " + ex.Message); }
        finally { questBusy = false; }
    }
}
