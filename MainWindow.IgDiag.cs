using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace RAWGame;

/// <summary>Diagnostic du client IndieGala (IGClient) : écrit « igclient_diag.txt » (protocole, dossiers, identifiants des jeux, sans jetons ni mots de passe).</summary>
public partial class MainWindow
{
    void IgDiag_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            var rx = new Regex("igclient|indiegala|indie gala", RegexOptions.IgnoreCase);
            var secret = new Regex("(\"[^\"]*(token|pass|secret|cookie|auth|session|key|mail|user)[^\"]*\"\\s*:\\s*)(\"[^\"]*\"|[^,}\\r\\n]+)", RegexOptions.IgnoreCase);
            sb.AppendLine("Client : " + (IndieGalaLibrary.InstallForm.FindClient() ?? "introuvable"));
            try { var c = IndieGalaLibrary.InstallForm.FindClient(); if (c != null) sb.AppendLine("Version : " + System.Diagnostics.FileVersionInfo.GetVersionInfo(c).FileVersion); } catch { }
            sb.AppendLine("\n== Protocoles d'URL ==");
            using (var cr = Microsoft.Win32.Registry.ClassesRoot)
                foreach (var name in cr.GetSubKeyNames())
                {
                    if (name.Length > 40 || !rx.IsMatch(name)) continue;
                    try { using var k = cr.OpenSubKey(name); using var c = k?.OpenSubKey(@"shell\open\command"); sb.AppendLine($"{name} => {c?.GetValue("")}"); } catch { }
                }
            sb.AppendLine("\n== Programmes installés ==");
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
                            if (rx.IsMatch(sub + " " + F("DisplayName") + " " + F("Publisher") + " " + F("InstallLocation")))
                                sb.AppendLine($"[{sub}] nom={F("DisplayName")} | dossier={F("InstallLocation")} | icône={F("DisplayIcon")}");
                        }
                        catch { }
                    }
                }
            var roots = new List<string>();
            foreach (var env in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData })
                foreach (var n in new[] { "IGClient", "IndieGala", "indiegala-client", "IndieGala Client" }) roots.Add(Path.Combine(Environment.GetFolderPath(env), n));
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)) roots.Add(Path.Combine(d.Name, "IGClientGames"));
            var jsons = new List<string>();
            sb.AppendLine("\n== Dossiers du client ==");
            foreach (var r in roots.Distinct())
            {
                if (!Directory.Exists(r)) continue;
                sb.AppendLine(r);
                try
                {
                    foreach (var f in Directory.EnumerateFileSystemEntries(r, "*", SearchOption.AllDirectories).Take(250))
                    {
                        var rel = f.Substring(r.Length).TrimStart('\\');
                        if (rel.Split('\\').Length > 3 || Regex.IsMatch(rel, @"Cache|GPUCache|Code Cache|blob_storage|Local Storage|Session Storage|IndexedDB|Cookies|Network|Crashpad", RegexOptions.IgnoreCase)) continue;
                        sb.AppendLine("   " + rel);
                        if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length < 300000 && !Regex.IsMatch(f, @"Preferences|Cookies|Login", RegexOptions.IgnoreCase)) jsons.Add(f);
                    }
                }
                catch { }
            }
            sb.AppendLine("\n== Fichiers JSON (jetons, mots de passe et adresses e-mail masqués) ==");
            foreach (var fp in jsons.Take(12))
            {
                try
                {
                    sb.AppendLine("\n--- " + fp);
                    var t = secret.Replace(File.ReadAllText(fp), "$1\"***\"");
                    sb.AppendLine(t.Length > 5000 ? t.Substring(0, 5000) + " …" : t);
                }
                catch { }
            }
            var file = Path.Combine(Paths.Data, "igclient_diag.txt");
            File.WriteAllText(file, sb.ToString());
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\"");
            SetStatus("IndieGala : diagnostic écrit dans igclient_diag.txt");
        }
        catch (Exception ex) { LogAdd("IndieGala diag : " + ex.Message); }
    }
}
