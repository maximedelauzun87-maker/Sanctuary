using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace RAWGame;

/// <summary>Bouton « Désinstaller » de la fiche d'un jeu PC : chaque boutique a sa méthode, avec confirmation avant toute suppression.</summary>
public partial class MainWindow
{
    internal static bool IsPcInstalled(Game g)
    {
        try { return g.SteamLaunchId > 0 || !string.IsNullOrEmpty(g.EpicLaunchUri) || (g.ExtraLaunch?.Any(o => o.Store != "RPCS3") ?? false); }
        catch { return false; }
    }

    static string UnFirstDirUnder(string exe, string root)
    {
        try
        {
            root = root.TrimEnd('\\') + "\\";
            if (!exe.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            var first = exe.Substring(root.Length).Split('\\')[0];
            return first.Length == 0 || exe.Length <= root.Length + first.Length ? null : Path.Combine(root, first);
        }
        catch { return null; }
    }

    /// <summary>Dossier du jeu quand il a été installé par Sanctuary (IndieGala, GOG par gogdl) : le seul cas où l'on supprime le dossier nous-mêmes.</summary>
    string ManagedGameDir(string exe, string store, out string gogId)
    {
        gogId = null;
        if (string.IsNullOrEmpty(exe)) return null;
        try
        {
            if (store == "IndieGala")
            {
                var roots = new List<string> { IgInstallRoot(), IndieGalaLibrary.InstallForm.GamesRoot };
                foreach (var dr in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)) roots.Add(Path.Combine(dr.Name, "IGClientGames"));
                foreach (var r in roots) { var d = UnFirstDirUnder(exe, r); if (d != null) return d; }
                foreach (var kv in IndieGalaLibrary.InstallForm.LoadLocations()) if (Directory.Exists(kv.Value) && exe.StartsWith(kv.Value.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Value;
            }
            else if (store == "GOG")
            {
                var list = Json.Read<List<Dictionary<string, string>>>(GogInstalledFile) ?? new();
                foreach (var x in list)
                    if (x.TryGetValue("dir", out var d) && !string.IsNullOrEmpty(d) && exe.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) { gogId = x.GetValueOrDefault("id"); return d; }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Désinstalleur Windows du jeu : clé « Programmes installés » dont le dossier ou le nom correspond, sinon unins000.exe (Inno Setup) près de l'exécutable.</summary>
    static string FindUninstallCommand(Game g, string exe)
    {
        try
        {
            var dir = string.IsNullOrEmpty(exe) || exe.Contains("://") ? null : Path.GetDirectoryName(exe);
            var n = NormName(g.Name);
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(path); if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var k = root.OpenSubKey(sub);
                            var us = k.GetValue("UninstallString") as string; if (string.IsNullOrWhiteSpace(us)) continue;
                            var loc = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"').TrimEnd('\\');
                            var icon = ((k.GetValue("DisplayIcon") as string ?? "").Split(',')[0]).Trim('"');
                            var name = k.GetValue("DisplayName") as string ?? "";
                            bool byDir = dir != null && ((loc.Length >= 8 && dir.StartsWith(loc, StringComparison.OrdinalIgnoreCase)) || (icon.Length >= 8 && icon.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
                            bool byName = n.Length >= 4 && NormName(name) == n;
                            if (byDir || byName) return us;
                        }
                        catch { }
                    }
                }
            for (var d = dir; d != null && d.Length > 3; d = Path.GetDirectoryName(d))
            {
                var un = Directory.GetFiles(d, "unins*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (un != null) return "\"" + un + "\"";
                if (dir.Length - d.Length > 60) break;
            }
        }
        catch { }
        return null;
    }

    static bool RunUninstallString(string cmd)
    {
        try
        {
            cmd = cmd.Trim(); string exe, args = "";
            if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); exe = cmd.Substring(1, e - 1); args = cmd.Substring(e + 1).Trim(); }
            else { int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); if (i < 0) return false; exe = cmd.Substring(0, i + 4); args = cmd.Substring(i + 4).Trim(); }
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });          // l'élévation (UAC) éventuelle est demandée par Windows
            return true;
        }
        catch { return false; }
    }

    static async Task<(int Code, string Out)> RunToolAsync(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe), StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
        using var p = Process.Start(psi);
        try { p.StandardInput.WriteLine("y"); p.StandardInput.Close(); } catch { }
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, (await o) + (await e));
    }

    bool UnAsk(Window owner, string text) => MessageBox.Show(owner ?? this, text, "Désinstaller", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    internal async void UninstallGame(Game g, Window owner)
    {
        try
        {
            var opt = g.ExtraLaunch?.FirstOrDefault(o => o.Store != "RPCS3");
            // 1) Steam
            if (g.SteamLaunchId > 0 && (opt == null || opt.Store == "Steam"))
            {
                if (!UnAsk(owner, $"Désinstaller « {g.Name} » (Steam) ?\n\nSteam te demandera de confirmer.")) return;
                OpenUrl("steam://uninstall/" + g.SteamLaunchId);
                LogAdd("Désinstaller : Steam " + g.SteamLaunchId);
                UnWatch(g); return;
            }
            // 2) Epic : Legendary si le jeu vient de lui, sinon bibliothèque Epic
            if (!string.IsNullOrEmpty(g.EpicLaunchUri) && (opt == null || opt.Store == "Epic"))
            {
                var m = Regex.Match(Uri.UnescapeDataString(g.EpicLaunchUri), @"apps/([^?]+)");
                var app = m.Success ? m.Groups[1].Value.Split(':').Last() : null;
                var leg = FindLegendary();
                if (!UnAsk(owner, $"Désinstaller « {g.Name} » (Epic Games) ?\n\nLes fichiers du jeu seront supprimés (tes sauvegardes dans le cloud Epic restent).")) return;
                if (leg != null && app != null)
                {
                    SetStatusText("Désinstallation de « " + g.Name + " »…");
                    var (code, outp) = await RunToolAsync(leg, $"uninstall {app} -y");
                    LogAdd("Désinstaller (Legendary) : code " + code + " " + outp.Trim().Replace('\n', ' '));
                    if (code == 0) { UnWatch(g); return; }
                }
                OpenUrl("com.epicgames.launcher://store/library");
                SetStatusText("Epic : désinstalle « " + g.Name + " » depuis ta bibliothèque Epic (clic sur ⋯ › Désinstaller).");
                UnWatch(g); return;
            }
            var store = opt?.Store ?? "";
            var exe = opt?.Target ?? "";
            if (store == "Perso") store = PersoStore(g, exe) ?? "";
            // 3) Amazon : Nile
            if (store.Contains("Amazon", StringComparison.OrdinalIgnoreCase) && FindNile() != null)
            {
                var id = await Task.Run(() => FindAmazonId(g));
                if (id != null)
                {
                    if (!UnAsk(owner, $"Désinstaller « {g.Name} » (Amazon Games) ?")) return;
                    SetStatusText("Désinstallation de « " + g.Name + " »…");
                    var (code, outp) = await RunToolAsync(FindNile(), $"uninstall {id}");
                    LogAdd("Désinstaller (Nile) : code " + code + " " + outp.Trim().Replace('\n', ' '));
                    if (code == 0) { UnWatch(g); return; }
                }
            }
            // 4) installé par Sanctuary (IndieGala, GOG) : on supprime le dossier du jeu, après confirmation
            var managed = ManagedGameDir(exe, store.Contains("Indie", StringComparison.OrdinalIgnoreCase) ? "IndieGala" : store.Contains("GOG", StringComparison.OrdinalIgnoreCase) ? "GOG" : store, out var gogId);
            if (managed != null && Directory.Exists(managed))
            {
                if (!UnAsk(owner, $"Supprimer « {g.Name} » ?\n\nLe dossier suivant sera effacé avec tout son contenu :\n{managed}")) return;
                SetStatusText("Suppression de « " + g.Name + " »…");
                try
                {
                    await Task.Run(() => Directory.Delete(managed, true));
                    try
                    {
                        var list = Json.Read<List<Dictionary<string, string>>>(GogInstalledFile) ?? new();
                        if (list.RemoveAll(x => x.TryGetValue("dir", out var d) && string.Equals(d?.TrimEnd('\\'), managed.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) > 0) Json.Write(GogInstalledFile, list);
                    }
                    catch { }
                    try { IndieGalaLibrary.InstallForm.RemoveLocation(managed); } catch { }
                    LogAdd("Désinstaller : dossier supprimé " + managed);
                    await ScanLaunchers(true); RefreshInstalled(); ApplyLaunch(g); RefreshLibrary(); RefreshDetailFor(g);
                    SetStatusText("✔ « " + g.Name + " » désinstallé.");
                }
                catch (Exception ex) { LogAdd("Désinstaller : " + ex.Message); SetStatusText("Désinstallation impossible : " + ex.Message + " (le jeu est peut-être lancé ?)"); }
                return;
            }
            // 5) désinstalleur de Windows (Ubisoft, EA, Rockstar, GOG Galaxy, jeux classiques…)
            var un = await Task.Run(() => FindUninstallCommand(g, exe));
            if (un != null)
            {
                if (!UnAsk(owner, $"Lancer le désinstalleur de « {g.Name} » ?")) return;
                if (RunUninstallString(un)) { LogAdd("Désinstaller : " + un); SetStatusText("Désinstallation de « " + g.Name + " » : suis la fenêtre du désinstalleur."); UnWatch(g); return; }
            }
            // 6) rien de sûr : on ouvre la liste des applications de Windows
            OpenUrl("ms-settings:appsfeatures");
            SetStatusText("Désinstalle « " + g.Name + " » depuis la liste des applications de Windows (ouverte).");
        }
        catch (Exception ex) { LogAdd("Désinstaller : " + ex); try { SetStatusText("Désinstallation : " + ex.Message); } catch { } }
    }

    /// <summary>La fiche ouverte de ce jeu reconstruit ses blocs de plateformes (JOUER → INSTALLER après une désinstallation).</summary>
    internal void RefreshDetailFor(Game g)
    {
        try { foreach (var w in Application.Current.Windows.OfType<DetailWindow>().Where(w => w.IsVisible && w.GameId == g.Id).ToList()) w.RefreshPlatforms(); } catch { }
    }

    /// <summary>Surveille la disparition du jeu (désinstalleur lancé) et rafraîchit la bibliothèque dès qu'il n'est plus là.</summary>
    void UnWatch(Game g)
    {
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 90; i++)         // 15 minutes
            {
                await Task.Delay(i < 30 ? 4000 : 10000);          // vérifie souvent au début : le bloc repasse vite sur INSTALLER
                try
                {
                    await ScanLaunchers(true);
                    var gone = Dispatcher.Invoke(() => { RefreshInstalled(); ApplyLaunch(g); return !IsPcInstalled(g); });
                    if (gone) { Dispatcher.Invoke(() => { RefreshLibrary(); RefreshDetailFor(g); SetStatusText("✔ « " + g.Name + " » est désinstallé."); }); return; }
                }
                catch { }
            }
        });
    }
}
