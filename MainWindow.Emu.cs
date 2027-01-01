using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Jeux émulés (PS1, PS2, PSP, SNES, Wii) : scan du dossier des ROM, fiches IGDB, collections « Émulation » et lancement par l'émulateur.</summary>
public partial class MainWindow
{
    EmuCache emuCache = EmuCache.Load();
    bool emuBusy;

    // ---- pas de pointeur de souris dans le jeu : masqué tant qu'un émulateur est au premier plan, rétabli ensuite
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CreateCursor(IntPtr hInst, int xHot, int yHot, int w, int h, byte[] andPlane, byte[] xorPlane);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr hcur, uint id);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct RectI { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RectI r);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    bool cursorHidden; System.Windows.Threading.DispatcherTimer cursorTimer;

    void StartEmuCursorWatch()
    {
        try { SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); } catch { }          // au cas où une fermeture brutale aurait laissé le pointeur masqué
        try
        {
            var bat = Path.Combine(Paths.Data, "Restaurer_curseur.bat");          // double-clic : remet le pointeur Windows si un jeu l'a laissé caché
            if (!File.Exists(bat)) File.WriteAllText(bat, "@echo off\r\npowershell -NoProfile -Command \"Add-Type -MemberDefinition '[DllImport(\\\"user32.dll\\\")] public static extern bool SystemParametersInfo(uint a,uint b,IntPtr c,uint d);' -Name W -Namespace S; [S.W]::SystemParametersInfo(0x57,0,[IntPtr]::Zero,0)\"\r\n", System.Text.Encoding.ASCII);
        }
        catch { }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShowCursorBack();
        cursorTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        cursorTimer.Tick += (_, _) =>
        {
            try
            {
                bool want = false;
                if (AnyEmulatorRunning())
                {
                    var h = BpGetFg(); uint pid = 0; if (h != IntPtr.Zero) BpGetPid(h, out pid);
                    if (pid != 0 && pid != (uint)Environment.ProcessId)
                    {
                        var n = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
                        want = n.StartsWith("rpcs3") || n.StartsWith("duckstation") || n.StartsWith("pcsx2") || n.StartsWith("ppsspp") || n.StartsWith("snes9x") || n.StartsWith("rmg") || n.StartsWith("retroarch") || n.StartsWith("xenia") || n.StartsWith("bsnes") || n.StartsWith("mesen") || n.StartsWith("dolphin") || n.StartsWith("cemu");
                        // seulement quand le jeu est en plein écran : dans une fenêtre normale (menus de l'émulateur) le pointeur reste visible
                        if (want) want = GetWindowRect(h, out var rc) && rc.Right - rc.Left >= GetSystemMetrics(0) - 2 && rc.Bottom - rc.Top >= GetSystemMetrics(1) - 2;
                    }
                }
                // filet de sécurité : Big Picture absent ou en arrière-plan et aucune boîte pilotée à la manette -> le pointeur Windows doit être visible
                if (!want && !cursorHidden && SteamDialogPad.IsHidden && !SteamDialogPad.Active && !(bigWin != null && bigWin.IsVisible && bigWin.IsActive)) SteamDialogPad.ForceRestore();
                if (want && !cursorHidden) HideCursorNow();
                else if (!want && cursorHidden) ShowCursorBack();
                if (!want && cursorHidden) ShowCursorBack();
                try { EmuBackupTick(); } catch { }
                var cwant = TimeSpan.FromMilliseconds(want || cursorHidden || AnyEmulatorRunning() ? 700 : 2500);          // aucun émulateur : on ne regarde que toutes les 2,5 s
                if (cursorTimer.Interval != cwant) cursorTimer.Interval = cwant;
            }
            catch { }
        };
        cursorTimer.Start();
    }

    void HideCursorNow()
    {
        try
        {
            foreach (uint id in new uint[] { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650 })
            {
                var and = new byte[128]; Array.Fill(and, (byte)0xFF);            // 32 x 32 : masque « tout transparent »
                var xor = new byte[128];
                var c = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, xor);
                if (c != IntPtr.Zero) SetSystemCursor(c, id);
            }
            cursorHidden = true;
        }
        catch { }
    }

    void ShowCursorBack()
    {
        try { SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); } catch { }            // SPI_SETCURSORS : recharge les pointeurs de Windows
        cursorHidden = false;
    }

    /// <summary>Seul RPCS3 gère de l'émulation dans Sanctuary : les ROM PS1 / PS2 / PSP / SNES / Wii ne sont plus lues.</summary>
    const bool OtherEmulators = true;
    /// <summary>Consoles dont l'émulateur est géré par Sanctuary (en plus de RPCS3).</summary>
    internal static readonly HashSet<string> EmuEnabled = new() { "ps1", "ps2", "wii", "wiiu", "snes", "n64", "md", "sms", "saturn", "dc", "nes", "neo", "pce" };      // Wii / GameCube : Dolphin ; Wii U : Cemu

    readonly Dictionary<string, EmuEntry> emuOfCache = new(); int emuOfSig; long emuOfAt;
    /// <summary>Entrée d'émulateur d'un jeu. Les réponses sont gardées 5 s (et jusqu'au prochain changement de la liste) : cette recherche est appelée plusieurs fois par jeu quand on recalcule les boutons de toute la bibliothèque.</summary>
    internal EmuEntry EmuEntryOf(Game g)
    {
        if (!OtherEmulators || g == null || emuCache.Entries.Count == 0) return null;
        if (SeparatedFromRom(g)) return null;          // recompilation et version boutique / console (Xbox, Steam…) : fiches à part (sauf choix contraire fait à la main), la ROM du même nom a la sienne
        lock (emuOfCache)
        {
            int sig = emuCache.Entries.Count ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(emuCache.Entries); long now = Environment.TickCount64;
            if (sig != emuOfSig || now - emuOfAt > 5000) { emuOfCache.Clear(); emuOfSig = sig; emuOfAt = now; }
            var key = g.Id + "|" + g.Name;
            if (emuOfCache.TryGetValue(key, out var hit)) return hit;
            var r = EmuEntryOfCore(g);
            if (r == null && emuKept.TryGetValue(g.Id, out var kp)) { r = emuCache.Entries.FirstOrDefault(x => string.Equals(x.Path, kp, StringComparison.OrdinalIgnoreCase) && EmuEnabled.Contains(x.Console)); if (r != null && EmuManualRemoved(r.Console, g.Id)) r = null; }
            emuOfCache[key] = r; return r;
        }
    }

    /// <summary>Le numéro est celui d'une fiche de ma bibliothèque (une ROM dont le numéro IGDB est celui d'une autre fiche de la bibliothèque lui appartient).</summary>
    bool LibHasId(int id) { try { return lib.Games.ContainsKey(id.ToString()); } catch { return false; } }          // sans verrou : appelé sous le verrou du cache des ROM

    EmuEntry EmuEntryOfCore(Game g)
    {
        if (!OtherEmulators) return null;
        if (g == null || emuCache.Entries.Count == 0) return null;
        var keys = new HashSet<string>((g.Platforms ?? new()).Concat(g.PlatKeys ?? new()).Select(p => PlatformIcons.KeyOf(p ?? "")));
        var byIds = emuCache.Entries.Where(x => EmuEnabled.Contains(x.Console) && x.Game != null && x.Game.Id == g.Id).ToList();
        var byId = byIds.FirstOrDefault(x => keys.Contains(x.Console)) ?? byIds.FirstOrDefault();          // même fiche pour deux consoles (N64 et Wii) : celle de la plateforme de la fiche
        if (byId != null) return byId;
        var man = ManualRom(g); if (man != null) return man;          // ROM liée à la main (fiche d'un autre titre que la ROM)
        var n = NormName(g.Name);
        if (n.Length < 3) return null;
        // même nom ET même console quand la fiche en indique une
        // règle unique du rapprochement par le nom : nom identique, ROM pas déjà attribuée à une autre fiche (par son numéro), et console de la ROM parmi les plateformes de la fiche
        var cands = emuCache.Entries.Where(x => EmuEnabled.Contains(x.Console) && (x.Game == null || x.Game.Id == g.Id || !LibHasId(x.Game.Id)) && (NormName(x.Title) == n || (x.Game != null && NormName(x.Game.Name) == n))).ToList();
        var pkeys = new HashSet<string>((g.Platforms ?? new()).Select(p => PlatformIcons.KeyOf(p ?? "")));
        var hit = cands.FirstOrDefault(x => pkeys.Contains(x.Console)) ?? cands.FirstOrDefault(x => keys.Contains(x.Console));
        if (hit != null) return hit;
        if (pkeys.Any(k => Emulators.Of(k) != null)) return null;          // la fiche indique d'autres consoles d'émulation que celle de la ROM (GoldenEye N64 / Wii) : pas de rapprochement
        return cands.Select(x => x.Console).Distinct().Count() == 1 ? cands[0] : null;          // fiche sans console connue : seulement s'il n'y a qu'une ROM possible
    }

    /// <summary>Émulateur de cette console : celui choisi, sinon celui qu'on trouve tout seul ; null s'il n'y en a pas.</summary>
    internal string EmuExeFor(string console)
    {
        var def = Emulators.Of(console); if (def == null) return null;
        if (cfg.EmuExes.TryGetValue(console, out var p) && File.Exists(p) && def.Exes.Any(x => string.Equals(x, Path.GetFileName(p), StringComparison.OrdinalIgnoreCase))) return p;          // l'ancien Snes9x / RMG enregistré est ignoré : SNES et N64 passent par RetroArch
        var found = Emulators.FindExe(def, Emulators.RomRoot(cfg.RomRoot), cfg.Rpcs3Path);
        if (found != null) { cfg.EmuExes[console] = found; cfg.Save(); LogAdd($"Émulateur {def.Label} trouvé : {found}"); }
        return found;
    }


    static string ArcadeRaFlag => Path.Combine(Paths.Data, "arcade_retroarch_mame.txt");
    static readonly HashSet<string> FlycastArcadeNames = new(StringComparer.OrdinalIgnoreCase) { "18wheelr", "18wheels", "hotd2", "hotd2o", "confmiss", "f355", "f355twin", "vf4evo", "derbyoc", "slashout", "zombrevo", "deathcox", "dybbnao", "ggxx", "ggxxrl", "mvsc2", "kofnw", "ngbc", "demofist", "fotns", "salmankt", "rumblef", "sprtjam", "samba", "kofxi", "trizeal" };
    /// <summary>Jeu Naomi / Atomiswave : lancé avec le cœur Flycast. Noms connus + ceux que tu écris (un par ligne) dans arcade_flycast.txt des données de Sanctuary.</summary>
    static bool IsFlycastArcade(string path)
    {
        try
        {
            var n = Path.GetFileNameWithoutExtension(path) ?? "";
            if (FlycastArcadeNames.Contains(n)) return true;
            var f = Path.Combine(Paths.Data, "arcade_flycast.txt");
            return File.Exists(f) && File.ReadAllLines(f).Any(l => string.Equals(l.Trim(), n, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }
    /// <summary>Copie naomi.zip / awbios.zip (ton BIOS, rangé à côté du jeu) dans le dossier system\dc de RetroArch s'ils n'y sont pas.</summary>
    static void CopyNaomiBios(string retroExe, string romPath)
    {
        try
        {
            var dst = Path.Combine(Path.GetDirectoryName(retroExe), "system", "dc"); Directory.CreateDirectory(dst);
            foreach (var bios in new[] { "naomi.zip", "awbios.zip" })
            {
                var src = Path.Combine(Path.GetDirectoryName(romPath) ?? "", bios);
                if (File.Exists(src) && !File.Exists(Path.Combine(dst, bios))) File.Copy(src, Path.Combine(dst, bios));
            }
        }
        catch { }
    }
    static bool ArcadeRetroMame() { try { return File.Exists(ArcadeRaFlag); } catch { return false; } }

    static bool ArcadeUseMame = false;          // false : les jeux d'arcade se lancent avec RetroArch (cœur FBNeo) ; true : MAME autonome s'il est installé

    /// <summary>Lance le jeu dans son émulateur. Renvoie un message d'erreur ou null.</summary>
    internal string LaunchEmu(Game g)
    {
        var entry = EmuEntryOf(g); if (entry == null) return "ROM introuvable.";
        bool arcFly = entry.Console == "arcade" && IsFlycastArcade(entry.Path);          // jeu Naomi / Atomiswave : cœur Flycast de RetroArch
        bool arcRaMame = !arcFly && entry.Console == "arcade" && ArcadeRetroMame();
        if (!arcRaMame && !arcFly && ArcadeUseMame && entry.Console == "arcade" && (entry.Path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) && ((cfg.EmuExes.TryGetValue("mame", out var mameExe) && File.Exists(mameExe)) || (mameExe = EmuExeFor("arcade")) != null)) return LaunchMame(g, mameExe, entry);          // MAME installé : il lit les ROM d'arcade
        if (entry.Console == "arcade" && (entry.Path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))) entry = new EmuEntry { Console = "neo", Title = entry.Title, Path = entry.Path, Game = entry.Game, Searched = entry.Searched };          // ROM d'arcade : RetroArch + cœur FBNeo
        StartSindenIfNeeded(g);
        var def = Emulators.Of(entry.Console);
        if (!File.Exists(entry.Path)) return "ROM introuvable : " + entry.Path;
        var exe = EmuExeFor(entry.Console);
        lastEmuGame = g; lastEmuGameAt = DateTime.Now;          // dernier jeu émulé lancé depuis Sanctuary (l'overlay s'en sert)
        if (exe == null)
        {
            // pas d'émulateur : on le télécharge, puis on lance le jeu
            SetStatus($"⬇ {def.Label} : téléchargement avant le lancement…");
            _ = Task.Run(async () =>
            {
                var err = await EmuInstallAsync(entry.Console);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (err == null) { var e2 = LaunchEmu(g); if (e2 != null) SetStatus("✖ " + e2); }
                    else
                    {
                        var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"{err}  Choisir l'émulateur : {def.Label}", Filter = "Programmes|*.exe" };
                        if (dlg.ShowDialog(this) == true) { cfg.EmuExes[entry.Console] = dlg.FileName; cfg.Save(); var e3 = LaunchEmu(g); if (e3 != null) SetStatus("✖ " + e3); }
                    }
                });
            });
            return null;
        }
        if (def.Exes.Length > 0 && def.Exes[0] == "retroarch.exe") { var exeTune = exe; try { Task.Run(() => RetroTuneAsync(exeTune)).Wait(); } catch { } RetroPads(exe); PrepareGunRetro(exe); PrepareGunRetroGame(exe, entry, g); }          // réglages graphiques / notifications, une fois par version (même si RetroArch est déjà installé)
        if (def.Exes.Length > 0 && def.Exes[0] == "retroarch.exe" && !AnyXPad()) SetStatus("🎮 Aucune manette détectée : allume-la avant de lancer le jeu (RetroArch ne reconnaît pas toujours une manette allumée en cours de partie).");
        if (def.Exes.Length > 0 && def.Exes[0] == "retroarch.exe" && !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "cores", RetroCoreOf(arcFly ? "dc" : arcRaMame ? "arcmame" : entry.Console) + "_libretro.dll")))
        {
            SetStatus("⬇ Cœur RetroArch : téléchargement avant le lancement…");          // RetroArch n'embarque aucun cœur : il est téléchargé une fois
            var exeCore = exe; var consoleCore = arcFly ? "dc" : arcRaMame ? "arcmame" : entry.Console;
            _ = Task.Run(async () =>
            {
                var errCore = await EnsureRetroCoreAsync(exeCore, consoleCore);
                await Dispatcher.InvokeAsync(() => { if (errCore == null) { var eC = LaunchEmu(g); if (eC != null) SetStatus("✖ " + eC); } else SetStatus("✖ " + errCore); });
            });
            return null;
        }
        try
        {
            if (entry.Console == "ps1") PrepareDuckGfx(exe);
            if (entry.Console == "wii") PrepareDolphinGfx(exe, IsGameCubeFile(entry.Path));
            PreparePadsFor(def, entry, exe, g);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
            if (arcFly) { CopyNaomiBios(exe, entry.Path); psi.ArgumentList.Add("-L"); psi.ArgumentList.Add(@"cores\flycast_libretro.dll"); psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(entry.Path); }
            else if (arcRaMame) { psi.ArgumentList.Add("-L"); psi.ArgumentList.Add(@"cores\mame_libretro.dll"); psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(entry.Path); }
            else foreach (var a in def.Args(entry.Path)) psi.ArgumentList.Add(a);
            var proc = Process.Start(psi);
            if (proc == null) return "L'émulateur n'a pas démarré.";
            MarkPlayed(g);
            BringEmulatorToFront(proc);
            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() => { RefocusBigPicture(); if (page == "home") OpenHomePage(); }));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Une collection « PlayStation 2 » / « PS1 »… ne compte comme émulation que si l'émulateur a vraiment trouvé des jeux chez cet utilisateur (ses jeux PS2 physiques ne sont pas de l'émulation).</summary>
    /// <summary>Clé d'une collection d'émulation : « GameCube », « GameCube (Dolphin) » → gc ; « Wii », « Dolphin », « Wii (Dolphin) » → wii ; sinon le logo (PS1, PS2, SNES…).</summary>
    internal static string EmuColKey(string name)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch((name ?? "").ToLowerInvariant(), @"game\s?cube|\bgcn\b")) return "gc";
        var k = PlatformIcons.KeyOf(name);
        return k == "dolphin" ? "wii" : k;
    }

    /// <summary>Ordre des consoles d'émulation : Nintendo (SNES, N64, GameCube, Wii), Sony (PS1, PS2, PS3, PSP), Sega (Master System, Mega Drive, Saturn, Dreamcast), puis le reste.</summary>
    internal static int EmuRank(string name) => ReleaseRank(name);

    /// <summary>Rang d'une console par date de sortie (année, puis ordre dans l'année) ; les consoles inconnues passent en dernier.</summary>
    internal static int ReleaseRank(string name)
    {
        var n = (name ?? "").ToLowerInvariant();
        bool R(string rx) => System.Text.RegularExpressions.Regex.IsMatch(n, rx);
        (string Rx, int Year)[] list =
        {
            (@"switch ?2", 2025), (@"switch|\bnx\b|ryujinx|yuzu", 2017),
            (@"series|xbox ?x|xbox ?s", 2020), (@"xbox ?one", 2013), (@"xbox ?360|\bx360\b|xenia", 2005), (@"^xbox$|xbox classic|original xbox|xemu", 2001),
            (@"ps ?5|playstation ?5", 2020), (@"ps ?4|playstation ?4", 2013), (@"vita", 2011), (@"ps ?3|playstation ?3|rpcs3", 2006),
            (@"\bpsp\b|ppsspp", 2004), (@"ps ?2|playstation ?2|pcsx2", 2000), (@"ps ?1|playstation ?1|^playstation$|duckstation|psx", 1994),
            (@"wii ?u|wiiu|cemu", 2012), (@"game ?cube|\bgcn\b|\bgc\b", 2001), (@"\bwii\b|dolphin", 2006),
            (@"\bn64\b|nintendo 64|\brmg\b|mupen", 1996), (@"snes|super ?nintendo|super ?famicom|super ?nes|\bsfc\b", 1990),
            (@"\bnes\b|famicom|nintendo entertainment", 1983),
            (@"dreamcast|flycast", 1998), (@"saturn", 1994), (@"mega ?drive|genesis", 1988), (@"master ?system|\bsms\b", 1985), (@"game ?gear", 1990),
            (@"neo[\s-]?geo", 1990), (@"pc[\s-]?engine|turbo ?grafx", 1987),
            (@"quest ?3", 2023), (@"quest ?2", 2020), (@"quest", 2019), (@"ps ?vr ?2|psvr ?2", 2023), (@"ps ?vr|psvr|playstation vr", 2016), (@"rift|vive|steam ?vr", 2016),
        };
        for (int i = 0; i < list.Length; i++) if (R(list[i].Rx)) return list[i].Year * 100 + i;
        return 999999;
    }

    internal bool EmuColActive(CollectionData c)
    {
        if (string.Equals(Environment.UserName, "maxim", StringComparison.OrdinalIgnoreCase)) return true;
        var k = EmuColKey(c.Name);
        if (k == "rpcs3") return ps3Cache.Entries.Count > 0;
        k = k == "pcsx2" ? "ps2" : k == "duckstation" ? "ps1" : k == "dolphin" ? "wii" : k;
        if (k == "gc") return emuCache.Entries.Any(x => x.Console == "wii" && IsGameCubeFile(x.Path));
        return (k is "ps1" or "ps2" or "wii" or "wiiu" or "snes" or "n64" or "md" or "sms" or "saturn" or "dc" or "nes" or "neo" or "pce" or "arcade") && emuCache.Entries.Any(x => x.Console == k);
    }

    static readonly Dictionary<string, bool> gcCache = new();
    static readonly System.Text.RegularExpressions.Regex GcTitles = new(@"super mario sunshine|wind waker|smash bros\.? melee|double dash|luigi'?s mansion|thousand[- ]year door|path of radiance|star fox (adventures|assault)|f-?zero gx|eternal darkness|skies of arcadia|tales of symphonia|killer ?7|pok[eé]mon (colosseum|xd)|sonic adventure 2|twin snakes|mario party [4567]|super mario strikers", System.Text.RegularExpressions.RegexOptions.IgnoreCase);          // jeux connus uniquement sur GameCube : repli si le fichier ne se lit pas

    /// <summary>Vrai si la fiche est un jeu GameCube (fichier lu par Dolphin ou titre connu uniquement GameCube).</summary>
    internal bool IsGcGame(Game g)
    {
        try { var e = EmuEntryOf(g); if (e != null && e.Console == "wii") return IsGameCubeFile(e.Path); return g != null && GcTitles.IsMatch(g.Name ?? ""); } catch { return false; }
    }

    /// <summary>Un jeu GameCube n'est pas un jeu Wii : sa plateforme devient « GameCube ».</summary>
    static void FixGcPlatform(Game g)
    {
        try { if (g?.Platforms == null) return; for (int i = 0; i < g.Platforms.Count; i++) if (g.Platforms[i] is "Wii" or "Nintendo Wii") g.Platforms[i] = "GameCube"; } catch { }
    }

    /// <summary>Vrai si le fichier (lu par Dolphin) est un jeu GameCube : extension .gcm/.gcz/.ciso, dossier « GameCube », sinon l'en-tête du disque (code magique GameCube 0xC2339F3D).</summary>
    internal static bool IsGameCubeFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        lock (gcCache) { if (gcCache.TryGetValue(path, out var known)) return known; }
        bool gc = false, headKnown = false;
        try
        {
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".gcm" or ".gcz" or ".ciso") gc = true;
            else if (System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetDirectoryName(path) ?? "", @"game ?cube|(^|[\\ _\-\.])gc([\\ _\-\.]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) gc = true;
            else if (ext is ".iso" or ".rvz" or ".wia" && System.IO.File.Exists(path))
            {
                using var fs = System.IO.File.OpenRead(path);
                var b = new byte[0x20]; fs.Position = ext == ".iso" ? 0 : 0x58;          // .rvz / .wia : copie de l'en-tête du disque à 0x58
                if (fs.Read(b, 0, b.Length) == b.Length) { gc = b[0x1C] == 0xC2 && b[0x1D] == 0x33 && b[0x1E] == 0x9F && b[0x1F] == 0x3D; headKnown = b[0x18] == 0x5D && b[0x19] == 0x1C && b[0x1A] == 0x9E && b[0x1B] == 0xA3 || gc; }          // en-tête lu : GameCube ou Wii, sans doute possible
            }
            if (!gc && !headKnown && GcTitles.IsMatch(System.IO.Path.GetFileNameWithoutExtension(path))) gc = true;          // en-tête illisible (format inhabituel, disque absent) : titres connus uniquement GameCube
        }
        catch { }
        lock (gcCache) gcCache[path] = gc;
        return gc;
    }

    /// <summary>Console d'un jeu d'émulation détecté : ps1, ps2, psp, snes, wii, gc (GameCube) ou ps3 (RPCS3) ; null sinon.</summary>
    Game lastEmuGame; DateTime lastEmuGameAt;
    readonly Dictionary<string, string> emuConsoleMemo = new(); long emuConsoleAt;

    internal string EmuConsoleOf(Game g)
    {
        if (g == null) return null;
        lock (emuConsoleMemo)
        {
            long now = Environment.TickCount64;
            if (now - emuConsoleAt > 5000) { emuConsoleMemo.Clear(); emuConsoleAt = now; }          // résultat gardé 5 s : la page Statistiques le demande pour chaque jeu
            var key = g.Id + "|" + g.Name;
            if (emuConsoleMemo.TryGetValue(key, out var hit)) return hit;
            var r = EmuConsoleOfCore(g); emuConsoleMemo[key] = r; return r;
        }
    }

    string EmuConsoleOfCore(Game g)
    {
        var e = EmuEntryOf(g); if (e != null) return e.Console == "wii" && IsGameCubeFile(e.Path) ? "gc" : e.Console;      // Dolphin : les jeux GameCube ont leur propre console
        if (Ps3EntryOf(g) != null) return "ps3";
        var n = NormName(g.Name);
        foreach (var c in colStore.Collections.Where(k => IsEmuName(k.Name) && EmuColActive(k)))
            if (c.Games.Any(x => x.Id == g.Id || NormName(x.Name) == n)) { var k = EmuColKey(c.Name); return k == "rpcs3" ? "ps3" : k; }
        return null;
    }

    /// <summary>Tous les jeux d'émulation détectés : RPCS3 (PS3) et ROM PS1 / PS2 / PSP / SNES / Wii. Un seul exemplaire par jeu.</summary>
    internal List<Game> EmuDetectedGames()
    {
        var res = new List<Game>(); var names = new HashSet<string>();
        void Add(Game g, string sfx = "") { if (g != null && names.Add(NormName(Emulators.CleanName(g.Name)) + sfx)) { ApplyLibStatus(g); res.Add(g); } }      // « Jeu (Disc 1) », « Jeu (Disc 2) » = un seul jeu
        foreach (var e in ps3Cache.Entries)
        {
            if (e.Game != null) { Add(e.Game); continue; }
            if (string.IsNullOrWhiteSpace(e.Title)) continue;
            var id = LocalId(e.Title);
            Add(lib.Games.TryGetValue(id.ToString(), out var lg) ? lg : new Game { Id = id, Name = e.Title, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "PlayStation 3" } });
        }
        foreach (var ec in colStore.Collections.Where(k => IsEmuName(k.Name) && EmuColActive(k)))          // PS1, PS2, PSP, SNES, Wii : jeux des collections d'émulation
            foreach (var cg in ec.Games) Add(cg);
        foreach (var e in OtherEmulators ? emuCache.Entries.Where(x => EmuEnabled.Contains(x.Console)).ToList() : new List<EmuEntry>())
        {
            if (e.Game != null) { Add(e.Game); continue; }
            if (ManualRomTaken(e)) continue;          // cette ROM est déjà liée à une autre fiche (GoldenEye 007 → Reloaded)
            var id = LocalId(e.Title + "|" + e.Console);
            Add(new Game { Id = id, Name = e.Title, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { e.Console == "wii" && IsGameCubeFile(e.Path) ? "GameCube" : e.Console switch { "ps1" => "PlayStation", "ps2" => "PlayStation 2", "psp" => "PlayStation Portable", "snes" => "Super Nintendo", "n64" => "Nintendo 64", "md" => "Mega Drive", "sms" => "Master System", "saturn" => "Sega Saturn", "dc" => "Dreamcast", "x360" => "Xbox 360", "wiiu" => "Wii U", "nes" => "NES", "neo" => "Neo Geo", "pce" => "PC Engine", "arcade" => "Arcade", _ => "Wii" } } }, "|" + e.Console);
        }
        return res;
    }


    // ---------- Paramètres > Émulation ----------
    void RomBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier de tes ROM / ISO" };
        if (dlg.ShowDialog(this) != true) return;
        RomBox.Text = dlg.FolderName; cfg.RomRoot = dlg.FolderName; cfg.Save();
    }

    async void RomScan_Click(object sender, RoutedEventArgs e)
    {
        cfg.RomRoot = RomBox.Text.Trim(); cfg.Save();
        EmuResult.Text = "Recherche des jeux dans " + (Emulators.RomRoot(cfg.RomRoot).Length > 0 ? Emulators.RomRoot(cfg.RomRoot) : "(dossier introuvable)") + "…";
        await EmuScanAsync(true);
        var parts = Emulators.All.Select(d => (d, n: emuCache.Entries.Count(x => x.Console == d.Key))).Where(x => x.n > 0).Select(x => $"{x.d.Collection} : {x.n}");
        EmuResult.Text = emuCache.Entries.Count == 0 ? "Aucun jeu trouvé : vérifie le dossier et que chaque console a son dossier (PS2, PSX, PSP, SNES, Wii…)." : "✔ " + string.Join("  ·  ", parts);
        BuildEmuPanel();
    }

    /// <summary>Une ligne par émulateur : état, installer / réinstaller, choisir le .exe à la main.</summary>
    void BuildEmuPanel()
    {
        try
        {
            EmuPanel.Children.Clear();
            foreach (var def in Emulators.All.Where(d => EmuEnabled.Contains(d.Key)))
            {
                var exe = cfg.EmuExes.TryGetValue(def.Key, out var p) && File.Exists(p) ? p : null;
                if (exe == null && def.Key == "arcade" && cfg.EmuExes.TryGetValue("mame", out var pMame) && File.Exists(pMame)) exe = pMame;
                if (exe == null && def.Key == "arcade" && cfg.EmuExes.TryGetValue("neo", out var pArc) && File.Exists(pArc)) exe = pArc;          // arcade : RetroArch (FBNeo) à défaut de TeknoParrot
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true, Tag = def.Key, Visibility = emuSel == def.Key ? Visibility.Visible : Visibility.Collapsed };
                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(btns, Dock.Right);
                var inst = new Button { Content = exe == null ? "⬇  Installer" : "⟳  Réinstaller", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                var pick = new Button { Content = "📂", ToolTip = "Choisir l'exécutable à la main", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                var key = def.Key;
                inst.Click += async (_, _) =>
                {
                    inst.IsEnabled = false; EmuResult.Text = "";
                    var err = await EmuInstallAsync(key);
                    EmuResult.Text = err ?? "✔ " + def.Label + " installé.";
                    BuildEmuPanel();
                };
                pick.Click += (_, _) =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir l'émulateur : " + def.Label, Filter = "Programmes|*.exe" };
                    if (dlg.ShowDialog(this) != true) return;
                    cfg.EmuExes[key] = dlg.FileName; cfg.Save(); BuildEmuPanel();
                };
                var dirBtn = new Button { Content = def.Key == "wii" ? "📁  Dossier Wii…" : "📁  Dossier des ROM…", ToolTip = "Choisir le dossier des ROM de cette console et le scanner", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                dirBtn.Click += async (_, _) =>
                {
                    var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier des ROM : " + def.Label };
                    if (dlg.ShowDialog(this) != true) return;
                    cfg.RomDirs[key] = dlg.FolderName; cfg.Save();
                    EmuResult.Text = "Recherche des jeux dans " + dlg.FolderName + "…";
                    await EmuScanAsync(true);
                    EmuResult.Text = $"✔ {def.Collection} : {emuCache.Entries.Count(x => x.Console == key)} jeu(x) détecté(s).";
                    BuildEmuPanel();
                };
                if (def.Key == "wii")          // Dolphin sert aux deux consoles : un dossier de ROM pour la Wii, un autre pour la GameCube
                {
                    var gcBtn = new Button { Content = "📁  Dossier GameCube…", ToolTip = "Choisir le dossier des ROM GameCube et le scanner", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                    gcBtn.Click += async (_, _) =>
                    {
                        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier des ROM GameCube" };
                        if (dlg.ShowDialog(this) != true) return;
                        cfg.RomDirs["gc"] = dlg.FolderName; cfg.Save();
                        EmuResult.Text = "Recherche des jeux dans " + dlg.FolderName + "…";
                        await EmuScanAsync(true);
                        EmuResult.Text = "✔ GameCube : " + emuCache.Entries.Count(x => x.Console == "wii" && IsGameCubeFile(x.Path)) + " jeu(x) détecté(s).";
                        BuildEmuPanel();
                    };
                    btns.Children.Add(gcBtn);
                }
                if (def.Key == "arcade")
                {
                    var coreBtn = new Button { Content = ArcadeRetroMame() ? "☑  MAME via RetroArch" : "☐  MAME via RetroArch", ToolTip = "Lancer l'arcade avec le cœur MAME de RetroArch au lieu de MAME autonome", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                    coreBtn.Click += (_, _) =>
                    {
                        try { var fl = ArcadeRaFlag; if (File.Exists(fl)) File.Delete(fl); else File.WriteAllText(fl, "1"); } catch { }
                        EmuResult.Text = ArcadeRetroMame() ? "✔ Arcade : cœur MAME de RetroArch (téléchargé au premier jeu)." : "✔ Arcade : MAME autonome (ou FBNeo à défaut).";
                        BuildEmuPanel();
                    };
                    btns.Children.Add(coreBtn);
                }
                btns.Children.Add(dirBtn); btns.Children.Add(inst); btns.Children.Add(pick);
                row.Children.Add(btns);
                var txt = new StackPanel();
                txt.Children.Add(new TextBlock { Text = def.Label, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
                txt.Children.Add(new TextBlock { Text = (exe != null ? "✔ " + exe : "Pas encore installé (téléchargé automatiquement au premier jeu).") + (cfg.RomDirs.TryGetValue(def.Key, out var rd) ? "   ·   ROM : " + rd : "") + (def.Key == "wii" && cfg.RomDirs.TryGetValue("gc", out var rdg) ? "   ·   GameCube : " + rdg : ""), FontSize = 11, Foreground = Res("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(txt);
                EmuPanel.Children.Add(row);
            }
        }
        catch (Exception ex) { LogAdd("Panneau émulateurs : " + ex.Message); }
    }

    /// <summary>Lit le dossier des ROM, relie les jeux à IGDB et les range dans les collections PS1 / PS2 / PSP / SNES / Wii.</summary>
    /// <summary>Nom comparable avec les chiffres romains en chiffres (« God of War II » = « God of War 2 »).</summary>
    static string NumNorm(string name)
    {
        var map = new Dictionary<string, string> { ["ii"] = "2", ["iii"] = "3", ["iv"] = "4", ["v"] = "5", ["vi"] = "6", ["vii"] = "7", ["viii"] = "8", ["ix"] = "9", ["x"] = "10" };
        var t = System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\b(ii|iii|iv|v|vi|vii|viii|ix|x)\b", m => map[m.Value.ToLowerInvariant()], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return NormName(t);
    }

    /// <summary>Le jeu IGDB trouvé est-il le bon épisode ? « God of War II » ne doit pas devenir « God of War ».</summary>
    /// <summary>Nom de projet de fan (version recompilée, « HD », « Online », portage…) : jamais choisi pour un jeu de console, sauf si le fichier porte le même mot.</summary>
    static bool IgdbFanName(string s) => System.Text.RegularExpressions.Regex.IsMatch(s ?? "", @"(?i)online|recompiled|compiled|\bfps\b|\bhd\b|unreal engine|remake|demake|decomp|\bport\b|\bmod\b|remix");
    /// <summary>La fiche IGDB existe bien sur la plateforme de la console émulée (une fiche sans plateforme connue est acceptée).</summary>
    static bool EmuPlatOk(string console, Game g)
    {
        var ps = g?.Platforms; if (ps == null || ps.Count == 0) return true;
        return console switch
        {
            "wii" => ps.Any(p => p is "Wii" or "GameCube" or "Nintendo GameCube"),
            "n64" => ps.Any(p => p.Contains("Nintendo 64")),
            "snes" => ps.Any(p => p.Contains("Super Nintendo") || p.Contains("Super Famicom")),
            "md" => ps.Any(p => p.Contains("Mega Drive") || p.Contains("Genesis")),
            "sms" => ps.Any(p => p.Contains("Master System")),
            "saturn" => ps.Any(p => p.Contains("Saturn")),
            "dc" => ps.Any(p => p.Contains("Dreamcast")),
            "nes" => ps.Any(p => p.Contains("Nintendo Entertainment") || p == "NES" || p.Contains("Famicom")),
            "neo" => ps.Any(p => p.Contains("Neo Geo")),
            "pce" => ps.Any(p => p.Contains("TurboGrafx") || p.Contains("PC Engine")),
            "arcade" => ps.Any(p => p.Contains("Arcade")),
            "ps2" => ps.Any(p => p.Contains("PlayStation 2")),
            "ps1" => ps.Any(p => p == "PlayStation" || p.Contains("PlayStation 1")),
            _ => true,
        };
    }
    static bool SameEpisode(string fileTitle, string igdbName)
    {
        var a = NumNorm(fileTitle); var b = NumNorm(igdbName);
        if (a == b) return true;
        string Digits(string x) => string.Concat(x.Where(char.IsDigit));
        return Digits(a) == Digits(b) && (a.Contains(b) || b.Contains(a));
    }

    /// <summary>Lit un profil TeknoParrot (UserProfiles). Renvoie le nom du jeu (GameNameInternal / nom du fichier) et le chemin du jeu (GamePath).</summary>
    static (string Title, string GamePath) TeknoProfile(string xml)
    {
        try
        {
            var doc = System.Xml.Linq.XDocument.Load(xml);
            string Val(string n) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == n)?.Value?.Trim() ?? "";
            var gp = Val("GamePath");
            var name = Val("GameName"); if (name.Length == 0) name = Val("GameNameInternal");
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(xml);
            return (System.Text.RegularExpressions.Regex.Replace(name, @"\s*\(.*?\)\s*$", "").Trim(), gp);
        }
        catch { return ("", ""); }
    }

    string emuSyncSig = "";          // empreinte du dernier résultat de scan : si rien n'a changé, les collections et la bibliothèque ne sont pas reconstruites
    internal async Task EmuScanAsync(bool force = false)
    {
        if (!OtherEmulators || emuBusy) return; emuBusy = true;
        try
        {
            // dossiers habituels : tout ce qui est dans le dossier PS2 est un jeu PCSX2, tout ce qui est dans le dossier PS1 un jeu DuckStation
            foreach (var (k0, cands0) in new[] { ("ps2", new[] { @"F:\Emulation\PS2", @"F:\PS2" }), ("ps1", new[] { @"F:\Emulation\PS1", @"F:\Emulation\PSX", @"F:\PS1", @"F:\PSX" }), ("snes", new[] { @"F:\Emulation\SNES", @"F:\Emulation\Super Nintendo", @"F:\SNES" }), ("n64", new[] { @"F:\Emulation\N64", @"F:\Emulation\Nintendo 64", @"F:\N64" }), ("wii", new[] { @"F:\Emulation\Wii", @"F:\Emulation\GameCube", @"F:\Emulation\Dolphin", @"F:\Wii" }), ("wiiu", new[] { @"F:\Emulation\WiiU", @"F:\Emulation\Wii U", @"F:\Emulation\Cemu", @"F:\WiiU" }) })
                if (!cfg.RomDirs.TryGetValue(k0, out var cur0) || !Directory.Exists(cur0))
                { var d0 = cands0.FirstOrDefault(Directory.Exists); if (d0 != null) { cfg.RomDirs[k0] = d0; cfg.Save(); } }
            var root = Emulators.RomRoot(cfg.RomRoot);
            if (root.Length == 0 && EmuExeFor("arcade") == null && cfg.RomDirs.Count == 0) return;          // pas de dossier de ROM : seul TeknoParrot peut encore donner des jeux
            var ps3 = Rpcs3Library.IsoFolder(cfg.Rpcs3IsoPath);
            var found = (root.Length == 0 ? new List<EmuEntry>() : await Task.Run(() => Emulators.Scan(root, ps3))).Where(x => EmuEnabled.Contains(x.Console)).ToList();
            foreach (var kv in cfg.RomDirs.ToList())          // dossiers choisis console par console (ex. un dossier PS2)
            {
                var extra = await Task.Run(() => Emulators.ScanDir(kv.Value, kv.Key == "gc" ? "wii" : kv.Key));
                foreach (var x in extra) if (!found.Any(f => f.Console == x.Console && NormName(f.Title) == NormName(x.Title))) found.Add(x);
            }
            foreach (var ck in new[] { "ps1", "ps2" })          // jeux de la liste de l'émulateur lui-même (PCSX2 / DuckStation), où qu'ils soient rangés
            {
                if (!EmuEnabled.Contains(ck)) continue;
                try
                {
                    foreach (var pth in EmuGameList(ck).Keys.ToList())
                    {
                        if (!File.Exists(pth) || found.Any(x => string.Equals(x.Path, pth, StringComparison.OrdinalIgnoreCase))) continue;
                        var ttl = Emulators.CleanTitle(pth);
                        if (ttl.Length < 2 || IsJunkName(ttl) || found.Any(x => x.Console == ck && NormName(x.Title) == NormName(ttl))) continue;
                        found.Add(new EmuEntry { Console = ck, Title = ttl, Path = pth });
                    }
                }
                catch { }
            }
            foreach (var f in found) { var old = emuCache.Entries.FirstOrDefault(x => string.Equals(x.Path, f.Path, StringComparison.OrdinalIgnoreCase)); if (old != null && old.Searched) { f.Game = old.Game; f.Searched = true; } }
            foreach (var f2 in found.Where(x => x.Searched && x.Game != null).ToList())
                if (!SameEpisode(f2.Title, f2.Game.Name) || (IgdbFanName(f2.Game.Name) && !IgdbFanName(f2.Title)) || !EmuPlatOk(f2.Console, f2.Game)) { f2.Game = null; f2.Searched = false; }          // ancienne association erronée (autre épisode, projet de fan, autre plateforme)
            foreach (var grp in found.Where(x => x.Game != null).GroupBy(x => x.Console + "|" + x.Game.Id).Where(g => g.Count() > 1))
                foreach (var dup in grp.Skip(1)) { dup.Game = null; dup.Searched = false; }          // deux fichiers sur la même fiche : le second est refait
            // une même fiche pour deux consoles (GoldenEye N64 et Wii) : une seule garde la fiche, l'autre devient un jeu à part
            foreach (var xg in found.Where(x => x.Game != null).GroupBy(x => x.Game.Id).Where(g => g.Select(x => x.Console).Distinct().Count() > 1).ToList())
            {
                Game fiche0 = null; try { lock (lib.Lock) lib.Games.TryGetValue(xg.Key.ToString(), out fiche0); } catch { }
                var keys0 = new HashSet<string>(((fiche0?.Platforms ?? new List<string>()).Concat(fiche0?.PlatKeys ?? new List<string>())).Select(p0 => PlatformIcons.KeyOf(p0 ?? "")));
                var keep = xg.FirstOrDefault(x => keys0.Contains(x.Console)) ?? xg.OrderBy(x => x.Console == "wii" ? 1 : 0).First();
                foreach (var other in xg.Where(x => x.Console != keep.Console)) { other.Game = null; other.Searched = true; }
            }
            emuCache.Entries = found; emuCache.Save();
            var todo = found.Where(x => !x.Searched).ToList();
            var gate = new SemaphoreSlim(3);
            await Task.WhenAll(todo.Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    var def = Emulators.Of(entry.Console);
                    var (res, _, _) = await igdb.SearchAsync(entry.Title, 1, "-added", "", "igdb:" + def.IgdbPlatform);          // plateforme IGDB directe (avant : « 4 » = PC, « 5 » = Mac, « 7 » = Switch, d'où les fiches de projets de fans)
                    var n = NormName(entry.Title);
                    var pick = res.FirstOrDefault(g => NormName(g.Name) == n);
                    if (pick == null)
                    {
                        var (res2, _, _) = await igdb.SearchAsync(entry.Title, 1, "-added", "", "");
                        pick = res2.FirstOrDefault(g => NormName(g.Name) == n && EmuPlatOk(entry.Console, g));
                        res = res.Concat(res2.Where(r2 => res.All(x0 => x0.Id != r2.Id))).ToList();
                    }
                    entry.Game = pick ?? res.Where(g => SameEpisode(entry.Title, g.Name) && EmuPlatOk(entry.Console, g) && (!IgdbFanName(g.Name) || IgdbFanName(entry.Title))).OrderBy(g => Math.Abs(g.Name.Length - entry.Title.Length)).FirstOrDefault();
                    if (entry.Game != null && found.Any(o => !ReferenceEquals(o, entry) && o.Game != null && o.Game.Id == entry.Game.Id)) entry.Game = null;          // déjà pris par un autre fichier
                    entry.Searched = true;
                }
                catch (Exception ex) { LogAdd($"Émulation {entry.Title} : {ex.Message}"); }
                finally { gate.Release(); }
            }));
            emuCache.Save();
            string sigNow; try { int tomb; lock (lib.Lock) tomb = lib.Tombstones.Count; sigNow = string.Join("|", found.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(x => x.Console + ":" + x.Path + ":" + (x.Game?.Id ?? 0))) + "#" + tomb; } catch { sigNow = Guid.NewGuid().ToString(); }
            if (!force && sigNow == emuSyncSig) { LogAdd($"Émulation : {found.Count} jeu(x), rien de changé (collections non reconstruites)."); await EmuInstallMissingAsync(); return; }
            emuSyncSig = sigNow;
            await Dispatcher.InvokeAsync(SyncEmuCollections);
            LogAdd($"Émulation : {found.Count} jeu(x) trouvé(s) dans {root}");
            foreach (var fe in found) LogAdd($"Émulation : {fe.Console.ToUpperInvariant()} « {System.IO.Path.GetFileName(fe.Path)} » → " + (fe.Game != null ? $"fiche « {fe.Game.Name} » (n° {fe.Game.Id})" : "aucune fiche IGDB (jeu local)") + (fe.Console == "wii" ? (IsGameCubeFile(fe.Path) ? " [GameCube]" : " [Wii]") : ""));
            await EmuInstallMissingAsync();          // émulateurs manquants : téléchargés tout seuls
        }
        catch (Exception ex) { LogAdd("Émulation : " + ex.Message); }
        finally { emuBusy = false; }
    }

    /// <summary>Copie de sécurité de la bibliothèque et des collections avant de les modifier (dossier « sauvegardes », 10 dernières conservées).</summary>
    void BackupUserData()
    {
        try
        {
            var dir = Path.Combine(Paths.Data, "sauvegardes"); Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            foreach (var f in new[] { "collections.json", "bibliotheque.json" })
            {
                var src = Path.Combine(Paths.Data, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + "_" + stamp + ".json"), true);
            }
            foreach (var prefix in new[] { "collections_", "bibliotheque_" })
                foreach (var old in Directory.GetFiles(dir, prefix + "*.json").OrderByDescending(x => x).Skip(10)) { try { File.Delete(old); } catch { } }
        }
        catch { }
    }

    void SyncEmuCollections()
    {
        try
        {
            bool backedUp = false;
            try          // l'arcade n'est plus gérée par Sanctuary : on retire sa collection, ses jeux locaux et ses entrées
            {
                int nCol = colStore.Collections.RemoveAll(kc => (kc.Name ?? "").StartsWith("Arcade", StringComparison.OrdinalIgnoreCase));
                int nLoc;
                lock (lib.Lock)
                {
                    var delKeys = lib.Games.Where(kv => (kv.Value.Slug ?? "").StartsWith("loc-") && kv.Value.Platforms != null && kv.Value.Platforms.Any(pl => pl.Contains("Arcade", StringComparison.OrdinalIgnoreCase))).Select(kv => kv.Key).ToList();
                    foreach (var dk in delKeys) lib.Games.Remove(dk);
                    nLoc = delKeys.Count;
                }
                int nEnt = emuCache.Entries.RemoveAll(xe => xe.Console == "arcade");
                if (nCol + nLoc + nEnt > 0) { BackupUserData(); backedUp = true; colStore.Save(); lib.Save(); emuCache.Save(); LogAdd("Arcade retirée de Sanctuary : " + nCol + " collection(s), " + nLoc + " jeu(x) local(aux), " + nEnt + " entrée(s)."); }
            }
            catch (Exception exA) { LogAdd("Retrait arcade : " + exA.Message); }
            var gcIds = emuCache.Entries.Where(x => x.Console == "wii" && IsGameCubeFile(x.Path)).Select(x => x.Game != null ? x.Game.Id : LocalId(x.Title + "|wii")).ToHashSet();          // jeux GameCube : leur propre collection, à part de Wii
            var emuPasses = new List<(EmuDef Def, string CKey, string CName, bool Gc)>();
            foreach (var d0 in Emulators.All.Where(d => EmuEnabled.Contains(d.Key)))
            {
                emuPasses.Add((d0, d0.Key, d0.Collection, false));
                if (d0.Key == "wii") emuPasses.Add((d0, "gc", "GameCube (Dolphin)", true));
            }
            foreach (var (def, ckey, cname, gcMode) in emuPasses)
            {
                var games = new List<Game>();
                foreach (var e in emuCache.Entries.Where(x => x.Console == def.Key && (def.Key != "wii" || IsGameCubeFile(x.Path) == gcMode)))
                {
                    if (e.Game != null) { games.Add(e.Game); continue; }
                    var id = LocalId(e.Title + "|" + def.Key);
                    games.Add(new Game { Id = id, Name = e.Title, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { def.Key == "wii" && gcMode ? "GameCube" : def.Key switch { "ps1" => "PlayStation", "ps2" => "PlayStation 2", "psp" => "PlayStation Portable", "snes" => "Super Nintendo", "n64" => "Nintendo 64", "md" => "Mega Drive", "sms" => "Master System", "saturn" => "Sega Saturn", "dc" => "Dreamcast", "x360" => "Xbox 360", "wiiu" => "Wii U", "nes" => "NES", "neo" => "Neo Geo", "pce" => "PC Engine", "arcade" => "Arcade", _ => "Wii" } } });
                }
                // dossier de ROM introuvable (disque débranché…) : on ne touche à rien
                bool scanned = Emulators.RomRoot(cfg.RomRoot).Length > 0 || (cfg.RomDirs.TryGetValue(def.Key, out var rdir) && Directory.Exists(rdir)) || (def.Key == "arcade" && cfg.EmuExes.ContainsKey("arcade"));
                if (!scanned) continue;
                games = games.GroupBy(g => g.Id).Select(x => x.First()).ToList();
                var emuMan = EmuManual();          // choix faits à la main sur la fiche d'un jeu
                if (emuMan.TryGetValue("del:" + ckey, out var manDel) && manDel.Count > 0) games = games.Where(g => !manDel.Contains(g.Id)).ToList();
                if (gcMode)          // GameCube : plateforme « GameCube » (et non « Wii »), y compris pour les fiches déjà enregistrées
                {
                    foreach (var gx in games) FixGcPlatform(gx);
                    try { lock (lib.Lock) foreach (var gid in gcIds) if (lib.Games.TryGetValue(gid.ToString(), out var lgx)) FixGcPlatform(lgx); } catch { }
                }
                var c = colStore.Collections.FirstOrDefault(k => EmuColKey(k.Name) == ckey);
                if (c == null) { if (games.Count == 0) continue; c = NewCollection(cname); }
                if (c != null)
                {
                    var keep = games.Select(g => g.Id).ToHashSet(); if (emuMan.TryGetValue("add:" + ckey, out var manAdd)) foreach (var mi in manAdd) keep.Add(mi); var names = games.Select(g => NormName(g.Name)).ToHashSet();
                    if (!backedUp) { BackupUserData(); backedUp = true; }
                    if (gcMode) foreach (var gcx in c.Games) if (gcIds.Contains(gcx.Id)) FixGcPlatform(gcx);
                    // seuls les jeux ajoutés par le scan sont retirés quand leur ROM disparaît : ceux que tu ajoutes à la main restent
                    var syncF = Path.Combine(Paths.Data, "emu_synced_" + ckey + ".txt");
                    HashSet<int> prev = null;
                    try { if (File.Exists(syncF)) prev = File.ReadAllLines(syncF).Select(l => int.TryParse(l, out var iv) ? iv : 0).Where(iv => iv != 0).ToHashSet(); } catch { }
                    bool strict = cfg.RomDirs.TryGetValue(def.Key, out var sdir) && Directory.Exists(sdir);          // dossier de ROM choisi pour cette console : la collection en est le reflet exact
                    c.Games.RemoveAll(x => !keep.Contains(x.Id) && (strict || (prev == null && ckey != "wii" && ckey != "gc") || (prev != null && prev.Contains(x.Id))));
                    c.Games.RemoveAll(x => !keep.Contains(x.Id) && emuCache.Entries.Any(e2 => e2.Game != null && e2.Game.Id == x.Id && e2.Console != def.Key) && !emuCache.Entries.Any(e3 => e3.Game != null && e3.Game.Id == x.Id && e3.Console == def.Key));          // jeu dont la ROM est d'une autre console (GoldenEye N64 resté dans la collection Wii)
                    if (ckey == "wii") c.Games.RemoveAll(x => gcIds.Contains(x.Id));          // un jeu GameCube ne reste pas dans la collection Wii
                    try { File.WriteAllLines(syncF, keep.Select(i => i.ToString())); } catch { }
                    BulkAddToCollection(c, games);
                }
                // jeux émulés détectés : classés tout de suite dans « Pas joué » (sauf ceux que tu as retirés à la main)
                try
                {
                    bool added = false;
                    lock (lib.Lock)
                        foreach (var g in games.Concat(c?.Games ?? new List<Game>()).GroupBy(x0 => x0.Id).Select(x0 => x0.First()).ToList())          // aussi les jeux ajoutés à la main à la collection
                        {
                            if (lib.Tombstones.Contains(g.Id)) { LogAdd($"Émulation : « {g.Name} » ({def.Key.ToUpperInvariant()}) est dans la liste des jeux retirés à la main : non affiché."); continue; }
                            if (!lib.Games.TryGetValue(g.Id.ToString(), out var le)) { le = g.CloneForLibrary(); le.Status = "owned"; le.Added = le.Added > 0 ? le.Added : Fr.Now; le.Dirty = true; lib.Games[g.Id.ToString()] = le; added = true; }
                            else if (string.IsNullOrEmpty(le.Status) || le.Status == "toplay") { if (le.Status == "toplay") LogAdd($"Émulation : « {g.Name} » était en liste de souhaits alors que la ROM est là → « Pas joué »."); le.Status = "owned"; le.Dirty = true; added = true; }          // une ROM présente = le jeu est à moi (sinon il restait caché hors de « Ma collection »)
                        }
                    foreach (var g in games)
                    {
                        Game lg2; lock (lib.Lock) lib.Games.TryGetValue(g.Id.ToString(), out lg2);
                        if (lg2 != null && lg2.Hidden) LogAdd($"Émulation : « {g.Name} » ({def.Key.ToUpperInvariant()}) est masqué (dans « Masqués »).");
                    }
                    if (added) lib.Save();
                }
                catch (Exception ex) { LogAdd("Émulation (Pas joué) : " + ex.Message); }
            }
            if (page == "bib") RefreshLibrary();          // les autres pages se reconstruisent à l'ouverture : inutile de bloquer l'interface pour une page cachée
        }
        catch (Exception ex) { LogAdd("Collections émulation : " + ex.Message); }
    }
}
