using System.IO;
using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

/// <summary>Vrai temps de jeu Steam (toutes sessions, même hors Sanctuary), lu via l'API Steam avec ta clé et ton compte.</summary>
public partial class MainWindow
{
    Dictionary<int, int> steamPlay;            // appid -> minutes jouées au total
    Dictionary<string, int> steamPlayNames;    // nom normalisé -> minutes (jeux dont l'appid n'est pas connu localement)
    DateTime steamPlayAt = DateTime.MinValue;
    static string SteamPlayFile => Path.Combine(Paths.Data, "steam_play.json");

    int SteamMinutes(Game g)
    {
        try
        {
            if (steamPlay == null) LoadSteamPlay();
            int app = g.SteamLaunchId > 0 ? g.SteamLaunchId : g.SteamApp;
            if (app > 0 && steamPlay.TryGetValue(app, out var m)) return m;
            return steamPlayNames.TryGetValue(AchLoose(g.Name), out var m2) ? m2 : 0;
        }
        catch { return 0; }
    }

    void LoadSteamPlay()
    {
        steamPlay = new(); steamPlayNames = new();
        try
        {
            if (File.Exists(SteamPlayFile))
            foreach (var x in JsonNode.Parse(File.ReadAllText(SteamPlayFile)) as JsonArray ?? new JsonArray())
            {
                int app = x?["a"]?.GetValue<int>() ?? 0; int min = x?["m"]?.GetValue<int>() ?? 0; var nm = x?["n"]?.ToString() ?? "";
                if (app > 0) steamPlay[app] = min;
                if (nm.Length > 0) steamPlayNames[AchLoose(nm)] = min;
            }
        }
        catch { }
        MergeSteamLocalPlay();
    }

    /// <summary>Temps de jeu inscrit par le client Steam lui-même (userdata\…\config\localconfig.vdf) : marche sans clé API ; on garde le plus grand des deux.</summary>
    void MergeSteamLocalPlay()
    {
        try
        {
            var root = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (string.IsNullOrEmpty(root)) return;
            var ud = Path.Combine(root.Replace('/', '\\'), "userdata");
            if (!Directory.Exists(ud)) return;
            var rx = new System.Text.RegularExpressions.Regex("\"(\\d{2,9})\"\\s*\\{\\s*(?:\"[^\"]*\"\\s*\"[^\"]*\"\\s*)*?\"Playtime\"\\s*\"(\\d+)\"");
            foreach (var f in Directory.GetDirectories(ud).Select(d => Path.Combine(d, "config", "localconfig.vdf")).Where(File.Exists))
            {
                string txt; try { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var sr = new StreamReader(fs); txt = sr.ReadToEnd(); } catch { continue; }
                foreach (System.Text.RegularExpressions.Match m in rx.Matches(txt))
                {
                    int app = int.Parse(m.Groups[1].Value), min = int.Parse(m.Groups[2].Value);
                    if (min > 0 && (!steamPlay.TryGetValue(app, out var cur) || min > cur)) steamPlay[app] = min;
                }
            }
            // jeux installés dont l'identifiant Steam n'est pas dans la fiche : on retrouve l'appid par le nom (fichiers appmanifest_*.acf)
            var libs = new List<string> { Path.Combine(root.Replace('/', '\\'), "steamapps") };
            try
            {
                var lf = Path.Combine(root.Replace('/', '\\'), "steamapps", "libraryfolders.vdf");
                if (File.Exists(lf)) foreach (System.Text.RegularExpressions.Match pm in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(lf), "\"path\"\\s*\"([^\"]+)\"")) libs.Add(Path.Combine(pm.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
            }
            catch { }
            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
                foreach (var acf in Directory.GetFiles(lib, "appmanifest_*.acf"))
                {
                    try
                    {
                        var t = File.ReadAllText(acf);
                        var ma = System.Text.RegularExpressions.Regex.Match(t, "\"appid\"\\s*\"(\\d+)\""); var mn = System.Text.RegularExpressions.Regex.Match(t, "\"name\"\\s*\"([^\"]+)\"");
                        if (ma.Success && mn.Success && steamPlay.TryGetValue(int.Parse(ma.Groups[1].Value), out var pmin)) steamPlayNames[AchLoose(mn.Groups[1].Value)] = pmin;
                    }
                    catch { }
                }
        }
        catch { }
    }

    async Task RefreshSteamPlayAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.SteamKey) || string.IsNullOrWhiteSpace(cfg.SteamUser)) return;
            if ((DateTime.Now - steamPlayAt).TotalMinutes < 10) return;
            steamPlayAt = DateTime.Now;
            var id = await SteamIdOfAsync(freeHttp, cfg.SteamUser);
            if (string.IsNullOrEmpty(id)) return;
            var js = JsonNode.Parse(await freeHttp.GetStringAsync($"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key={cfg.SteamKey}&steamid={id}&include_played_free_games=1&include_appinfo=1&format=json"));
            var d = new Dictionary<int, int>(); var dn = new Dictionary<string, int>(); var save = new JsonArray();
            foreach (var x in js?["response"]?["games"] as JsonArray ?? new JsonArray())
            {
                int app = x?["appid"]?.GetValue<int>() ?? 0; int min = x?["playtime_forever"]?.GetValue<int>() ?? 0;
                if (app > 0 && min > 0)
                {
                    var nm = x?["name"]?.ToString() ?? "";
                    d[app] = min; if (nm.Length > 0) dn[AchLoose(nm)] = min;
                    save.Add(new JsonObject { ["a"] = app, ["m"] = min, ["n"] = nm });
                }
            }
            if (d.Count == 0) return;
            steamPlay = d; steamPlayNames = dn; MergeSteamLocalPlay();
            lock (liveSince) liveSince.Clear();
            try { File.WriteAllText(SteamPlayFile, save.ToJsonString()); } catch { }
        }
        catch { }
    }
}

public partial class MainWindow
{
    /// <summary>Temps de jeu enregistré par RPCS3 lui-même (persistent_settings.dat, section [Playtime], en millisecondes).</summary>
    double Rpcs3Minutes(Game g)
    {
        try
        {
            var e = Ps3EntryOf(g); if (e == null || string.IsNullOrEmpty(e.Serial)) return 0;
            var exe = Rpcs3Library.ExePath(cfg.Rpcs3Path); if (exe == null) return 0;
            var dir = Path.GetDirectoryName(exe);
            foreach (var rel in new[] { @"config\GuiConfigs\persistent_settings.dat", @"GuiConfigs\persistent_settings.dat", @"config\persistent_settings.dat" })
            {
                var f = Path.Combine(dir, rel);
                if (!File.Exists(f)) continue;
                bool inSec = false;
                foreach (var raw in File.ReadLines(f))
                {
                    var l = raw.Trim();
                    if (l.StartsWith("[")) { inSec = l.Equals("[Playtime]", StringComparison.OrdinalIgnoreCase); continue; }
                    if (!inSec) continue;
                    int i = l.IndexOf('='); if (i < 0) continue;
                    if (l.Substring(0, i).Trim().Equals(e.Serial, StringComparison.OrdinalIgnoreCase) && double.TryParse(l.Substring(i + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms))
                        return ms / 60000.0;
                }
            }
        }
        catch { }
        return 0;
    }
}
