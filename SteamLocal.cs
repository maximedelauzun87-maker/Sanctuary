using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RAWGame;

/// <summary>Jeux Steam installés sur ce PC : lecture des dossiers de bibliothèque Steam (libraryfolders.vdf et appmanifest_*.acf).</summary>
public static class SteamLocal
{
    public static string SteamPath()
    {
        var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
             ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string
             ?? @"C:\Program Files (x86)\Steam";
        return p.Replace('/', '\\');
    }

    /// <summary>Jeux Steam en cours de téléchargement / mise à jour : (appid, nom, octets reçus, octets à télécharger).</summary>
    public static List<(int AppId, string Name, long Done, long Total, bool Running)> Downloading()
    {
        var res = new List<(int, string, long, long, bool)>();
        try
        {
            var steam = SteamPath();
            var libs = new List<string> { Path.Combine(steam, "steamapps") };
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var dir = Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps");
                    if (!libs.Contains(dir, StringComparer.OrdinalIgnoreCase)) libs.Add(dir);
                }
            foreach (var lib in libs)
            {
                if (!Directory.Exists(lib)) continue;
                foreach (var f in Directory.GetFiles(lib, "appmanifest_*.acf"))
                {
                    try
                    {
                        string t; using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs)) t = sr.ReadToEnd();
                        long Num(string k) { var m = Regex.Match(t, "\"" + k + "\"\\s+\"(\\d+)\""); return m.Success ? long.Parse(m.Groups[1].Value) : 0; }
                        long flags = Num("StateFlags"), total = Num("BytesToDownload") + Num("BytesToStage"), done = Num("BytesDownloaded") + Num("BytesStaged");          // téléchargement puis installation (« staging ») : les deux comptent dans la progression
                        if ((flags & 4) != 0 && (flags & 2) == 0 && (flags & 1024) == 0) continue;          // installé et à jour
                        if (total <= 0 || done >= total && (flags & 1024) == 0) continue;
                        var id = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\""); var name = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"");
                        if (!id.Success || !name.Success) continue;
                        int appId = int.Parse(id.Groups[1].Value);
                        if (appId == 228980 || name.Groups[1].Value.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase)) continue;
                        res.Add((appId, name.Groups[1].Value, done, total, (flags & 1024) != 0));
                    }
                    catch { }
                }
            }
        }
        catch { }
        return res;
    }

    /// <summary>Arrête vraiment un téléchargement Steam : ferme Steam, supprime le fichier de suivi du jeu et les données reçues (dossiers downloading / temp), puis relance Steam. Retourne un message d'erreur ou null.</summary>
    public static string CancelDownload(int appId)
    {
        try
        {
            foreach (var n in new[] { "steam", "steamwebhelper" })
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(n)) { try { ProcTree.ResumeOne(p); p.Kill(true); } catch { } }          // d'abord relancé (au cas où gelé), puis fermé
            System.Threading.Thread.Sleep(3000);
            var steam = SteamPath();
            var libs = new List<string> { Path.Combine(steam, "steamapps") };
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var dir = Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps");
                    if (!libs.Contains(dir, StringComparer.OrdinalIgnoreCase)) libs.Add(dir);
                }
            foreach (var lib in libs)
            {
                try { var f = Path.Combine(lib, "appmanifest_" + appId + ".acf"); if (File.Exists(f)) File.Delete(f); } catch { }
                foreach (var sub in new[] { "downloading", "temp" })
                    try { var d = Path.Combine(lib, sub, appId.ToString()); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
            }
            var exe = Path.Combine(steam, "steam.exe");
            if (File.Exists(exe)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-silent") { UseShellExecute = true });
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Tous les jeux installés : appid → nom.</summary>
    public static Dictionary<int, string> Installed(Action<string> log = null)
    {
        var res = new Dictionary<int, string>();
        try
        {
            var steam = SteamPath();
            var libs = new List<string> { Path.Combine(steam, "steamapps") };
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var dir = Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps");
                    if (!libs.Contains(dir, StringComparer.OrdinalIgnoreCase)) libs.Add(dir);
                }
            foreach (var lib in libs)
            {
                if (!Directory.Exists(lib)) continue;
                foreach (var f in Directory.GetFiles(lib, "appmanifest_*.acf"))
                {
                    try
                    {
                        var t = File.ReadAllText(f);
                        var id = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\"");
                        var name = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"");
                        if (!id.Success || !name.Success) continue;
                        int appId = int.Parse(id.Groups[1].Value);
                        var n = name.Groups[1].Value;
                        if (appId == 228980 || n.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)
                            || n.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) continue;
                        res[appId] = n;
                    }
                    catch { }
                }
            }
            log?.Invoke($"Steam : {res.Count} jeu(x) installé(s) dans {libs.Count} dossier(s) de bibliothèque");
        }
        catch (Exception ex) { log?.Invoke("Steam (jeux installés) : " + ex.Message); }
        return res;
    }
}
