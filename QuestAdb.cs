using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Lance les jeux du casque Meta Quest depuis le PC par ADB (mode développeur + débogage USB activés dans le casque). adb.exe est téléchargé une fois (platform-tools de Google).</summary>
public static class QuestAdb
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(4) };
    static string ToolDir => Path.Combine(Paths.Data, "platform-tools");
    static string MapFile => Path.Combine(Paths.Data, "quest_pkgs.json");
    static string ListFile => Path.Combine(Paths.Data, "jeux_quest.txt");

    /// <summary>Message pour la barre d'état (réglé par la fenêtre principale).</summary>
    public static Action<string> Status;

    /// <summary>Titre du jeu, paquet Android : lus dans quest_pkgs.json (rempli à chaque synchro avec le casque).</summary>
    public static Dictionary<string, string> Mapping()
    {
        try { if (File.Exists(MapFile)) return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(MapFile)) ?? new(); } catch { }
        return new();
    }

    static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

    static async Task<string> AdbExeAsync()
    {
        var exe = Path.Combine(ToolDir, "adb.exe");
        if (File.Exists(exe)) return exe;
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "pt_" + Guid.NewGuid().ToString("N") + ".zip");
            using (var rs = await http.GetStreamAsync("https://dl.google.com/android/repository/platform-tools-latest-windows.zip"))
            using (var fs = File.Create(tmp)) await rs.CopyToAsync(fs);
            ZipFile.ExtractToDirectory(tmp, Paths.Data, true);
            try { File.Delete(tmp); } catch { }
            if (File.Exists(exe)) return exe;
        }
        catch { }
        return null;
    }

    static async Task<(int Code, string Out)> RunAsync(string exe, string args, int timeoutMs = 15000)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi);
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (-1, "délai dépassé"); }
            return (p.ExitCode, (await o) + (await e));
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    /// <summary>Casque prêt : null, sinon le message à afficher.</summary>
    static async Task<string> DeviceProblemAsync(string exe)
    {
        var (_, o) = await RunAsync(exe, "devices");
        var lines = o.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("List of") && !x.StartsWith("*")).ToList();
        if (lines.Count == 0) return "Casque introuvable : branche le Quest en USB et allume-le.";
        if (lines.Any(x => x.EndsWith("\tdevice") || x.EndsWith(" device"))) return null;
        if (lines.Any(x => x.Contains("unauthorized"))) return "Mets le casque et accepte « Autoriser le débogage USB » (coche « Toujours autoriser »).";
        return "Casque détecté mais pas prêt (" + lines[0] + ").";
    }

    /// <summary>Lit les applications du casque et les associe aux jeux de la liste (jeux_quest.txt, ligne « Titre = paquet » pour forcer). Écrit quest_pkgs.json.</summary>
    public static async Task SyncAsync(IEnumerable<string> gameNames, Action<string> log)
    {
        var exe = await AdbExeAsync();
        if (exe == null) { log?.Invoke("Quest : adb introuvable et téléchargement impossible."); return; }
        var prob = await DeviceProblemAsync(exe);
        if (prob != null) { log?.Invoke("Quest : " + prob); return; }
        var (_, outp) = await RunAsync(exe, "shell pm list packages -3");
        var pkgs = outp.Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith("package:")).Select(x => x.Substring(8)).ToList();
        var skip = new[] { "com.oculus.", "com.meta.", "com.facebook.", "com.android.", "com.google.", "com.qualcomm." };
        var cand = pkgs.Where(p => !skip.Any(s => p.StartsWith(s, StringComparison.OrdinalIgnoreCase))).ToList();
        var map = new Dictionary<string, string>();
        try
        {
            if (File.Exists(ListFile))
                foreach (var l in File.ReadAllLines(ListFile))
                {
                    var i = l.IndexOf('=');
                    if (i > 0 && !l.TrimStart().StartsWith("#")) { var n = l.Substring(0, i).Trim(); var p = l.Substring(i + 1).Trim(); if (n.Length > 1 && p.Contains('.')) map[n] = p; }
                }
        }
        catch { }
        var used = new HashSet<string>(map.Values, StringComparer.OrdinalIgnoreCase);
        foreach (var name in gameNames.Distinct())
        {
            if (map.Keys.Any(k => Norm(k) == Norm(name))) continue;
            var n = Norm(name); if (n.Length < 3) continue;
            var hit = cand.FirstOrDefault(p =>
            {
                var pn = Norm(Regex.Replace(p, @"^(com|org|net|io|ch|de|fr)\.", "", RegexOptions.IgnoreCase));
                var last = Norm(p.Split('.').Last());
                return (n.Length >= 4 && pn.Contains(n)) || (last.Length >= 5 && n.Contains(last));
            });
            if (hit != null && used.Add(hit)) map[name] = hit;
        }
        try { File.WriteAllText(MapFile, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        var left = cand.Where(p => !used.Contains(p)).ToList();
        log?.Invoke($"Quest : {pkgs.Count} application(s) dans le casque, {map.Count} jeu(x) reconnu(s)." + (left.Count > 0 ? " Non associés : " + string.Join(", ", left.Take(40)) + ". Pour en associer un, écris « Titre = paquet » dans jeux_quest.txt." : ""));
    }

    /// <summary>Démarre le jeu dans le casque. Tourne en arrière-plan et affiche le résultat dans la barre d'état.</summary>
    public static void Launch(string pkg, string title)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                Status?.Invoke($"▶ Lancement de « {title} » dans le casque…");
                var exe = await AdbExeAsync();
                if (exe == null) { Status?.Invoke("✖ adb introuvable (téléchargement impossible)."); return; }
                var prob = await DeviceProblemAsync(exe);
                if (prob != null) { Status?.Invoke("✖ " + prob); return; }
                await RunAsync(exe, "shell input keyevent KEYCODE_WAKEUP");
                var (code, o) = await RunAsync(exe, $"shell monkey -p {pkg} -c android.intent.category.LAUNCHER 1");
                Status?.Invoke(code == 0 && !o.Contains("No activities found") ? $"✔ « {title} » démarre dans le casque." : "✖ Lancement impossible dans le casque : " + o.Trim().Split('\n').FirstOrDefault());
            }
            catch (Exception ex) { Status?.Invoke("✖ " + ex.Message); }
        });
    }
}
