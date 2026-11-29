using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

/// <summary>DS4Windows intégré : téléchargement (GitHub), pilote ViGEmBus, lancement automatique.</summary>
public partial class MainWindow
{
    static string Ds4Dir() => Path.Combine(Paths.Data, "tools", "ds4windows");
    static string Ds4Exe()
    {
        try { var d = Ds4Dir(); return Directory.Exists(d) ? Directory.GetFiles(d, "DS4Windows.exe", SearchOption.AllDirectories).FirstOrDefault() : null; }
        catch { return null; }
    }
    static bool Ds4Running() { try { return Process.GetProcessesByName("DS4Windows").Length > 0; } catch { return false; } }
    static bool VigemInstalled() { try { return File.Exists(Path.Combine(Environment.SystemDirectory, "drivers", "ViGEmBus.sys")); } catch { return false; } }

    static HttpClient Ds4Http()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0");
        return c;
    }

    /// <summary>Premier fichier correspondant dans les versions publiées d'un dépôt GitHub (la plus récente d'abord, préversions comprises) ; null si rien n'est trouvé.</summary>
    static async Task<string> GitHubAssetAsync(HttpClient http, string repo, Func<string, bool> match)
    {
        try
        {
            var js = JsonNode.Parse(await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases?per_page=15")) as JsonArray;
            foreach (var rel in js ?? new())
            {
                if (rel?["draft"]?.GetValue<bool>() == true) continue;
                foreach (var a in rel?["assets"] as JsonArray ?? new())
                {
                    var n = a?["name"]?.ToString() ?? "";
                    if (match(n)) return a?["browser_download_url"]?.ToString();
                }
            }
        }
        catch { }
        return null;
    }

    void Ds4Refresh()
    {
        try
        {
            Ds4AutoCheck.IsChecked = cfg.Ds4Auto;
            var exe = Ds4Exe();
            Ds4InstallBtn.Content = exe == null ? "⬇  Installer DS4Windows" : "⬇  Réinstaller / mettre à jour DS4Windows";
            Ds4Status.Text = (exe == null ? "DS4Windows : pas encore installé." : "DS4Windows : installé" + (Ds4Running() ? " et en cours d'exécution." : "."))
                + "  Pilote ViGEmBus : " + (VigemInstalled() ? "installé." : "non installé (nécessaire, il sera proposé à l'installation).");
        }
        catch { }
    }

    async void Ds4Install_Click(object sender, RoutedEventArgs e)
    {
        Ds4InstallBtn.IsEnabled = false;
        try
        {
            using var http = Ds4Http();
            // 1) DS4Windows
            Ds4Status.Text = "Téléchargement de DS4Windows…";
            var url = await GitHubAssetAsync(http, "Ryochan7/DS4Windows", n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && n.Contains("x64", StringComparison.OrdinalIgnoreCase))
                   ?? await GitHubAssetAsync(http, "schmaldeo/DS4Windows", n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && n.Contains("x64", StringComparison.OrdinalIgnoreCase));
            if (url == null) { Ds4Status.Text = "✖ Téléchargement impossible (fichier introuvable sur GitHub : vérifie ta connexion, ou installe DS4Windows à la main depuis github.com/Ryochan7/DS4Windows)."; return; }
            var dir = Ds4Dir(); Directory.CreateDirectory(dir);
            var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_ds4windows.zip");
            await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
            if (Ds4Running()) foreach (var pr in Process.GetProcessesByName("DS4Windows")) { try { pr.Kill(); pr.WaitForExit(3000); } catch { } }
            await Task.Run(() => ZipFile.ExtractToDirectory(tmp, dir, true));
            try { File.Delete(tmp); } catch { }

            // 2) pilote ViGEmBus (manette Xbox virtuelle) : demande les droits administrateur
            if (!VigemInstalled())
            {
                Ds4Status.Text = "Téléchargement du pilote ViGEmBus…";
                var vurl = await GitHubAssetAsync(http, "nefarius/ViGEmBus", n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                if (vurl != null)
                {
                    var vtmp = Path.Combine(Path.GetTempPath(), "sanctuary_vigembus.exe");
                    await File.WriteAllBytesAsync(vtmp, await http.GetByteArrayAsync(vurl));
                    Ds4Status.Text = "Installation du pilote ViGEmBus : accepte la demande Windows (administrateur)…";
                    try { using var p = Process.Start(new ProcessStartInfo(vtmp) { UseShellExecute = true, Verb = "runas" }); if (p != null) await Task.Run(() => p.WaitForExit(180000)); }
                    catch (Exception ex) { LogAdd("ViGEmBus : " + ex.Message); }
                }
            }
            Ds4Refresh();
            SetStatus(Ds4Exe() != null ? "✔ DS4Windows installé." : "✖ DS4Windows n'a pas pu être installé.");
            if (Ds4Exe() != null && MessageBox.Show(this, "DS4Windows est installé.\n\nLe lancer maintenant ?", "DS4Windows", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Ds4Launch_Click(null, null);
        }
        catch (Exception ex) { Ds4Status.Text = "✖ " + ex.Message; LogAdd("DS4Windows : " + ex.Message); }
        finally { Ds4InstallBtn.IsEnabled = true; }
    }

    void Ds4Launch_Click(object sender, RoutedEventArgs e)
    {
        var exe = Ds4Exe();
        if (exe == null) { SetStatus("DS4Windows n'est pas installé : clique d'abord sur « Installer DS4Windows »."); return; }
        if (Ds4Running()) { SetStatus("DS4Windows tourne déjà."); Ds4Refresh(); return; }
        Ds4Start(exe); Ds4Refresh();
    }

    static void Ds4Start(string exe)
    {
        try { Process.Start(new ProcessStartInfo(exe, "-m") { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true }); } catch { }
    }

    void Ds4Auto_Click(object sender, RoutedEventArgs e) { cfg.Ds4Auto = Ds4AutoCheck.IsChecked == true; cfg.Save(); if (cfg.Ds4Auto) Ds4AutoLaunch(); }

    /// <summary>Au démarrage de Sanctuary : lance DS4Windows (réduit) s'il est installé et pas déjà ouvert.</summary>
    void Ds4AutoLaunch()
    {
        try { if (!cfg.Ds4Auto || Ds4Running()) return; var exe = Ds4Exe(); if (exe != null) Ds4Start(exe); }
        catch { }
    }
}
