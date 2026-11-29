using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>INSTALLER un jeu STOVE : ouvre sa page dans STOVE (session déjà connectée) et clique sur le bouton d'installation.</summary>
public partial class MainWindow
{
    static string StoveGamesFile => Path.Combine(Paths.Data, "stove_games.json");

    /// <summary>Mémorise la page STOVE de chaque jeu lu (nom → adresse) pour pouvoir l'installer plus tard.</summary>
    void SaveStoveUrls(IEnumerable<StoveGames.OwnedGame> games)
    {
        try
        {
            var map = Json.Read<Dictionary<string, string>>(StoveGamesFile) ?? new();
            foreach (var g in games) if (!string.IsNullOrWhiteSpace(g.Nom) && !string.IsNullOrWhiteSpace(g.Url)) map[g.Nom.Trim()] = g.Url;
            Json.Write(StoveGamesFile, map);
        }
        catch { }
    }


    static string StoveIdsFile => Path.Combine(Paths.Data, "stove_ids.json");

    /// <summary>Mémorise nom → identifiant de lancement STOVE (sgup://run/ID).</summary>
    void SaveStoveIds(IEnumerable<StoveGames.ApiGame> games)
    {
        try
        {
            var map = Json.Read<Dictionary<string, string>>(StoveIdsFile) ?? new();
            foreach (var g in games) if (!string.IsNullOrWhiteSpace(g.Name) && !string.IsNullOrWhiteSpace(g.GameId)) map[NormName(g.Name)] = g.GameId;
            Json.Write(StoveIdsFile, map);
        }
        catch { }
    }

    internal static string StoveIdOf(Game g)
    {
        try { var m = Json.Read<Dictionary<string, string>>(StoveIdsFile); if (m != null && m.TryGetValue(NormName(g.Name), out var id) && !string.IsNullOrWhiteSpace(id)) return id; } catch { }
        return null;
    }

    /// <summary>Retrouve le client (launcher) STOVE installé : protocole d'URL enregistré, liste des programmes, dossiers usuels.</summary>
    internal static string FindStoveClient()
    {
        var skip = new Regex(@"unins|crash|update|setup|installer|helper|report", RegexOptions.IgnoreCase);
        string FromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            var m = Regex.Match(cmd.Trim(), "^\"([^\"]+\\.exe)\"|^(\\S+\\.exe)", RegexOptions.IgnoreCase);
            var p = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
            return p != null && File.Exists(p) ? p : null;
        }
        try   // 1) protocole d'URL du launcher (stove://…)
        {
            using var cr = Microsoft.Win32.Registry.ClassesRoot;
            foreach (var name in cr.GetSubKeyNames())
            {
                if (name.Length > 24 || name.StartsWith(".") || !name.Contains("stove", StringComparison.OrdinalIgnoreCase)) continue;
                using var k = cr.OpenSubKey(name); if (k?.GetValue("URL Protocol") == null) continue;
                using var c = k.OpenSubKey(@"shell\open\command");
                var exe = FromCommand(c?.GetValue("") as string); if (exe != null) return exe;
            }
        }
        catch { }
        try   // 2) liste des programmes installés
        {
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(path); if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(sub);
                        var dn = k?.GetValue("DisplayName") as string ?? "";
                        if (!Regex.IsMatch(dn, @"^\s*(stove|smilegate)(\s+(client|launcher))?\s*$", RegexOptions.IgnoreCase)) continue;
                        var icon = (k.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim('"');
                        if (File.Exists(icon) && !skip.IsMatch(Path.GetFileName(icon))) return icon;
                        var loc = k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc))
                        {
                            var exe = Directory.GetFiles(loc, "*.exe", SearchOption.TopDirectoryOnly).Where(f => Path.GetFileName(f).Contains("stove", StringComparison.OrdinalIgnoreCase) && !skip.IsMatch(Path.GetFileName(f))).FirstOrDefault();
                            if (exe != null) return exe;
                        }
                    }
                }
        }
        catch { }
        try   // 3) dossiers habituels
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                foreach (var rel in new[] { @"Program Files\Smilegate\STOVE", @"Program Files (x86)\Smilegate\STOVE", @"Program Files\STOVE", @"Program Files (x86)\STOVE", @"Smilegate\STOVE", @"STOVE" })
                {
                    var dir = Path.Combine(d.Name, rel); if (!Directory.Exists(dir)) continue;
                    var exe = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).StartsWith("stove", StringComparison.OrdinalIgnoreCase) && !skip.IsMatch(Path.GetFileName(f))).OrderBy(f => f.Length).FirstOrDefault();
                    if (exe != null) return exe;
                }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// INSTALLER via le client STOVE installé sur ce PC : on ouvre le client (nom du jeu copié pour la recherche).
    /// Un fichier « stove_client_info.txt » décrit comment le client est enregistré dans Windows (protocoles, dossiers),
    /// pour pouvoir lui envoyer plus tard l'ordre d'installer directement un jeu précis.
    /// </summary>
    bool stoveClientScanBusy;

    /// <summary>Lit les jeux affichés dans le client STOVE (accessibilité Windows) et les crée dans Sanctuary (bibliothèque + collection STOVE).</summary>
    async void StoveClientScan_Click(object sender, RoutedEventArgs e)
    {
        if (stoveClientScanBusy) return;
        var exe = FindStoveClient();
        if (exe == null) { MessageBox.Show(this, "Le client STOVE n'a pas été trouvé sur ce PC.", "STOVE"); return; }
        stoveClientScanBusy = true;
        try
        {
            SetStatus("STOVE : lecture de la bibliothèque du client…");
            var r = await StoveClientInstall.ScanAsync(exe, m => Dispatcher.Invoke(() => SetStatus("STOVE : " + m)));
            if (!r.Ok || r.Names.Count == 0) { SetStatus("STOVE : " + r.Message); MessageBox.Show(this, r.Message, "STOVE"); return; }
            SetStatus("STOVE : " + r.Message);
            var names = r.Names.Where(n => !IsJunkName(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (r.Message.StartsWith("OCR:")) { PickStoreGames("STOVE", "STOVE", names.ToArray(), null); return; }   // lecture d'écran = bruitée : tu coches tes jeux
            AddEaGames(names, false, "STOVE");                        // crée les jeux dans la bibliothèque (sans doublon) et dans la collection STOVE
            SaveStoveUrls(Enumerable.Empty<StoveGames.OwnedGame>());
        }
        catch (Exception ex) { LogAdd("STOVE (lecture client) : " + ex.Message); }
        finally { stoveClientScanBusy = false; }
    }

    internal async void StoveInstall(Game g)
    {
        EnableExternalPad(300);      // dès le clic sur INSTALLER : la manette pilote le pointeur dans le client STOVE (stick gauche = souris, A = clic)
        var sid = StoveIdOf(g);
        if (string.IsNullOrEmpty(sid))       // identifiant inconnu : on le lit d'abord via l'API STOVE (session mémorisée)
        {
            SetStatusText("STOVE : récupération de l'identifiant de « " + g.Name + " »…");
            try { await StoveSilentAsync(); } catch { }
            sid = StoveIdOf(g);
        }
        if (!string.IsNullOrEmpty(sid))
        {
            // exactement comme le plugin Playnite : sgup://run/<identifiant>, le client STOVE s'occupe de l'installation ; Sanctuary surveille ensuite l'arrivée du jeu
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sgup://run/" + sid) { UseShellExecute = true });
                LogAdd("STOVE : sgup://run/" + sid);
                SetStatusText("STOVE : installation de « " + g.Name + " » demandée au client STOVE (suivi dans Download Management).");
                _ = Task.Run(async () =>
                {
                    for (int i = 0; i < 240; i++)            // 2 h maximum
                    {
                        await Task.Delay(30000);
                        try
                        {
                            await ScanLaunchers(true);
                            var inst = Dispatcher.Invoke(() => { ApplyLaunch(g); return g.ExtraLaunch != null && g.ExtraLaunch.Any(o => o.Store == "Stove"); });
                            if (inst) { Dispatcher.Invoke(() => { RefreshLibrary(); SetStatusText("✔ STOVE : « " + g.Name + " » est installé."); }); return; }
                        }
                        catch { }
                    }
                });
                return;
            }
            catch (Exception ex) { LogAdd("STOVE sgup : " + ex.Message); }
        }
        // plus aucun pilotage souris/clavier : sans identifiant, on explique quoi faire
        SetStatusText("STOVE : identifiant de « " + g.Name + " » inconnu — clique sur « Connexion et lecture STOVE » dans les paramètres (une seule fois).");
        LogAdd("STOVE : pas d'identifiant pour " + g.Name);
        try { MessageBox.Show(this, "Sanctuary n'a pas encore l'identifiant STOVE de « " + g.Name + " ».\n\nParamètres > STOVE > « Connexion et lecture STOVE » (une seule fois), puis réessaie INSTALLER.", "STOVE"); } catch { }
    }

    /// <summary>Écrit « stove_diag.txt » : tout ce que Windows sait des jeux et du client STOVE (pour affiner le lancement).</summary>
    void StoveDiag_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            var rx = new Regex("smilegate|stove", RegexOptions.IgnoreCase);
            sb.AppendLine("Client : " + (FindStoveClient() ?? "introuvable"));
            sb.AppendLine("\n== Programmes installés (éditeur / nom / dossier contenant STOVE ou Smilegate) ==");
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(path); if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var k = root.OpenSubKey(sub);
                            string F(string n) => k.GetValue(n) as string ?? "";
                            var all = sub + " " + F("DisplayName") + " " + F("Publisher") + " " + F("InstallLocation") + " " + F("DisplayIcon") + " " + F("UninstallString");
                            if (rx.IsMatch(all)) sb.AppendLine($"[{sub}] nom={F("DisplayName")} | éditeur={F("Publisher")} | dossier={F("InstallLocation")} | icône={F("DisplayIcon")} | désinstall={F("UninstallString")}");
                        }
                        catch { }
                    }
                }
            sb.AppendLine("\n== Protocoles d'URL ==");
            using (var cr = Microsoft.Win32.Registry.ClassesRoot)
                foreach (var name in cr.GetSubKeyNames())
                {
                    if (name.Length > 40 || !(rx.IsMatch(name) || name.StartsWith("sgup", StringComparison.OrdinalIgnoreCase))) continue;
                    try { using var k = cr.OpenSubKey(name); using var c = k?.OpenSubKey(@"shell\open\command"); sb.AppendLine($"{name} => {c?.GetValue("")}"); } catch { }
                }
            sb.AppendLine("\n== Dossiers STOVE ==");
            var roots = new List<string>();
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                foreach (var rel in new[] { @"Program Files\Smilegate", @"Program Files (x86)\Smilegate", @"Program Files\STOVE", @"Program Files (x86)\STOVE", "STOVE", "Smilegate", "StoveGames" }) roots.Add(Path.Combine(d.Name, rel));
            foreach (var env in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData })
                foreach (var n in new[] { "STOVE", "Smilegate", "Stove" }) roots.Add(Path.Combine(Environment.GetFolderPath(env), n));
            foreach (var r in roots.Distinct())
            {
                if (!Directory.Exists(r)) continue;
                sb.AppendLine(r);
                try { foreach (var s in Directory.GetFileSystemEntries(r).Take(60)) sb.AppendLine("   " + Path.GetFileName(s)); } catch { }
                try { foreach (var s in Directory.GetDirectories(r)) foreach (var t in Directory.GetFileSystemEntries(s).Take(25)) sb.AppendLine("      " + Path.GetFileName(s) + "\\" + Path.GetFileName(t)); } catch { }
            }
            sb.AppendLine("\n== Manifestes locaux du client (identifiants des jeux) ==");
            try
            {
                var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var files = new List<string>();
                var gm = Path.Combine(la, "STOVE", "GameManifest"); if (Directory.Exists(gm)) files.AddRange(Directory.GetFiles(gm, "*.json").Take(10));
                var csv = Path.Combine(la, "STOVE", "Cache", "gameManifestCache.csv"); if (File.Exists(csv)) files.Add(csv);
                foreach (var gl in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Smilegate", "Games") })
                    if (Directory.Exists(gl)) foreach (var d in Directory.GetDirectories(gl)) { sb.AppendLine("Dossier jeu : " + d); try { foreach (var x in Directory.GetFileSystemEntries(d).Take(30)) sb.AppendLine("   " + Path.GetFileName(x)); } catch { } }
                foreach (var fp in files)
                {
                    sb.AppendLine("\n--- " + fp);
                    var t = File.ReadAllText(fp); sb.AppendLine(t.Length > 4000 ? t.Substring(0, 4000) + " …" : t);
                }
            }
            catch (Exception ex) { sb.AppendLine("erreur : " + ex.Message); }
            var file = Path.Combine(Paths.Data, "stove_diag.txt");
            File.WriteAllText(file, sb.ToString());
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\"");
            SetStatus("STOVE : diagnostic écrit dans stove_diag.txt");
        }
        catch (Exception ex) { LogAdd("STOVE diag : " + ex.Message); }
    }

    static void WriteStoveClientInfo(string exe)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Client STOVE : " + exe);
            try { sb.AppendLine("Version : " + System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion); } catch { }
            sb.AppendLine("\nProtocoles d'URL enregistrés contenant « stove » :");
            using (var cr = Microsoft.Win32.Registry.ClassesRoot)
                foreach (var name in cr.GetSubKeyNames())
                {
                    if (name.Length > 40 || !name.Contains("stove", StringComparison.OrdinalIgnoreCase)) continue;
                    try { using var k = cr.OpenSubKey(name); using var c = k?.OpenSubKey(@"shell\open\command"); sb.AppendLine($"  {name} => {c?.GetValue("")}"); } catch { }
                }
            var dir = Path.GetDirectoryName(exe);
            sb.AppendLine("\nContenu du dossier du client :");
            foreach (var f in Directory.GetFileSystemEntries(dir).Take(80)) sb.AppendLine("  " + Path.GetFileName(f));
            File.WriteAllText(Path.Combine(Paths.Data, "stove_client_info.txt"), sb.ToString());
        }
        catch { }
    }
}
