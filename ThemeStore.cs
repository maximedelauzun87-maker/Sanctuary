using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Thèmes Batocera / EmulationStation : installation (GitHub ou .zip) et recherche des logos et fonds de chaque console dans le dossier du thème.
/// ThemeEngine lit la mise en page du thème (éléments fixes) ; à défaut, les images (logos des consoles, fonds) sont cherchées dans le dossier du thème. PNG, JPG et SVG.</summary>
public static class ThemeStore
{
    public static string Dir => Path.Combine(Paths.Data, "themes");

    /// <summary>Thèmes proposés (dépôts GitHub cités par le wiki Batocera).</summary>
    public static readonly (string Label, string Owner, string Repo)[] Catalog =
    {
        ("Carbon (le thème de Batocera)", "fabricecaruso", "es-theme-carbon"),
        ("Minimal", "fabricecaruso", "es-theme-minimal"),
        ("EpicNoir", "c64-dev", "es-theme-epicnoir"),
        ("CleanUI", "Kikk0s", "CleanUi"),
        ("Colorful Simplified", "anthonycaccese", "colorful-simplified-es"),
        ("RELOAD", "RobG66", "es-theme-RELOAD-"),
    };

    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary");
        return h;
    }

    public static List<string> Installed()
    {
        try { if (!Directory.Exists(Dir)) return new List<string>(); return new DirectoryInfo(Dir).GetDirectories().Select(d => d.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(); }
        catch { return new List<string>(); }
    }

    public static string ActiveName
    {
        get { try { return (Application.Current?.MainWindow as MainWindow)?.Cfg?.BatoTheme ?? ""; } catch { return ""; } }
    }

    static string SafeName(string s) => Regex.Replace(s ?? "", @"[^A-Za-z0-9._\- ]", "_").Trim(' ', '.');

    /// <summary>« https://github.com/proprio/depot » ou « proprio/depot » → (proprio, depot).</summary>
    public static (string Owner, string Repo)? ParseRepo(string text)
    {
        var m = Regex.Match((text ?? "").Trim(), @"^(?:https?://(?:www\.)?github\.com/)?([A-Za-z0-9_.\-]+)/([A-Za-z0-9_.\-]+?)(?:\.git)?(?:/.*)?$");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    public static async Task<string> InstallGitHubAsync(string owner, string repo, Action<string> progress)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_theme_" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            progress?.Invoke("Téléchargement de « " + repo + " »…");
            using (var r = await Http.GetAsync($"https://api.github.com/repos/{owner}/{repo}/zipball", HttpCompletionOption.ResponseHeadersRead))
            {
                if (!r.IsSuccessStatusCode) throw new Exception("GitHub a répondu " + (int)r.StatusCode + " (dépôt introuvable ?)");
                using var fs = File.Create(tmp);
                await r.Content.CopyToAsync(fs);
            }
            progress?.Invoke("Installation…");
            return await Task.Run(() => ExtractZip(tmp, SafeName(repo)));
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static Task<string> InstallZipAsync(string zipPath) => Task.Run(() => ExtractZip(zipPath, SafeName(Path.GetFileNameWithoutExtension(zipPath))));

    /// <summary>Décompresse dans themes\nom ; le dossier racine unique d'un zip GitHub est retiré. Chemins contrôlés (aucune sortie du dossier du thème).</summary>
    static string ExtractZip(string zipPath, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "theme";
        var target = Path.GetFullPath(Path.Combine(Dir, name));
        var root = Path.GetFullPath(Dir) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("nom de thème invalide");
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.CreateDirectory(target);
        using var zip = ZipFile.OpenRead(zipPath);
        var names = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).Select(e => e.FullName.Replace('\\', '/')).ToList();
        string strip = "";
        var firsts = names.Select(n => n.Contains('/') ? n.Substring(0, n.IndexOf('/')) : "").Distinct().ToList();
        if (firsts.Count == 1 && firsts[0] != "") strip = firsts[0] + "/";
        int n2 = 0;
        foreach (var e in zip.Entries)
        {
            if (string.IsNullOrEmpty(e.Name)) continue;
            var rel = e.FullName.Replace('\\', '/');
            if (strip != "" && rel.StartsWith(strip, StringComparison.Ordinal)) rel = rel.Substring(strip.Length);
            var dest = Path.GetFullPath(Path.Combine(target, rel));
            if (!dest.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;          // « ../ » dans le zip : ignoré
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            e.ExtractToFile(dest, true); n2++;
        }
        if (n2 == 0) { Directory.Delete(target, true); throw new Exception("le zip est vide"); }
        Forget(name);
        return name;
    }

    public static void Remove(string name)
    {
        var target = Path.GetFullPath(Path.Combine(Dir, SafeName(name)));
        if (target.StartsWith(Path.GetFullPath(Dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(target)) Directory.Delete(target, true);
        Forget(name);
    }

    // ----- recherche des images
    static readonly Dictionary<string, List<(string Rel, string Full, long Size)>> index = new();
    static readonly Dictionary<string, string> found = new();
    public static void Forget(string theme)
    {
        ThemeEngine.Forget(theme);
        lock (index) { index.Remove(theme); foreach (var k in found.Keys.Where(k => k.StartsWith(theme + "|")).ToList()) found.Remove(k); }
    }

    static List<(string Rel, string Full, long Size)> Files(string theme)
    {
        lock (index)
        {
            if (index.TryGetValue(theme, out var l)) return l;
            l = new();
            try
            {
                var dir = Path.Combine(Dir, theme);
                foreach (var f in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".svg") continue;
                    l.Add((f.Substring(dir.Length + 1).Replace('\\', '/').ToLowerInvariant(), f, new FileInfo(f).Length));
                    if (l.Count > 30000) break;
                }
            }
            catch { }
            index[theme] = l; return l;
        }
    }

    static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["snes"] = new[] { "snes", "supernintendo", "superfamicom", "sfc" }, ["n64"] = new[] { "n64", "nintendo64" },
        ["gc"] = new[] { "gamecube", "gcn", "ngc" }, ["wii"] = new[] { "wii" },
        ["ps1"] = new[] { "psx", "ps1", "playstation" }, ["ps2"] = new[] { "ps2", "playstation2" }, ["ps3"] = new[] { "ps3", "playstation3" },
        ["sms"] = new[] { "mastersystem", "sms" }, ["md"] = new[] { "megadrive", "genesis" }, ["saturn"] = new[] { "saturn" }, ["dc"] = new[] { "dreamcast" },
    };
    public static string KeyOfTab(string tab) => tab switch
    {
        "SNES" => "snes", "N64" => "n64", "GameCube" => "gc", "Wii" => "wii", "PS1" => "ps1", "PS2" => "ps2", "PS3" => "ps3",
        "Master System" => "sms", "Mega Drive" => "md", "Saturn" => "saturn", "Dreamcast" => "dc", _ => null
    };

    static bool Matches(string key, string[] toks)
    {
        foreach (var a in Aliases[key])
        {
            if (!toks.Contains(a)) continue;
            if (a == "playstation" && toks.Any(t => t is "2" or "3" or "4" or "5" or "vita" or "portable" or "psp")) continue;          // « playstation 2 » n'est pas la PS1
            return true;
        }
        return false;
    }

    /// <summary>Chemin de l'image d'une console dans le thème : kind = "logo" ou "bg". Null si le thème n'en a pas (en PNG / JPG).</summary>
    public static string Asset(string theme, string key, string kind)
    {
        if (string.IsNullOrEmpty(theme) || key == null || !Aliases.ContainsKey(key)) return null;
        var ck = theme + "|" + key + "|" + kind;
        lock (index) if (found.TryGetValue(ck, out var hit)) return hit;
        string best = null;
        try
        {
            var cands = new List<(string Full, int Score, long Size)>();
            foreach (var f in Files(theme))
            {
                var toks = Regex.Split(f.Rel, @"[^a-z0-9]+").Where(t => t.Length > 0).ToArray();
                if (!Matches(key, toks)) continue;
                bool isLogo = toks.Contains("logo") || toks.Contains("logos") || toks.Contains("wheel") || toks.Contains("marquee");
                bool isBg = toks.Contains("background") || toks.Contains("backgrounds") || toks.Contains("bg") || toks.Contains("fanart");
                bool junk = toks.Contains("controller") || toks.Contains("controllers") || toks.Contains("icon") || toks.Contains("icons") || toks.Contains("button") || toks.Contains("buttons") || toks.Contains("thumb") || toks.Contains("thumbs");
                if (junk) continue;
                if (kind == "logo") { if (!isLogo) continue; cands.Add((f.Full, f.Rel.EndsWith(".png") ? 2 : 1, f.Size)); }
                else { if (isLogo || f.Rel.EndsWith(".svg")) continue; cands.Add((f.Full, isBg ? 2 : 1, f.Size)); }
            }
            var pick = cands.OrderByDescending(c => c.Score).ThenByDescending(c => kind == "bg" ? c.Size : -c.Size).FirstOrDefault();
            best = pick.Full;
        }
        catch { }
        lock (index) found[ck] = best;
        return best;
    }

    /// <summary>Élément WPF affichant une image du thème (SVG par SharpVectors, sinon PNG / JPG) dans une boîte w × h, proportions gardées.</summary>
    public static FrameworkElement Visual(string path, double w, double h, int decodeWidth)
    {
        try
        {
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                return new SharpVectors.Converters.SvgViewbox { Source = new Uri(path, UriKind.Absolute), Width = w, Height = h, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            var bi = Load(path, decodeWidth); if (bi == null) return null;
            return new Image { Source = bi, Width = w, Height = h, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }
        catch { return null; }
    }

    public static BitmapImage Load(string path, int decodeWidth)
    {
        try
        {
            var b = new BitmapImage(); b.BeginInit(); b.UriSource = new Uri(path); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = decodeWidth; b.EndInit(); b.Freeze(); return b;
        }
        catch { return null; }
    }
}
