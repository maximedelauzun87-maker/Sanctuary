using System.IO;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Un jeu émulé (PS1, PS2, PSP, SNES, Wii) trouvé dans le dossier des ROM, relié (si possible) à sa fiche IGDB.</summary>
public class EmuEntry
{
    [JsonPropertyName("console")] public string Console { get; set; } = "";     // ps1, ps2, psp, snes, wii
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("game")] public Game Game { get; set; }
    [JsonPropertyName("searched")] public bool Searched { get; set; }
}

public class EmuCache
{
    [JsonPropertyName("entries")] public List<EmuEntry> Entries { get; set; } = new();
    static string FilePath => System.IO.Path.Combine(Paths.Data, "emu_roms.json");
    public static EmuCache Load() { var c = Json.Read<EmuCache>(FilePath) ?? new EmuCache(); c.Entries ??= new(); return c; }
    public void Save() => Json.Write(FilePath, this);
}

/// <summary>Définition d'une console émulée : émulateur, extensions de ROM, plateforme IGDB.</summary>
public record EmuDef(string Key, string Collection, string Label, string IgdbPlatform, string[] Exes, string[] Exts, Func<string, string[]> Args);

public static class Emulators
{
    public static readonly EmuDef[] All =
    {
        new("ps1", "PS1", "PlayStation 1 (DuckStation)", "7", new[] { "duckstation-qt-x64-ReleaseLTCG.exe", "duckstation-qt-x64-ReleaseLTCG-SSE2.exe", "duckstation-nogui-x64-ReleaseLTCG.exe", "duckstation-qt.exe" },
            new[] { ".cue", ".chd", ".pbp", ".ecm", ".m3u" }, p => new[] { "-batch", "-fullscreen", "--", p }),
        new("ps2", "PS2", "PlayStation 2 (PCSX2)", "8", new[] { "pcsx2-qt.exe", "pcsx2-qtx64-avx2.exe", "pcsx2-qtx64.exe", "pcsx2.exe" },
            new[] { ".iso", ".chd", ".cso", ".gz", ".mdf", ".zso", ".img", ".bin" }, p => new[] { "-batch", "-fullscreen", "--", p }),
        new("psp", "PSP", "PSP (PPSSPP)", "38", new[] { "PPSSPPWindows64.exe", "PPSSPPWindows.exe", "PPSSPPSDL.exe" },
            new[] { ".iso", ".cso", ".pbp" }, p => new[] { p, "--fullscreen" }),
        new("snes", "SNES", "Super Nintendo (RetroArch)", "19", new[] { "retroarch.exe" },
            new[] { ".sfc", ".smc", ".fig", ".swc", ".zip" }, p => new[] { "-L", @"cores\snes9x_libretro.dll", "-f", p }),
        new("n64", "N64", "Nintendo 64 (RetroArch)", "4", new[] { "retroarch.exe" },
            new[] { ".z64", ".n64", ".v64" }, p => new[] { "-L", @"cores\mupen64plus_next_libretro.dll", "-f", p }),
        new("md", "Mega Drive", "Mega Drive (RetroArch)", "29", new[] { "retroarch.exe" },
            new[] { ".md", ".gen", ".smd" }, p => new[] { "-L", @"cores\genesis_plus_gx_libretro.dll", "-f", p }),
        new("sms", "Master System", "Master System (RetroArch)", "64", new[] { "retroarch.exe" },
            new[] { ".sms" }, p => new[] { "-L", @"cores\genesis_plus_gx_libretro.dll", "-f", p }),
        new("saturn", "Saturn", "Saturn (RetroArch)", "32", new[] { "retroarch.exe" },
            new[] { ".cue", ".chd", ".iso", ".ccd", ".mds" }, p => new[] { "-L", @"cores\mednafen_saturn_libretro.dll", "-f", p }),
        new("dc", "Dreamcast", "Dreamcast (RetroArch)", "23", new[] { "retroarch.exe" },
            new[] { ".gdi", ".cdi", ".chd" }, p => new[] { "-L", @"cores\flycast_libretro.dll", "-f", p }),
        new("wii", "Wii", "Wii (Dolphin)", "5", new[] { "Dolphin.exe" },
            new[] { ".wbfs", ".rvz", ".wad", ".wia", ".gcz", ".gcm", ".ciso", ".iso" }, p => MainWindow.IsGameCubeFile(p) ? new[] { "-b", "-C", "Dolphin.Display.Fullscreen=True", "-C", "GFX.Settings.AspectRatio=1", "-e", p } : new[] { "-b", "-C", "Dolphin.Display.Fullscreen=True", "-e", p }),      // -C : plein écran forcé pour cette partie (GameCube comme Wii)
        new("wiiu", "Wii U", "Wii U (Cemu)", "41", new[] { "Cemu.exe" },
            new[] { ".wua", ".wud", ".wux", ".rpx" }, p => new[] { "-g", p, "-f" }),
    };

    public static EmuDef Of(string key) => All.FirstOrDefault(d => d.Key == key);

    static readonly Regex Ps3Hint = new(@"(^|[\\/ _\-])(ps3|playstation ?3|rpcs3)([\\/ _\-]|$)", RegexOptions.IgnoreCase);

    /// <summary>Console d'une ROM d'après son dossier (ps2, psx, snes…) et son extension ; null si on ne sait pas.</summary>
    public static string ConsoleOf(string path)
    {
        var low = path.ToLowerInvariant().Replace('/', '\\');
        var ext = System.IO.Path.GetExtension(low);
        if (Ps3Hint.IsMatch(low)) return null;
        if (ext is ".sfc" or ".smc" or ".fig" or ".swc") return "snes";
        if (ext is ".z64" or ".n64" or ".v64") return "n64";
        if (ext == ".sms") return "sms";
        if (ext is ".gen" or ".smd") return "md";
        if (ext is ".gdi" or ".cdi") return "dc";
        if (ext == ".md" && IsDocFile(low)) return null;
        if (ext is ".wbfs" or ".rvz" or ".wad" or ".wia" or ".gcz" or ".gcm" or ".ciso") return "wii";
        if (ext is ".wua" or ".wud" or ".wux") return "wiiu";
        if (ext == ".rpx") return low.Contains("\\code\\") && !low.Contains("\\mlc01\\") ? "wiiu" : null;          // jeu Wii U décompressé : dossier du jeu\code\xxx.rpx (les mises à jour de Cemu, dans mlc01, sont ignorées)
        if (ext == ".pbp" || ext == ".cso") return Regex.IsMatch(low, @"ps2|playstation ?2") ? "ps2" : (Regex.IsMatch(low, @"ps1|psx|psone|playstation ?1") ? "ps1" : "psp");
        var dirs = System.IO.Path.GetDirectoryName(low) ?? "";
        bool H(string rx) => Regex.IsMatch(dirs, rx);
        if (H(@"(^|[\\ _\-\.])(wii ?u|cemu)([\\ _\-\.]|$)")) return "wiiu";
        if (H(@"(^|[\\ _\-\.])(nes|gba|ds|3ds)([\\ _\-\.]|$)")) return null;
        if (H(@"(^|[\\ _\-\.])(saturn|sega ?saturn)([\\ _\-\.]|$)")) return "saturn";
        if (H(@"(^|[\\ _\-\.])(dreamcast|sega ?dreamcast|dc)([\\ _\-\.]|$)")) return "dc";
        if (H(@"(^|[\\ _\-\.])(mega ?drive|megadrive|genesis|sega ?genesis|md)([\\ _\-\.]|$)")) return "md";
        if (H(@"(^|[\\ _\-\.])(master ?system|mastersystem|sms)([\\ _\-\.]|$)")) return "sms";
        if (ext == ".md") return null;
        if (H(@"(^|[\\ _\-\.])(psp|playstation ?portable)([\\ _\-\.]|$)")) return "psp";
        if (H(@"(^|[\\ _\-\.])(ps2|playstation ?2)([\\ _\-\.]|$)")) return "ps2";
        if (H(@"(^|[\\ _\-\.])(ps1|psx|psone|ps ?one|playstation ?1|playstation)([\\ _\-\.]|$)")) return "ps1";
        if (H(@"(^|[\\ _\-\.])(snes|super ?nintendo|super ?famicom|sfc)([\\ _\-\.]|$)")) return "snes";
        if (H(@"(^|[\\ _\-\.])(n64|nintendo ?64)([\\ _\-\.]|$)")) return "n64";
        if (H(@"(^|[\\ _\-\.])(wii|gamecube|game ?cube|gc|dolphin)([\\ _\-\.]|$)")) return "wii";
        return null;
    }

    /// <summary>Fichier de documentation (README.md…) : jamais pris pour une ROM Mega Drive.</summary>
    static bool IsDocFile(string path) => Regex.IsMatch(System.IO.Path.GetFileNameWithoutExtension(path) ?? "", @"^(readme|read me|license|licence|changelog|notes?|todo|credits|contributing)\b", RegexOptions.IgnoreCase);

    public static string RomRoot(string configured)
    {
        var p = (configured ?? "").Trim().Trim('"');
        if (p.Length == 0) p = @"F:\";
        return Directory.Exists(p) ? p : "";
    }

    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { "$RECYCLE.BIN", "mlc01", "System Volume Information", "Windows", "Program Files", "Program Files (x86)", "node_modules", ".git" };

    /// <summary>Titre sans région, langue ni numéro de disque : « Final Fantasy VII (Disc 2) », « … - CD2 », « … Disc 3 » donnent un seul jeu.</summary>
    public static string CleanTitle(string path)
    {
        var n = System.IO.Path.GetFileNameWithoutExtension(path);
        if (System.IO.Path.GetExtension(path).Equals(".rpx", StringComparison.OrdinalIgnoreCase)) n = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(path) ?? "") ?? "") ?? n;          // Wii U : le titre est le nom du dossier du jeu (dossier\code\xxx.rpx)
        if (n.Equals("default", StringComparison.OrdinalIgnoreCase)) n = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "") ?? n;          // default.xex : le titre est celui du dossier
        return CleanName(n);
    }

    public static string CleanName(string name)
    {
        var t = Regex.Replace(name, @"\s*[\(\[].*?[\)\]]", "").Replace('_', ' ');
        t = Regex.Replace(t, @"[\s\-–,]*\b(?:disc|disk|cd)\s*\d+(?:\s*(?:of|/)\s*\d+)?\s*$", "", RegexOptions.IgnoreCase);
        return t.Trim(' ', '-', '–', ',');
    }

    /// <summary>Un jeu multi-disques : si un .m3u existe, c'est lui qui est lancé (l'émulateur change de disque tout seul).</summary>
    static void PreferM3u(List<EmuEntry> res, string key, string title, string path)
    {
        if (!path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)) return;
        var e = res.FirstOrDefault(x => x.Console == key && MainWindow.NormName(x.Title) == MainWindow.NormName(title));
        if (e != null) e.Path = path;
    }

    public static List<EmuEntry> Scan(string root, string ps3Folder)
    {
        var res = new List<EmuEntry>(); var seen = new HashSet<string>();
        if (string.IsNullOrEmpty(root)) return res;
        var allExts = All.SelectMany(d => d.Exts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<(string Dir, int Depth)>(); stack.Push((root, 0));
        var files = new List<string>();
        while (stack.Count > 0)
        {
            var (dir, depth) = stack.Pop();
            try
            {
                if (!string.IsNullOrEmpty(ps3Folder) && string.Equals(dir.TrimEnd('\\'), ps3Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var f in Directory.EnumerateFiles(dir)) if (allExts.Contains(System.IO.Path.GetExtension(f))) files.Add(f);
                if (depth < 5) foreach (var d in Directory.EnumerateDirectories(dir)) if (!SkipDirs.Contains(System.IO.Path.GetFileName(d))) stack.Push((d, depth + 1));
            }
            catch { }
        }
        foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var key = ConsoleOf(f); if (key == null) continue;
            var def = Of(key); var ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
            if (!def.Exts.Contains(ext)) continue;
            if (ext == ".zip" && key != "snes") continue;
            if (ext == ".iso" && key == "wii" && !Regex.IsMatch(f, @"wii|game ?cube|(^|[\\ _\-\.])gc([\\ _\-\.]|$)|dolphin", RegexOptions.IgnoreCase)) continue;      // un .iso n'est pris que dans un dossier Wii / GameCube
            var title = CleanTitle(f);
            if (title.Length < 2 || MainWindow.IsJunkName(title)) continue;
            if (!seen.Add(key + "|" + MainWindow.NormName(title))) { PreferM3u(res, key, title, f); continue; }          // plusieurs disques / formats du même jeu : une seule entrée
            res.Add(new EmuEntry { Console = key, Title = title, Path = f });
        }
        return res;
    }

    /// <summary>Toutes les ROM d'un dossier choisi pour une console précise (le nom du dossier n'a pas besoin d'indiquer la console).</summary>
    public static List<EmuEntry> ScanDir(string folder, string key)
    {
        var res = new List<EmuEntry>(); var def = Of(key); var seen = new HashSet<string>();
        if (def == null || string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return res;
        var stack = new Stack<(string Dir, int Depth)>(); stack.Push((folder, 0));
        var files = new List<string>();
        while (stack.Count > 0)
        {
            var (dir, depth) = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir)) if (def.Exts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()) && !(System.IO.Path.GetExtension(f).Equals(".md", StringComparison.OrdinalIgnoreCase) && IsDocFile(f))) files.Add(f);
                if (depth < 5) foreach (var d in Directory.EnumerateDirectories(dir)) if (!SkipDirs.Contains(System.IO.Path.GetFileName(d))) stack.Push((d, depth + 1));
            }
            catch { }
        }
        foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var title = CleanTitle(f);
            if (title.Length < 2 || MainWindow.IsJunkName(title)) continue;
            if (!seen.Add(MainWindow.NormName(title))) { PreferM3u(res, key, title, f); continue; }
            res.Add(new EmuEntry { Console = key, Title = title, Path = f });
        }
        return res;
    }

    /// <summary>Cherche l'émulateur installé (près des ROM, de RPCS3, dans Program Files, Bureau, Téléchargements…).</summary>
    public static string FindExe(EmuDef def, string romRoot, string rpcs3Path)
    {
        var roots = new List<string>();
        void Add(string p) { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !roots.Contains(p, StringComparer.OrdinalIgnoreCase)) roots.Add(p); }
        var r3 = (rpcs3Path ?? "").Trim().Trim('"').TrimEnd('\\');
        for (var p = r3; !string.IsNullOrEmpty(p); )          // « C:\Users\x\Emulateur PS3\rpcs3-… » : on regarde aussi les dossiers au-dessus
        {
            var par = System.IO.Path.GetDirectoryName(p); if (string.IsNullOrEmpty(par) || par.Length <= 3) break;
            Add(par); p = par; if (roots.Count > 3) break;
        }
        Add(romRoot);
        if (!string.IsNullOrEmpty(romRoot)) { try { foreach (var d in Directory.EnumerateDirectories(romRoot)) if (!SkipDirs.Contains(System.IO.Path.GetFileName(d))) Add(d); } catch { } }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)); Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents"));
        Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Emulateurs"));
        Add(@"C:\Emulateurs"); Add(@"C:\Emulators"); Add(@"C:\Emulation");
        foreach (var exe in def.Exes)                 // dans l'ordre de préférence
            foreach (var root in roots)
            {
                try
                {
                    var hit = Directory.EnumerateFiles(root, exe, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault();
                    if (hit != null) return hit;
                }
                catch { }
            }
        return null;
    }
}
