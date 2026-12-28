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
        new("nes", "NES", "NES (RetroArch)", "18", new[] { "retroarch.exe" },
            new[] { ".nes", ".unf", ".unif" }, p => new[] { "-L", @"cores\nestopia_libretro.dll", "-f", p }),
        new("neo", "Neo Geo", "Neo Geo (RetroArch)", "80", new[] { "retroarch.exe" },
            new[] { ".zip" }, p => new[] { "-L", @"cores\fbneo_libretro.dll", "-f", p }),
        new("arcade", "Arcade", "Arcade (TeknoParrot + ROM)", "52", new[] { "TeknoParrotUi.exe" },
            new[] { ".zip" }, p => new[] { "--profile=" + System.IO.Path.GetFileName(p) }),          // pas de fichier de jeu : les jeux sont les profils configurés de TeknoParrot (dossier UserProfiles)
        new("pce", "PC Engine", "PC Engine (RetroArch)", "86", new[] { "retroarch.exe" },
            new[] { ".pce", ".sgx", ".cue", ".chd" }, p => new[] { "-L", @"cores\mednafen_pce_fast_libretro.dll", "-f", p }),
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
        if (ext is ".nes" or ".unf" or ".unif") return "nes";
        if (ext is ".pce" or ".sgx") return "pce";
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
        if (H(@"(^|[\\ _\-\.])(gba|ds|3ds)([\\ _\-\.]|$)")) return null;
        if (H(@"(^|[\\ _\-\.])(saturn|sega ?saturn)([\\ _\-\.]|$)")) return "saturn";
        if (H(@"(^|[\\ _\-\.])(dreamcast|sega ?dreamcast|dc)([\\ _\-\.]|$)")) return "dc";
        if (H(@"(^|[\\ _\-\.])(mega ?drive|megadrive|genesis|sega ?genesis|md)([\\ _\-\.]|$)")) return "md";
        if (H(@"(^|[\\ _\-\.])(master ?system|mastersystem|sms)([\\ _\-\.]|$)")) return "sms";
        if (ext == ".md") return null;
        if (H(@"(^|[\\ _\-\.])(psp|playstation ?portable)([\\ _\-\.]|$)")) return "psp";
        if (H(@"(^|[\\ _\-\.])(ps2|playstation ?2)([\\ _\-\.]|$)")) return "ps2";
        if (H(@"(^|[\\ _\-\.])(ps1|psx|psone|ps ?one|playstation ?1|playstation)([\\ _\-\.]|$)")) return "ps1";
        if (H(@"(^|[\\ _\-\.])(snes|super ?nintendo|super ?famicom|super ?nes|sfc)([\\ _\-\.]|$)")) return "snes";
        if (H(@"(^|[\\ _\-\.])(nes|famicom|nintendo ?entertainment ?system)([\\ _\-\.]|$)")) return "nes";
        if (H(@"(^|[\\ _\-\.])(neo[ _\-]?geo)(?![ _\-\.]?(pocket|ngp|cd))([\\ _\-\.]|$)")) return "neo";
        if (H(@"(^|[\\ _\-\.])(arcade|mame|fbneo|fba|finalburn|cps[123]?)([\\ _\-\.]|$)")) return "arcade";          // ROM d'arcade (MAME / FBNeo) : lues par RetroArch (cœur FBNeo)
        if (H(@"(^|[\\ _\-\.])(pc[ _\-]?engine|pce|turbo ?grafx( ?16)?|tg-?16|supergrafx)([\\ _\-\.]|$)")) return "pce";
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

    static readonly Dictionary<string, string> NeoNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mslug"] = "Metal Slug", ["mslug2"] = "Metal Slug 2", ["mslug3"] = "Metal Slug 3", ["mslug4"] = "Metal Slug 4", ["mslug5"] = "Metal Slug 5", ["mslugx"] = "Metal Slug X",
        ["kof94"] = "The King of Fighters '94", ["kof95"] = "The King of Fighters '95", ["kof96"] = "The King of Fighters '96", ["kof97"] = "The King of Fighters '97", ["kof98"] = "The King of Fighters '98",
        ["kof99"] = "The King of Fighters '99", ["kof2000"] = "The King of Fighters 2000", ["kof2001"] = "The King of Fighters 2001", ["kof2002"] = "The King of Fighters 2002", ["kof2003"] = "The King of Fighters 2003",
        ["samsho"] = "Samurai Shodown", ["samsho2"] = "Samurai Shodown II", ["samsho3"] = "Samurai Shodown III", ["samsho4"] = "Samurai Shodown IV", ["samsho5"] = "Samurai Shodown V",
        ["fatfury1"] = "Fatal Fury", ["fatfury2"] = "Fatal Fury 2", ["fatfursp"] = "Fatal Fury Special", ["fatfury3"] = "Fatal Fury 3", ["rbff1"] = "Real Bout Fatal Fury", ["rbff2"] = "Real Bout Fatal Fury 2", ["rbffspec"] = "Real Bout Fatal Fury Special",
        ["garou"] = "Garou: Mark of the Wolves", ["lastblad"] = "The Last Blade", ["lastbld2"] = "The Last Blade 2", ["aof"] = "Art of Fighting", ["aof2"] = "Art of Fighting 2", ["aof3"] = "Art of Fighting 3",
        ["wh1"] = "World Heroes", ["wh2"] = "World Heroes 2", ["wh2j"] = "World Heroes 2 Jet", ["whp"] = "World Heroes Perfect", ["sengoku"] = "Sengoku", ["sengoku2"] = "Sengoku 2", ["sengoku3"] = "Sengoku 3",
        ["ssideki"] = "Super Sidekicks", ["ssideki2"] = "Super Sidekicks 2", ["ssideki3"] = "Super Sidekicks 3", ["ssideki4"] = "The Ultimate 11", ["bjourney"] = "Blue's Journey", ["pulstar"] = "Pulstar",
        ["twinspri"] = "Twinkle Star Sprites", ["puzzledp"] = "Puzzle Bobble", ["pbobblen"] = "Puzzle Bobble", ["bstars"] = "Baseball Stars Professional", ["bstars2"] = "Baseball Stars 2", ["neodrift"] = "Neo Drift Out",
        ["ncombat"] = "Ninja Combat", ["nam1975"] = "NAM-1975", ["cyberlip"] = "Cyber-Lip", ["mutnat"] = "Mutation Nation", ["ridhero"] = "Riding Hero", ["roboarmy"] = "Robo Army", ["viewpoint"] = "Viewpoint",
        ["wjammers"] = "Windjammers", ["tpgolf"] = "Top Player's Golf", ["lresort"] = "Last Resort", ["magdrop2"] = "Magical Drop II", ["magdrop3"] = "Magical Drop III", ["zedblade"] = "Zed Blade",
        ["shocktro"] = "Shock Troopers", ["shocktr2"] = "Shock Troopers 2nd Squad", ["rotd"] = "Rage of the Dragons", ["matrim"] = "Power Instinct Matrimelee", ["breakers"] = "Breakers", ["ganryu"] = "Ganryu",
        ["kizuna"] = "Fight Fever", ["karnovr"] = "Karnov's Revenge", ["doubledr"] = "Double Dragon", ["turfmast"] = "Neo Turf Masters", ["3countb"] = "3 Count Bout", ["fightfev"] = "Fight Fever",
        ["spinmast"] = "Spin Master", ["crsword"] = "Crossed Swords", ["trally"] = "Thrash Rally", ["burningf"] = "Burning Fight", ["pspikes2"] = "Power Spikes II", ["ironclad"] = "Ironclad",
        ["gpilots"] = "Ghost Pilots", ["sonicwi2"] = "Aero Fighters 2", ["sonicwi3"] = "Aero Fighters 3", ["goalx3"] = "Goal! Goal! Goal!", ["nitd"] = "Nightmare in the Dark", ["strhoop"] = "Street Hoop",
        ["overtop"] = "Over Top", ["bangbead"] = "Bang Bead", ["blazstar"] = "Blazing Star", ["gowcaizr"] = "Voltage Fighter Gowcaizer", ["kabukikl"] = "Far East of Eden: Kabuki Klash", ["savagere"] = "Savage Reign",
        ["mahretsu"] = "Mahjong Kyoretsuden", ["neomrdo"] = "Neo Mr. Do!", ["flipshot"] = "Battle Flip Shot", ["legendos"] = "Legend of Success Joe", ["eightman"] = "Eight Man", ["alpham2"] = "Alpha Mission II",
        ["janshin"] = "Janshin Densetsu", ["maglord"] = "Magician Lord", ["joyjoy"] = "Puzzled", ["quizkof"] = "Quiz King of Fighters", ["tophuntr"] = "Top Hunter", ["superspy"] = "The Super Spy", ["lbowling"] = "League Bowling",
    };
    static readonly Dictionary<string, string> ArcadeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sf2"] = "Street Fighter II: The World Warrior", ["sf2ce"] = "Street Fighter II': Champion Edition", ["sf2hf"] = "Street Fighter II' Turbo: Hyper Fighting", ["ssf2"] = "Super Street Fighter II", ["ssf2t"] = "Super Street Fighter II Turbo",
        ["sfa"] = "Street Fighter Alpha", ["sfa2"] = "Street Fighter Alpha 2", ["sfa3"] = "Street Fighter Alpha 3", ["sfiii"] = "Street Fighter III: New Generation", ["sfiii2"] = "Street Fighter III 2nd Impact", ["sfiii3"] = "Street Fighter III 3rd Strike",
        ["ffight"] = "Final Fight", ["kod"] = "The King of Dragons", ["knights"] = "Knights of the Round", ["captcomm"] = "Captain Commando", ["dino"] = "Cadillacs and Dinosaurs", ["punisher"] = "The Punisher", ["wof"] = "Warriors of Fate",
        ["1944"] = "1944: The Loop Master", ["19xx"] = "19XX: The War Against Destiny", ["1943"] = "1943: The Battle of Midway", ["1942"] = "1942", ["ghouls"] = "Ghouls'n Ghosts", ["ghostsn"] = "Ghosts'n Goblins", ["gng"] = "Ghosts'n Goblins", ["strider"] = "Strider",
        ["mshvsf"] = "Marvel Super Heroes vs. Street Fighter", ["xmvsf"] = "X-Men vs. Street Fighter", ["xmcota"] = "X-Men: Children of the Atom", ["msh"] = "Marvel Super Heroes", ["mvsc"] = "Marvel vs. Capcom", ["vsav"] = "Vampire Savior", ["dstlk"] = "Darkstalkers", ["nwarr"] = "Night Warriors: Darkstalkers' Revenge",
        ["megaman"] = "Mega Man: The Power Battle", ["pacman"] = "Pac-Man", ["mspacman"] = "Ms. Pac-Man", ["galaga"] = "Galaga", ["dkong"] = "Donkey Kong", ["dkongjr"] = "Donkey Kong Jr.", ["digdug"] = "Dig Dug", ["frogger"] = "Frogger", ["invaders"] = "Space Invaders", ["asteroid"] = "Asteroids",
        ["defender"] = "Defender", ["joust"] = "Joust", ["robotron"] = "Robotron: 2084", ["bublbobl"] = "Bubble Bobble", ["rtype"] = "R-Type", ["rtype2"] = "R-Type II", ["gradius"] = "Gradius", ["tmnt"] = "Teenage Mutant Ninja Turtles", ["simpsons"] = "The Simpsons", ["xmen"] = "X-Men", ["ssriders"] = "Sunset Riders",
        ["outrun"] = "Out Run", ["kov"] = "Knights of Valour", ["ddonpach"] = "DoDonPachi", ["donpachi"] = "DonPachi", ["mk"] = "Mortal Kombat", ["mk2"] = "Mortal Kombat II", ["umk3"] = "Ultimate Mortal Kombat 3", ["nbajam"] = "NBA Jam", ["smashtv"] = "Smash T.V.", ["gauntlet"] = "Gauntlet",
    };
    static readonly HashSet<string> ArcadeBios = new(StringComparer.OrdinalIgnoreCase) { "neogeo", "pgm", "decocass", "ym2608", "midssio", "nmk004", "skns", "isgsm", "qsound", "cchip", "namcoc69", "namcoc70", "namcoc75", "hng64", "aes", "coleco", "msx", "spectrum", "fdsbios", "ngp", "ngpc", "spec128", "tms5220", "stvbios", "cps3", "timecrs4", "tsf1-ha" };          // + jeux Namco System 246/256/357 : TeknoParrot seulement (pas FBNeo)
    static string NeoName(string t) => NeoNames.TryGetValue((t ?? "").Trim(), out var n) ? n : ArcadeNames.TryGetValue((t ?? "").Trim(), out var n2) ? n2 : t;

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
            if (ext == ".zip" && key != "snes" && key != "neo" && key != "arcade") continue;
            if (key == "arcade" && ArcadeBios.Contains(System.IO.Path.GetFileNameWithoutExtension(f))) continue;          // BIOS (neogeo.zip, pgm.zip…) : pas un jeu
            if (key == "neo" && System.IO.Path.GetFileNameWithoutExtension(f).Equals("neogeo", StringComparison.OrdinalIgnoreCase)) continue;          // neogeo.zip = le BIOS, pas un jeu
            if (ext == ".iso" && key == "wii" && !Regex.IsMatch(f, @"wii|game ?cube|(^|[\\ _\-\.])gc([\\ _\-\.]|$)|dolphin", RegexOptions.IgnoreCase)) continue;      // un .iso n'est pris que dans un dossier Wii / GameCube
            var title = CleanTitle(f);
            if (key == "neo" || key == "arcade") title = NeoName(title);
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
            if (key == "arcade" && ArcadeBios.Contains(System.IO.Path.GetFileNameWithoutExtension(f))) continue;
            var title = CleanTitle(f);
            if (key == "arcade") title = NeoName(title);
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
        Add(@"C:\Emulateurs"); Add(@"C:\Emulators"); Add(@"C:\Emulation"); Add(@"C:\TeknoParrot"); Add(@"D:\TeknoParrot"); Add(@"F:\TeknoParrot");
        try { var tpf = System.IO.Path.Combine(Paths.Data, "teknoparrot_dir.txt"); if (File.Exists(tpf)) Add(File.ReadAllLines(tpf).FirstOrDefault(l => l.Trim().Length > 0)?.Trim().Trim('"')); } catch { }          // dossier de TeknoParrot indiqué à la main (1re ligne de ce fichier)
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
