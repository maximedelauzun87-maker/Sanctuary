using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>
/// Overlay Sanctuary : le bouton Xbox central ouvre / ferme un panneau plein écran transparent par-dessus le jeu
/// (heure, temps de jeu, volume, capture d'écran, quitter le jeu, retour à Sanctuary). Se pilote uniquement à la manette
/// quand elle est branchée : ✚ / stick gauche = se déplacer, Ⓐ = valider, Ⓑ ou bouton Xbox = fermer.
/// </summary>
public partial class MainWindow
{
    Window overlayWin;
    bool ovGuideWas, ovGuideEaten, ovOpening;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct OvMemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx")] static extern bool OvGlobalMem(ref OvMemStatus m);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetSystemTimes")] static extern bool OvSysTimes(out ulong idle, out ulong kernel, out ulong user);
    ulong ovPrevIdle, ovPrevBusy;
    Action<string> ovToast;          // message court affiché dans l'overlay (capture enregistrée…)
    readonly Dictionary<int, DateTime> liveStart = new();       // début de la session en cours (rempli par LiveTimeTick)

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr OvGetLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr OvSetLong(IntPtr h, int i, IntPtr v);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowPos")] static extern bool OvSetPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct OvPt { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "WindowFromPoint")] static extern IntPtr OvFromPoint(OvPt p);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAncestor")] static extern IntPtr OvAncestor(IntPtr h, uint f);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] static extern IntPtr OvFg();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] static extern bool OvSetFg(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint OvWinThread(IntPtr h, out uint pid);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] static extern uint OvCurThread();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "AttachThreadInput")] static extern bool OvAttach(uint a, uint b, bool on);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "BringWindowToTop")] static extern bool OvToTop(IntPtr h);
    /// <summary>Prend le premier plan de force (même quand un jeu plein écran l'a) ; l'overlay passe alors réellement devant.</summary>
    static void OvForeground(IntPtr h)
    {
        try
        {
            uint fgThread = OvWinThread(OvFg(), out _), me = OvCurThread();
            if (fgThread != 0 && fgThread != me) OvAttach(me, fgThread, true);
            OvSetFg(h); OvToTop(h);
            if (fgThread != 0 && fgThread != me) OvAttach(me, fgThread, false);
        }
        catch { }
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct OvRc { public int L, T, R, B; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ClipCursor(ref OvRc r);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ClipCursor")] static extern bool ClipCursorOff(IntPtr r);

    /// <summary>Le pointeur est figé sur un pixel : un menu de jeu derrière l'overlay ne le voit plus bouger.</summary>
    static void OvPin(int x, int y) { try { var r = new OvRc { L = x, T = y, R = x + 1, B = y + 1 }; ClipCursor(ref r); } catch { } }
    static void OvUnpin() { try { ClipCursorOff(IntPtr.Zero); } catch { } }

    /// <summary>WS_EX_NOACTIVATE : l'overlay ne retire jamais le focus au jeu.</summary>
    static void OvNoActivate(Window w)
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
            long ex = OvGetLong(h, -20).ToInt64();
            OvSetLong(h, -20, new IntPtr(ex | 0x08000000L));
        }
        catch { }
    }

    /// <summary>Un jeu tourne : détecté par Sanctuary, ou application plein écran au premier plan (hors navigateur / bureau).</summary>
    /// <summary>Pas d'overlay pour les émulateurs (RPCS3, DuckStation, PCSX2, PPSSPP, Dolphin…) : jeu émulé en cours, ou émulateur au premier plan.</summary>
    bool OvEmulatorActive(string fgName)
    {
        try
        {
            if (livePlaying.Count > 0)
                lock (lib.Lock) if (lib.Games.Values.Any(x => livePlaying.Contains(x.Id) && Game.IsEmulated?.Invoke(x) == true)) return true;
        }
        catch { }
        if (string.IsNullOrEmpty(fgName)) return false;
        return IsEmuProc(fgName);
    }

    static readonly string[] EmuProcs = { "rpcs3", "duckstation", "pcsx2", "ppsspp", "dolphin", "cemu", "snes9x", "rmg", "retroarch", "bsnes", "mesen", "mupen64", "simple64", "project64" };          // seulement les émulateurs de la famille Émulation
    /// <summary>Touche qui ouvre le menu de l'émulateur : Échap (DuckStation, PCSX2…), aucune touche pour RPCS3 (Échap y quitte le plein écran : RPCS3 lit lui-même le bouton Guide, mappé sur « PS Button »).
    /// Modifiable dans config.json : "emu_menu_keys": { "rpcs3": "f1" } (esc, backspace, tab, enter, space, p, f1…f12).</summary>
    byte EmuMenuKey(string proc)
    {
        string name = proc != null && proc.Contains("rpcs3") ? "none" : "esc";
        try { foreach (var kv in cfg.EmuMenuKeys) if (proc != null && proc.Contains(kv.Key.ToLowerInvariant())) name = kv.Value.ToLowerInvariant().Trim(); } catch { }
        if (name is "none" or "aucune" or "") return 0;
        if (name.Length >= 2 && name[0] == 'f' && int.TryParse(name.Substring(1), out var fn) && fn >= 1 && fn <= 12) return (byte)(0x6F + fn);
        return name switch { "backspace" => (byte)0x08, "tab" => (byte)0x09, "enter" => (byte)0x0D, "space" => (byte)0x20, "p" => (byte)0x50, "m" => (byte)0x4D, _ => (byte)0x1B };
    }

    static bool IsEmuProc(string n) => !string.IsNullOrEmpty(n) && EmuProcs.Any(e => n.Contains(e));
    static readonly string[] EmuMenuProcs = { "rpcs3", "duckstation", "pcsx2", "ppsspp" };          // émulateurs qui ont leur propre menu (bouton Guide / Échap) : PS1, PS2, PS3, PSP
    static bool IsEmuMenuProc(string n) => !string.IsNullOrEmpty(n) && EmuMenuProcs.Any(e => n.Contains(e));          // Dolphin (Wii, GameCube), Snes9x, RMG (N64) : overlay Sanctuary

    /// <summary>Nom du processus de la fenêtre au premier plan (minuscules), « » si inconnu ou si c'est Sanctuary.</summary>
    static string OvForegroundName()
    {
        try
        {
            var fg = GetForegroundWindow(); if (fg == IntPtr.Zero) return "";
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) return "";
            using var p = Process.GetProcessById((int)pid); return p.ProcessName.ToLowerInvariant();
        }
        catch { return ""; }
    }

    bool OvGameForeground()
    {
        if (livePlaying.Count > 0) return true;
        try
        {
            var fg = GetForegroundWindow(); if (fg == IntPtr.Zero) return false;
            if (!GetWindowRect(fg, out var rc)) return false;
            if (rc.Right - rc.Left < GetSystemMetrics(0) - 2 || rc.Bottom - rc.Top < GetSystemMetrics(1) - 2) return false;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) return false;
            string n; using (var p = Process.GetProcessById((int)pid)) n = p.ProcessName.ToLowerInvariant();
            var skip = new[] { "explorer", "chrome", "msedge", "firefox", "brave", "opera", "vlc", "applicationframehost", "shellexperiencehost", "searchhost", "startmenuexperiencehost", "textinputhost", "lockapp" };
            return !skip.Contains(n);
        }
        catch { return false; }
    }

    /// <summary>Appelé par PollShare : bouton Xbox central = ouvre / ferme l'overlay pendant un jeu (sinon le Big Picture s'en charge).</summary>
    void PollOverlayGuide()
    {
        try
        {
            bool down = false;
            for (uint u = 0; u < 4 && !down; u++) { down = PadGuide(u); }
            if (!down && ShieldBridge.GuideDown) down = true;      // SHIELD lue directement
            bool eaten = false;
            if (down && !ovGuideWas)
            {
                try { LogAdd("Bouton Guide : premier plan = « " + OvForegroundName() + " » · overlay " + (overlayWin != null ? "ouvert" : "fermé") + " · émulateur détecté : " + AnyEmulatorRunning()); } catch { }
                if (overlayWin != null) { overlayWin.Close(); eaten = true; }
                else if ((bigWin == null || !bigWin.IsActive) && IsEmuMenuProc(OvForegroundName()))          // émulateurs (PS1 à PS3, PSP, Wii, GameCube, SNES, N64) : pas d'overlay Sanctuary
                {
                    // émulateur au premier plan : ni overlay Sanctuary ni Big Picture ; RPCS3 lit lui-même le bouton Guide (menu Home), les autres reçoivent la touche de leur menu
                    var vk = EmuMenuKey(OvForegroundName());
                    if (vk != 0) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
                    eaten = true;
                }
                else if ((bigWin == null || !bigWin.IsActive) && (OvGameForeground() || IsEmuProc(OvForegroundName()) || (OvForegroundName() == "" && AnyEmulatorRunning()))) { ShowOverlay(); eaten = true; }          // Dolphin (Wii, GameCube), Snes9x, RMG : overlay Sanctuary même en fenêtre
            }
            ovGuideEaten = eaten;          // le bouton a servi à l'overlay : le Big Picture ne doit pas s'ouvrir en même temps
            ovGuideWas = down;
        }
        catch { }
    }

    void ShowOverlay()
    {
        if (overlayWin != null) return;
        Game g = null;
        try { lock (lib.Lock) g = lib.Games.Values.FirstOrDefault(x => livePlaying.Contains(x.Id)); } catch { }
        if (g == null) { try { g = EmuPlayingGame(); } catch { } }
        try { LogAdd("Overlay : jeu = " + (g?.Name ?? "aucun") + (g != null ? " · fiches de succès : " + AchGamesFor(g).Count(a => a.Total > 0) : "")); } catch { }          // jeu émulé lancé depuis Sanctuary (Wii, GameCube, SNES, N64…) : repéré par le suivi de session

        if (cfg.OverlayPause) { try { OvPauseGame(g); } catch { } }          // jeu PC : gelé pendant l'overlay (la manette ne le fait plus bouger) ; repris à la fermeture
        string logoOnly = null;          // autre console émulée (Sega, PlayStation…) : son logo seul s'affiche à côté de l'heure, sans changer l'habillage
        string nintLabel = null;          // console Nintendo émulée (Wii, GameCube, SNES, N64) : même habillage clair, nom de la console en bandeau
        try          // jeu lancé depuis Sanctuary : la console de sa ROM fait foi (RetroArch sert à la fois pour la Super Nintendo et la N64)
        {
            var entG = g != null ? EmuEntryOf(g) : null;
            if (entG != null) logoOnly = entG.Console switch { "md" => "Mega Drive", "sms" => "Master System", "saturn" => "Saturn", "dc" => "Dreamcast", "ps1" => "PS1", "ps2" => "PS2", _ => null };
            if (entG != null) nintLabel = entG.Console switch { "snes" => "Super Nintendo", "nes" => "NES", "n64" => "Nintendo 64", "wii" => IsGameCubeFile(entG.Path) ? "GameCube" : "Wii", _ => null };
        }
        catch { }
        // sinon l'émulateur qui tourne fait foi (Dolphin = Wii / GameCube, Snes9x = Super Nintendo, RMG = Nintendo 64)
        if (nintLabel == null)
        {
            try
            {
                var run = Process.GetProcesses().Select(q => { try { return q.MainWindowHandle != IntPtr.Zero ? q.ProcessName.ToLowerInvariant() : ""; } catch { return ""; } }).ToList();
                var plAll = string.Join(" ", g?.Platforms ?? new List<string>());
                if ((g?.Platforms ?? new List<string>()).Any(pp => (pp ?? "").Contains("PC", StringComparison.OrdinalIgnoreCase))) run.Clear();          // jeu PC : un émulateur ouvert à côté ne change pas l'habillage
                if (run.Any(pn => pn.Contains("dolphin"))) nintLabel = plAll.Contains("GameCube") ? "GameCube" : "Wii";
                else if (run.Any(pn => pn.Contains("snes9x") || pn.Contains("bsnes") || pn.Contains("mesen"))) nintLabel = "Super Nintendo";
                else if (run.Any(pn => pn.Contains("rmg"))) nintLabel = "Nintendo 64";
            }
            catch { }
        }
        if (nintLabel == null)          // pas d'émulateur reconnu : plateformes de la fiche (une fiche N64 peut aussi lister « Wii » : Virtual Console)
        {
            try
            {
                var pl = g?.Platforms ?? new List<string>();
                if (!pl.Any(p => (p ?? "").Contains("PC", StringComparison.OrdinalIgnoreCase)))
                    nintLabel = pl.Contains("GameCube") ? "GameCube" : pl.Contains("Wii") ? "Wii" : pl.Contains("Super Nintendo") ? "Super Nintendo" : pl.Contains("Nintendo 64") ? "Nintendo 64" : null;
            }
            catch { }
        }
        if (nintLabel == "Wii")          // une fiche GameCube peut porter « Wii » : le nom du jeu connu ou l'identifiant (G…) dans le titre de la fenêtre Dolphin tranche
        {
            try
            {
                bool gcTitle = g != null && GcTitles.IsMatch(g.Name ?? "");
                if (!gcTitle) gcTitle = Process.GetProcesses().Any(q => { try { return q.ProcessName.ToLowerInvariant().Contains("dolphin") && System.Text.RegularExpressions.Regex.IsMatch(q.MainWindowTitle ?? "", @"\(G[A-Z0-9]{5}\)"); } catch { return false; } });
                if (gcTitle) nintLabel = "GameCube";
            }
            catch { }
        }
        bool wiiLook = retroOverlay || nintLabel != null;          // jeu Dolphin (Wii / GameCube) : habillage clair façon menu Wii
        var cyan = wiiLook ? Color.FromRgb(0x00, 0x9A, 0xDA) : Color.FromRgb(0x00, 0xF0, 0xFF);
        var tintC = wiiLook ? Color.FromRgb(0x28, 0x50, 0x78) : Colors.White;
        SolidColorBrush Br(Color c, byte a = 255) { var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); b.Freeze(); return b; }
        void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
        TextBlock T(string text, double size, bool bold, Brush fg) => new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = fg, TextWrapping = TextWrapping.Wrap };
        Brush txtBr = wiiLook ? Br(Color.FromRgb(0x2B, 0x3A, 0x4B)) : Brushes.White;
        var grey = wiiLook ? Br(Color.FromRgb(0x5E, 0x70, 0x84)) : Br(Colors.White, 0xB0);
        var panelBg = wiiLook ? Br(Color.FromRgb(0xF6, 0xFA, 0xFE), 0xF4) : Br(Color.FromRgb(0x10, 0x14, 0x1E), 0xEE);

        // ── page « Succès » : liste en texte (débloqués récemment, puis à débloquer)
        var achList = new StackPanel();
        var achLoading = T("Chargement des succès…", 15, false, grey);
        achList.Children.Add(achLoading);
        var achScroll = new ScrollViewer { Content = achList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        var achHead = new StackPanel();          // titre « x / y succès débloqués » + barre : fixe en haut, ne défile pas avec la liste
        var achPage = new Grid();
        achPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        achPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        achPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        achPage.Children.Add(achHead); Grid.SetRow(achScroll, 1); achPage.Children.Add(achScroll);
        var achStat = T("", 12, false, grey); achStat.Margin = new Thickness(0, 6, 0, 0); Grid.SetRow(achStat, 2); achPage.Children.Add(achStat);          // état de l'actualisation automatique
        List<AchGame> hits = new();
        if (g != null) { try { hits = AchGamesFor(g).Where(a => a.Total > 0).ToList(); } catch { } }
        if (wiiLook && g != null)          // jeu Wii / GameCube : on affiche les trophées RetroAchievements (jeu même jamais joué sur le compte : cherché par son nom dans la liste de sa console)
        {
            var raHits = hits.Where(a => a.Source == "ra" && !System.Text.RegularExpressions.Regex.IsMatch(a.Name ?? "", @"(?i)subset")).ToList();          // les sous-ensembles RetroAchievements (« [Subset - …] », 1 à quelques succès) ne sont pas le jeu
            if (raHits.Count > 0) hits = raHits;
            else if (!string.IsNullOrWhiteSpace(cfg.RaUser) && !string.IsNullOrWhiteSpace(cfg.RaKey) && (nintLabel != null || retroOverlay))
            {
                string plat0 = string.Join(" ", g.Platforms ?? new List<string>()).ToLowerInvariant();
                hits = new List<AchGame> { new AchGame { Source = "ra", Name = g.Name, Detail = "RetroAchievements · " + (nintLabel ?? (plat0.Contains("gamecube") ? "GameCube" : "Wii")), Total = 1 } };
            }
        }
        var aRows = new List<(AchItem It, Border Box, TextBlock Guide)>();
        var aTrans = new List<(AchItem It, TextBlock Tt, TextBlock Dt, string Pre, string Suf)>();          // titres et descriptions à traduire en français
        int aSel = 0; bool inList = false;
        string kindOf = hits.Count > 0 ? AchKind(hits[0].Detail) : "";          // plateforme du jeu : choisit le site de guide
        async void ShowGuide(AchItem it, TextBlock tb)
        {
            if (g == null) return;
            if (tb.Visibility == Visibility.Visible) { tb.Visibility = Visibility.Collapsed; return; }          // 2e appui : referme l'astuce
            string basic = (string.IsNullOrWhiteSpace(it.Desc) ? "" : "🎯 Objectif : " + it.Desc + "\n") + (it.Rarity.HasValue ? "📊 Seulement " + it.Rarity.Value.ToString("0.#") + " % des joueurs l'ont obtenu.\n" : "");
            tb.Visibility = Visibility.Visible; tb.Text = basic + "🔎 Recherche de l'astuce PSTHC… (quelques secondes)";
            try
            {
                var work = Task.Run(() => AchGuideAsync(g.Name, it.Title, it.Desc, kindOf));
                string txt = null;
                if (await Task.WhenAny(work, Task.Delay(90000)) == work) txt = await work;
                else LogAdd("Guide succès : délai dépassé pour « " + it.Title + " »");
tb.Text = string.IsNullOrWhiteSpace(txt)
                    ? basic + "💡 Pas d'astuce détaillée trouvée en ligne.\nⓍ : ouvrir un guide web"
                    : basic + "💡 " + txt;
            }
            catch (Exception ex) { tb.Text = "Guide indisponible : " + ex.Message; }
        }
        void OpenGuideWeb(AchItem it)          // fenêtre de guide (recherche web / vidéo / sites de guides), au-dessus du jeu ; l'overlay se ferme pour lui laisser la place
        {
            if (g == null) return;
            string gname = g.Name, tt = it.Title, uu = it.Url;
            LogAdd("Guide succès : ouverture pour « " + tt + " » (" + gname + ")");
            overlayWin?.Close();
            Dispatcher.BeginInvoke(new Action(() => { try { var gw = new AchGuideWindow(null, gname, tt, uu, kindOf) { Topmost = true }; gw.Show(); gw.Activate(); } catch (Exception ex) { LogAdd("Guide succès : " + ex.Message); } }));
        }
        void HighlightA()
        {
            for (int i = 0; i < aRows.Count; i++)
            {
                bool on = inList && i == aSel;
                aRows[i].Box.BorderBrush = on ? Br(cyan) : Brushes.Transparent;
                aRows[i].Box.Background = on ? Br(cyan, 0x25) : Brushes.Transparent;
                if (on) aRows[i].Box.BringIntoView();
            }
        }
        void AchRow(AchItem it)
        {
            bool unlocked = it.Earned == true;
            var box = new StackPanel();
            System.Windows.Media.Imaging.BitmapImage badge = null;          // logo du succès (à la place du cadenas)
            try { if (!string.IsNullOrWhiteSpace(it.Icon) && Uri.TryCreate(it.Icon, UriKind.Absolute, out var iu) && (iu.Scheme == "https" || iu.Scheme == "http")) { badge = new System.Windows.Media.Imaging.BitmapImage(); badge.BeginInit(); badge.UriSource = iu; badge.DecodePixelWidth = 80; badge.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; badge.EndInit(); } } catch { badge = null; }
            string pre = unlocked ? (it.Date > 0 && Fr.Now - it.Date < 10800 ? "🆕  " : "✔  ") : (badge != null ? "" : "🔒  ");
            string suf = unlocked && it.Date > 0 ? "   · " + DateTimeOffset.FromUnixTimeSeconds((long)it.Date).LocalDateTime.ToString("dd/MM/yyyy") : (it.Rarity != null ? "   · " + it.Rarity.Value.ToString("0.#") + " %" : "");
            var ttb = T(pre + (string.IsNullOrWhiteSpace(it.Title) ? "Succès" : it.Title) + suf, 16, true, unlocked ? Br(wiiLook ? Color.FromRgb(0x2E, 0x9E, 0x3E) : Color.FromRgb(0x8B, 0xD1, 0x5C)) : txtBr);
            box.Children.Add(ttb);
            TextBlock dtb = null;
            if (!string.IsNullOrWhiteSpace(it.Desc)) { dtb = T(it.Desc, 13, false, grey); dtb.Margin = new Thickness(pre.Length == 0 ? 0 : 26, 2, 0, 0); box.Children.Add(dtb); }
            aTrans.Add((it, ttb, dtb, pre, suf));
            var gtb = T("", 13, false, Br(cyan)); gtb.Margin = new Thickness(pre.Length == 0 ? 0 : 26, 8, 0, 0); gtb.Visibility = Visibility.Collapsed; box.Children.Add(gtb);
            UIElement rowChild = box;
            if (badge != null)
            {
                var img = new Image { Source = badge, Width = 46, Height = 46, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Opacity = unlocked ? 1.0 : 0.45, ClipToBounds = true };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var rowGrid = new Grid(); rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(box, 1); rowGrid.Children.Add(img); rowGrid.Children.Add(box); rowChild = rowGrid;
            }
            var bd = new Border { Child = rowChild, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
            bd.MouseLeftButtonUp += (_, _) => ShowGuide(it, gtb);          // à la souris (en mode manette, les clics sont bloqués)
            aRows.Add((it, bd, gtb)); achList.Children.Add(bd);
        }
        int tipGen = 0;
        void RenderAch(List<AchItem> list)
        {
            bool wasIn = inList; int wasSel = aSel;          // le rechargement des succès (cache puis liste fraîche) ne doit pas sortir de la liste
            achList.Children.Clear(); achHead.Children.Clear(); aRows.Clear(); aTrans.Clear(); inList = false;
            if (list == null || list.Count == 0) { achList.Children.Add(T("Liste des succès indisponible pour ce jeu.", 15, false, grey)); return; }
            Dispatcher.BeginInvoke(new Action(() => { if (wasIn && aRows.Count > 0) { inList = true; aSel = Math.Min(wasSel, aRows.Count - 1); HighlightA(); } }), System.Windows.Threading.DispatcherPriority.Background);
            if (hits.Count > 0)
            {
                bool liveCount = list.Any(x => x.Earned.HasValue) && (wiiLook || hits.Count == 1);          // compte tiré de la liste fraîche : un succès débloqué à l'instant s'ajoute tout de suite (les fiches Exophase ne bougent qu'à la synchronisation)
                int e0 = liveCount ? list.Count(x => x.Earned == true) : hits.Sum(a => a.Earned), t0 = liveCount ? list.Count : hits.Sum(a => a.Total);
                achHead.Children.Add(T($"{e0} / {t0} succès débloqués  ·  {(t0 > 0 ? (int)Math.Round(100.0 * e0 / t0) : 0)} %", 20, true, Br(cyan)));
                achHead.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = t0 > 0 ? 100.0 * e0 / t0 : 0, Height = 8, Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(0), Foreground = Br(cyan), Background = Br(tintC, 0x22) });
                achHead.Children.Add(new Border { Height = 16 });
            }
            var gotAll = list.Where(x => x.Earned == true).OrderByDescending(x => x.Date).ToList();
            var fresh3 = gotAll.Where(x => x.Date > 0 && Fr.Now - x.Date < 10800).ToList();          // débloqués dans les 3 dernières heures : tout en haut
            var got = gotAll.Except(fresh3).ToList();          // tous les succès débloqués restent dans la liste (plus seulement les 5 derniers)
            var todo = list.Where(x => x.Earned != true).OrderByDescending(x => x.Rarity ?? -1).ToList();
            var near = todo.Where(x => x.Rarity.HasValue && x.Rarity.Value > 0 && !string.IsNullOrWhiteSpace(x.Title)).Take(3).ToList();          // les plus faciles : ceux que le plus de joueurs ont débloqués
            if (near.Count > 0)
            {
                achHead.Children.Add(T("🎯 À PORTÉE  ·  les plus faciles à débloquer", 12, true, Br(cyan)));
                foreach (var nx in near) achHead.Children.Add(new TextBlock { Text = "•  " + nx.Title + "   ·   " + nx.Rarity.Value.ToString("0.#") + " % des joueurs", FontSize = 14, Foreground = txtBr, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
                achHead.Children.Add(new Border { Height = 14 });
            }
            if (fresh3.Count > 0) { achList.Children.Add(T("🆕 DÉBLOQUÉS À L'INSTANT", 12, true, Br(cyan))); achList.Children.Add(new Border { Height = 8 }); foreach (var it in fresh3) AchRow(it); achList.Children.Add(new Border { Height = 10 }); }
            if (todo.Count > 0) { achList.Children.Add(T("À DÉBLOQUER  ·  ✚ + Ⓐ : astuce  ·  Ⓧ : guide web", 12, true, grey)); achList.Children.Add(new Border { Height = 8 }); foreach (var it in todo) AchRow(it); }
            if (got.Count > 0) { achList.Children.Add(T("DÉBLOQUÉS", 12, true, Br(cyan))); achList.Children.Add(new Border { Height = 8 }); foreach (var it in got) AchRow(it); }
            // astuce sous chaque trophée (version courte, la page PSTHC n'est lue qu'une fois) ; Ⓐ affiche l'astuce en entier
            if (aTrans.Count > 0)          // tous les succès en français, quel que soit le jeu (traduction mise en cache, comme la page Succès)
            {
                var snapT = aTrans.ToList(); int trOk = 0, trKo = 0; string trErr = null;
                try { LogAdd("Overlay : traduction de " + snapT.Count(rt => rt.It.Lang != "fr") + " succès en français (sur " + snapT.Count + ", source " + (hits.Count > 0 ? hits[0].Source : "?") + ")"); } catch { }
                _ = Task.Run(async () =>
                {
                    var gateT = new SemaphoreSlim(3);
                    await Task.WhenAll(snapT.Where(rt => rt.It.Lang != "fr").Select(async rt =>
                    {
                        await gateT.WaitAsync();
                        try
                        {
                            if (overlayWin == null) return;
                            var srcT = (rt.It.Title + "\n" + rt.It.Desc).Trim();
                            int hT; unchecked { hT = 23; foreach (var chT in srcT) hT = hT * 31 + chT; if (hT == int.MinValue) hT = 0; }
                            var frT = await translator.TranslateAsync(-Math.Abs(hT % 2000000000) - 1, srcT, CancellationToken.None);
                            if (string.IsNullOrWhiteSpace(frT)) return;
                            var partsT = frT.Split(new[] { '\n' }, 2, StringSplitOptions.RemoveEmptyEntries);
                            await Dispatcher.InvokeAsync(() => { if (overlayWin == null) return; rt.Tt.Text = rt.Pre + partsT[0].Trim() + rt.Suf; if (partsT.Length > 1 && rt.Dt != null) rt.Dt.Text = partsT[1].Trim(); });
                            Interlocked.Increment(ref trOk);
                        }
                        catch (Exception exT) { Interlocked.Increment(ref trKo); trErr ??= exT.Message; }
                        finally { gateT.Release(); }
                    }));
                    if (trKo > 0) { try { LogAdd("Overlay : traduction des succès : " + trOk + " faits, " + trKo + " échecs (" + trErr + ")"); } catch { } }
                });
            }
            if (g == null || wiiLook) return;          // les astuces PSTHC concernent les jeux PlayStation
            int gen = ++tipGen; var snap = aRows.ToList(); string gname0 = g.Name;
            _ = Task.Run(async () =>
            {
                int fails = 0;
                foreach (var r in snap)
                {
                    if (gen != tipGen || overlayWin == null) return;
                    string txt = null;
                    try { txt = await AchGuideAsync(gname0, r.It.Title, r.It.Desc); } catch { }
                    if (gen != tipGen) return;
                    if (string.IsNullOrWhiteSpace(txt)) { if (++fails >= 3) return; continue; }
                    fails = 0;
                    var shortTxt = txt.Length > 260 ? txt.Substring(0, 260).TrimEnd() + "…  (Ⓐ : tout lire)" : txt;
                    await Dispatcher.InvokeAsync(() => { if (gen == tipGen && r.Guide.Visibility != Visibility.Visible) { r.Guide.Text = "💡 " + shortTxt; r.Guide.Visibility = Visibility.Visible; } });
                }
            });
        }
        if (g != null && hits.Count > 0)
        {
            var src = wiiLook ? hits.OrderByDescending(a => a.Total).ThenByDescending(a => a.Earned).First() : hits.OrderByDescending(a => a.Earned).First();          // jeu Dolphin : l'ensemble le plus fourni (le jeu complet)
            _ = Task.Run(async () =>
            {
                try
                {
                    var ckey = NormName(src.Name) + "|" + NormName(src.Detail ?? "");
                    try { var cache = Json.Read<Dictionary<string, List<AchItem>>>(Path.Combine(Paths.Data, "ach_items.json")); if (cache != null && cache.TryGetValue(ckey, out var cached) && cached.Count > 0) { await Dispatcher.InvokeAsync(() => RenderAch(cached)); } } catch { }          // la liste en cache s'affiche tout de suite, puis la liste fraîche la remplace
                    List<AchItem> fresh = null;
                    try { fresh = await LoadAchItemsAsync(src); await Dispatcher.InvokeAsync(() => RenderAch(fresh)); }
                    catch (Exception ex0) { await Dispatcher.InvokeAsync(() => achStat.Text = "⚠ lecture impossible : " + ex0.Message); LogAdd("Overlay succès : première lecture impossible (" + ex0.Message + ") : nouvel essai dans 15 s"); }          // une erreur au premier chargement n'arrête plus la mise à jour automatique
                    string lastSig = fresh == null ? null : string.Join("|", fresh.Where(x => x.Earned == true).Select(x => x.Title));
                    string lastErr = null;
                    while (overlayWin != null)          // overlay ouvert : la liste se met à jour toute seule dès qu'un succès est débloqué
                    {
                        await Task.Delay(src.Source == "ra" && src.AppId > 0 ? 7000 : 15000);          // RetroAchievements (SNES, N64…) : une seule requête légère, donc plus souvent
                        if (overlayWin == null) break;
                        try
                        {
                            var again = await LoadAchItemsAsync(src);
                            string sig = string.Join("|", (again ?? new List<AchItem>()).Where(x => x.Earned == true).Select(x => x.Title));
                            if (again != null) { int ne = again.Count(x => x.Earned == true), nt = again.Count; var srcName = achSources?.LastSource ?? "?"; await Dispatcher.InvokeAsync(() => achStat.Text = "Actualisé à " + DateTime.Now.ToString("HH:mm:ss") + "  ·  " + ne + " / " + nt + " débloqués  ·  " + srcName); }
                            if (sig != lastSig && again != null && again.Count > 0) { lastSig = sig; lastErr = null; LogAdd("Overlay succès : mise à jour (" + again.Count(x => x.Earned == true) + " / " + again.Count + " débloqués, source : " + (achSources?.LastSource ?? "?") + ")"); await Dispatcher.InvokeAsync(() => RenderAch(again)); }
                        }
                        catch (Exception exL) { await Dispatcher.InvokeAsync(() => achStat.Text = "⚠ actualisation impossible (" + DateTime.Now.ToString("HH:mm:ss") + ") : " + exL.Message); if (exL.Message != lastErr) { lastErr = exL.Message; LogAdd("Overlay succès : actualisation impossible (" + exL.Message + ")"); } }
                    }
                }
                catch (Exception ex) { LogAdd("Overlay succès : " + ex.Message); await Dispatcher.InvokeAsync(() => { achLoading.Text = wiiLook ? ex.Message : "Liste des succès indisponible."; }); }
            });
        }
        else achLoading.Text = g == null ? "Aucun jeu détecté." : wiiLook ? "Trophées RetroAchievements : renseigne ton pseudo et ta clé API RetroAchievements dans les Paramètres de Sanctuary." : "Aucune donnée de succès pour ce jeu.";
        try { LogAdd("Overlay : jeu = " + (g?.Name ?? "aucun") + " · fiches de succès trouvées = " + hits.Count + " · Wiimote : " + WiimotePad.OvDiag); } catch { }          // aide au diagnostic : jeu repéré, succès et dernier rapport de la Wiimote

        // ── page « Temps de jeu »
        var timePage = new StackPanel();
        timePage.Children.Add(T(g != null ? g.Name : "Jeu en cours", 28, true, txtBr));
        timePage.Children.Add(new Border { Height = 18 });
        timePage.Children.Add(T("SESSION", 12, true, Br(cyan)));
        var sessionTb = T("", 44, true, txtBr); sessionTb.FontFamily = new FontFamily("Consolas"); timePage.Children.Add(sessionTb);
        timePage.Children.Add(new Border { Height = 12 });
        timePage.Children.Add(T("TEMPS TOTAL", 12, true, Br(cyan)));
        var totalTb = T("", 28, true, txtBr); totalTb.FontFamily = new FontFamily("Consolas"); timePage.Children.Add(totalTb);

        // ── page « Captures » : les dernières captures d'écran enregistrées
        var capsPage = new StackPanel();
        var capsScroll = new ScrollViewer { Content = capsPage, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        void RefreshCaps()
        {
            capsPage.Children.Clear();
            capsPage.Children.Add(T("CAPTURES D'ÉCRAN", 12, true, Br(cyan))); capsPage.Children.Add(new Border { Height = 10 });
            try
            {
                var dir = Path.Combine(Paths.Data, "Captures");
                var files = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.png").OrderByDescending(x => x.LastWriteTime).Take(12).ToList() : new List<FileInfo>();
                if (files.Count == 0) capsPage.Children.Add(T("Aucune capture pour l'instant : choisis « Capture d'écran » dans le menu.", 15, false, grey));
                foreach (var fi in files) { capsPage.Children.Add(T("📸  " + fi.Name, 14, false, txtBr)); var d = T(fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm"), 12, false, grey); d.Margin = new Thickness(26, 2, 0, 8); capsPage.Children.Add(d); }
                capsPage.Children.Add(T("Dossier : " + dir, 12, false, Br(tintC, 0x70)));
            }
            catch (Exception ex) { capsPage.Children.Add(T("Lecture impossible : " + ex.Message, 13, false, grey)); }
        }

        // ── page « Amis » : contacts de Sanctuary (en ligne / en jeu), comme la liste d'amis de Steam
        var friendsPage = new StackPanel();
        var friendsScroll = new ScrollViewer { Content = friendsPage, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        var green = Color.FromRgb(0x4C, 0xD9, 0x64);
        void RefreshFriends()
        {
            friendsPage.Children.Clear();
            friendsPage.Children.Add(T("AMIS", 12, true, Br(cyan))); friendsPage.Children.Add(new Border { Height = 10 });
            try
            {
                var cs = Contacts.Contacts;
                if (cs.Count == 0) { friendsPage.Children.Add(T("Aucun contact : ajoute des amis dans l'onglet Amis de Sanctuary.", 15, false, grey)); return; }
                if (contactLive.Count == 0) _ = ContactWatchTickAsync();
                string NameOf(Contact c) => !string.IsNullOrWhiteSpace(c.Name) ? c.Name : (contactLive.TryGetValue(c, out var lq) && !string.IsNullOrWhiteSpace(lq.Persona) ? lq.Persona : (!string.IsNullOrWhiteSpace(c.Xbox) ? c.Xbox : c.Steam ?? "?"));
                int Rank(Contact c) => contactLive.TryGetValue(c, out var l) ? (!string.IsNullOrEmpty(l.Game) ? 0 : l.State == 1 ? 1 : l.State == 2 ? 2 : 3) : 3;
                int on = cs.Count(c => Rank(c) < 3);
                friendsPage.Children.Add(T(on + " en ligne sur " + cs.Count, 18, true, txtBr)); friendsPage.Children.Add(new Border { Height = 12 });
                foreach (var c in cs.OrderBy(Rank).ThenBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
                {
                    int rk = Rank(c); contactLive.TryGetValue(c, out var lv);
                    var dot = rk == 0 ? Br(cyan) : rk == 1 ? Br(green) : rk == 2 ? Br(Color.FromRgb(0xFF, 0xB8, 0x4D)) : Br(tintC, 0x40);
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
                    row.Children.Add(new TextBlock { Text = "●  ", FontSize = 14, Foreground = dot });
                    row.Children.Add(new TextBlock { Text = NameOf(c), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = rk < 3 ? txtBr : grey });
                    friendsPage.Children.Add(row);
                    var sub = rk == 0 ? "Joue à " + lv.Game : rk == 1 ? "En ligne" : rk == 2 ? "Absent" : "Hors ligne";
                    var st2 = T(sub, 12, false, rk == 0 ? Br(cyan) : grey); st2.Margin = new Thickness(22, 0, 0, 10); friendsPage.Children.Add(st2);
                }
            }
            catch (Exception ex) { friendsPage.Children.Add(T("Lecture impossible : " + ex.Message, 13, false, grey)); }
        }

        // ── page « Système » : processeur, mémoire, disque, batterie
        var sysPage = new StackPanel();
        var sysTb = T("", 16, false, txtBr); sysTb.FontFamily = new FontFamily("Consolas"); sysTb.LineHeight = 30;
        sysPage.Children.Add(T("SYSTÈME", 12, true, Br(cyan))); sysPage.Children.Add(new Border { Height = 10 }); sysPage.Children.Add(sysTb);
        var padPage = new StackPanel();          // page « Manettes » : manettes détectées + test des boutons en direct
        var padTb = T("", 15, false, txtBr); padTb.FontFamily = new FontFamily("Consolas"); padTb.LineHeight = 26; padTb.TextWrapping = TextWrapping.Wrap;
        padPage.Children.Add(T("MANETTES", 12, true, Br(cyan))); padPage.Children.Add(new Border { Height = 10 }); padPage.Children.Add(padTb);
        void RefreshPads()
        {
            try
            {
                var sbp = new System.Text.StringBuilder();
                int nPads = 0;
                for (uint up = 0; up < 4; up++)
                {
                    XPadState xp = default; bool okp = false;
                    try { okp = XInputState(up, out xp) == 0; } catch { }
                    if (!okp) continue;
                    nPads++;
                    var nm = PadMaskName(PadMaskOf(xp)).Replace("aucune", "—");
                    sbp.AppendLine("Xbox n°" + (up + 1) + "   connectée");
                    sbp.AppendLine("   boutons : " + nm);
                    sbp.AppendLine("   stick G " + xp.LX + "," + xp.LY + "   stick D " + xp.RX + "," + xp.RY + "   gâchettes " + xp.LT + "/" + xp.RT);
                    sbp.AppendLine();
                }
                if (nPads == 0) { sbp.AppendLine("Aucune manette Xbox détectée."); sbp.AppendLine(); }
                sbp.AppendLine("Wiimote   " + (WiimotePad.Connected ? "connectée" : "non connectée") + (WiimotePad.Connected && WiimotePad.Nunchuk ? " + Nunchuk" : ""));
                if (WiimotePad.Connected) sbp.AppendLine("   dernier rapport : " + WiimotePad.OvDiag);
                sbp.AppendLine();
                for (uint jid = 0; jid < 16; jid++)          // autres manettes vues par Windows (PlayStation, Switch Pro, 8BitDo, génériques…) ; les Xbox sont déjà listées plus haut
                {
                    try
                    {
                        var jx = new JoyInfoEx { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                        if (joyGetPosEx(jid, ref jx) != 0) continue;
                        if (joyGetDevCapsW((UIntPtr)jid, out var jc, (uint)System.Runtime.InteropServices.Marshal.SizeOf<JoyCapsW>()) != 0) continue;
                        if (jc.Mid == 0x045E || (jc.Mid == 0x057E && (jc.Pid == 0x0306 || jc.Pid == 0x0330)) || jc.Mid == 0x0955) continue;          // Xbox (XInput), Wiimote, SHIELD : lignes dédiées
                        string fam = jc.Mid == 0x054C ? "PlayStation (DualShock / DualSense)" : jc.Mid == 0x057E ? "Nintendo (Switch Pro / Joy-Con)" : jc.Name;
                        var pressedJ = new List<string>(); for (int bi = 0; bi < 24; bi++) if ((jx.Buttons & (1u << bi)) != 0) pressedJ.Add("B" + (bi + 1));
                        string povJ = jx.POV == 0xFFFF || jx.POV == 0xFFFFFFFF ? "" : "   croix " + (jx.POV / 100) + "°";
                        sbp.AppendLine(fam + "   connectée");
                        sbp.AppendLine("   boutons : " + (pressedJ.Count == 0 ? "—" : string.Join(" + ", pressedJ)) + povJ);
                        sbp.AppendLine();
                    }
                    catch { }
                }
                sbp.AppendLine("NVIDIA SHIELD   " + (ShieldBridge.Active ? "active (vue comme manette Xbox)" : "non détectée"));
                sbp.AppendLine();
                sbp.AppendLine("Appuie sur un bouton : il s'affiche ci-dessus. Les réglages des touches du jeu se font dans l'émulateur.");
                padTb.Text = sbp.ToString();
            }
            catch (Exception exP) { padTb.Text = "Lecture impossible : " + exP.Message; }
        }
        void RefreshSys()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                if (OvSysTimes(out var idle, out var kern, out var user))
                {
                    ulong busy = kern + user - idle, dI = idle - ovPrevIdle, dB = busy - ovPrevBusy;
                    if (ovPrevIdle != 0 && dI + dB > 0) sb.AppendLine("Processeur   " + (int)Math.Round(100.0 * dB / (dI + dB)) + " %");
                    ovPrevIdle = idle; ovPrevBusy = busy;
                }
                var ms = new OvMemStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<OvMemStatus>() };
                if (OvGlobalMem(ref ms)) sb.AppendLine("Mémoire      " + ((ms.TotalPhys - ms.AvailPhys) / 1073741824.0).ToString("0.0") + " / " + (ms.TotalPhys / 1073741824.0).ToString("0.0") + " Go  (" + ms.Load + " %)");
                try { var dr = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))); sb.AppendLine("Disque " + dr.Name.TrimEnd('\\') + "     " + (dr.AvailableFreeSpace / 1073741824.0).ToString("0") + " Go libres"); } catch { }
                try
                {
                    var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                    if (((int)ps.BatteryChargeStatus & 128) == 0) sb.AppendLine("Batterie     " + (int)Math.Round(ps.BatteryLifePercent * 100) + " %" + (ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "  (secteur)" : ""));
                }
                catch { }
                sb.AppendLine("Heure        " + DateTime.Now.ToString("dddd d MMMM, HH:mm"));
                sysTb.Text = sb.ToString();
            }
            catch (Exception ex) { sysTb.Text = "Lecture impossible : " + ex.Message; }
        }

        // ── page « Musique » : les fichiers du dossier Musique
        var musicPage = new StackPanel();
        var musicScroll = new ScrollViewer { Content = musicPage, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        var mRows = new List<Border>(); int mSel = 0; bool inMusic = false;
        void HighlightM()
        {
            for (int i = 0; i < mRows.Count; i++)
            {
                bool on = inMusic && i == mSel;
                mRows[i].BorderBrush = on ? Br(cyan) : Brushes.Transparent;
                mRows[i].Background = on ? Br(cyan, 0x25) : Brushes.Transparent;
                if (on) mRows[i].BringIntoView();
            }
        }
        void RefreshMusic()
        {
            musicPage.Children.Clear(); mRows.Clear();
            musicPage.Children.Add(T("MUSIQUE", 12, true, Br(cyan))); musicPage.Children.Add(new Border { Height = 10 });
            var now = MusicNow;
            if (now != null) { musicPage.Children.Add(T("▶  " + now, 18, true, Br(cyan))); musicPage.Children.Add(new Border { Height = 12 }); }
            var list = MusicList();
            if (list.Count == 0)
            {
                musicPage.Children.Add(T("Aucune musique. Copie tes fichiers (mp3, wav, wma, m4a, flac, ogg) dans ce dossier :", 15, false, grey));
                musicPage.Children.Add(new Border { Height = 8 }); musicPage.Children.Add(T(MusicDir, 13, false, txtBr));
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                int k = i;
                var bd = new Border { Child = T((i == MusicIndex ? "▶  " : "♪  ") + Path.GetFileNameWithoutExtension(list[i]), 15, false, txtBr), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
                bd.MouseLeftButtonUp += (_, _) => { MusicPlay(k); RefreshMusic(); };
                mRows.Add(bd); musicPage.Children.Add(bd);
            }
            musicPage.Children.Add(new Border { Height = 10 }); musicPage.Children.Add(T("Dossier : " + MusicDir, 12, false, Br(tintC, 0x70)));
        }

        // ── menu latéral (façon Steam) : pages et actions
        var entries = new List<(string Icon, string Label, int Page, Action Act)>();   // Page : 0 succès, 1 temps de jeu, -1 action
        int quitIdx = -1;
        entries.Add(("🏆", "Succès", 0, null));
        entries.Add(("👥", "Amis", 3, null));
        entries.Add(("⏱", "Temps de jeu", 1, null));
        entries.Add(("🖥", "Système", 4, null));
        entries.Add(("🎮", "Manettes", 6, null));
        entries.Add(("📸", "Captures", 2, null));
        entries.Add(("🎵", "Musique", 5, null));
        entries.Add(("⏮", "Précédent", -1, () => { if (!MusicPrev()) Key(0xB1); }));
        entries.Add(("⏯", "Lecture / pause", -1, () => { if (!MusicToggle()) Key(0xB3); }));
        entries.Add(("⏭", "Suivant", -1, () => { if (!MusicNext()) Key(0xB0); }));
        entries.Add(("🔉", "Volume −", -1, () => Key(0xAE)));
        entries.Add(("🔇", "Muet", -1, () => Key(0xAD)));
        entries.Add(("🔊", "Volume +", -1, () => Key(0xAF)));
        entries.Add(("📸", "Capture d'écran", -1, () => OverlayCapture(g)));
        entries.Add(("↹", "Changer de fenêtre", -1, () => { overlayWin?.Close(); Task.Delay(250).ContinueWith(_ => { keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x09, 0, 0, UIntPtr.Zero); keybd_event(0x09, 0, 2, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); }); }));
        if (g != null) { quitIdx = entries.Count; entries.Add(("⏹", "Quitter le jeu", -1, () => OverlayQuitGame(g))); }
        entries.Add(("🏠", "Retour à Sanctuary", -1, () => { overlayWin?.Close(); RestoreFromTray(); }));
        entries.Add(("✖", "Fermer", -1, () => overlayWin?.Close()));

        var pageHost = new Grid();
        int sel = 0; bool quitArmed = false, padMode = false;
        var rows = new List<Border>(); var rowTxt = new List<TextBlock>();
        void ShowPage(int p)
        {
            pageHost.Children.Clear();
            if (p == 2) RefreshCaps(); else if (p == 3) RefreshFriends(); else if (p == 4) RefreshSys(); else if (p == 5) RefreshMusic(); else if (p == 6) RefreshPads();
            pageHost.Children.Add(p == 0 ? (UIElement)achPage : p == 2 ? capsScroll : p == 3 ? friendsScroll : p == 4 ? sysPage : p == 5 ? (UIElement)musicScroll : p == 6 ? padPage : timePage);
        }
        ScrollViewer CurScroll() => entries[sel].Page switch { 0 => achScroll, 2 => capsScroll, 3 => friendsScroll, 5 => musicScroll, _ => null };
        void UpdateSel()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                bool on = i == sel;
                rows[i].Background = on ? Br(cyan, 0x40) : Br(tintC, 0x12);
                rows[i].BorderBrush = on ? Br(cyan) : Brushes.Transparent;
                if (on) rows[i].BringIntoView();          // le menu défile avec la sélection
            }
            if (quitArmed && sel != quitIdx && quitIdx >= 0) { quitArmed = false; rowTxt[quitIdx].Text = entries[quitIdx].Label; }          // on a changé de ligne : la confirmation est annulée
            if (entries[sel].Page >= 0) ShowPage(entries[sel].Page);
        }
        void Run(int i)
        {
            try
            {
                if (entries[i].Page >= 0) { sel = i; UpdateSel(); if (entries[i].Page == 0) { if (aRows.Count > 0) { inList = true; aSel = 0; HighlightA(); } else ovToast?.Invoke("Aucun succès à afficher pour ce jeu (liste en cours de chargement ou indisponible)"); } else if (entries[i].Page == 5 && mRows.Count > 0) { inMusic = true; mSel = Math.Max(0, MusicIndex); HighlightM(); } return; }
                if (i == quitIdx && !quitArmed) { quitArmed = true; rowTxt[i].Text = "Confirmer ?"; return; }       // deux appuis : pas de fenêtre de confirmation à gérer à la manette
                entries[i].Act();
            }
            catch (Exception ex) { LogAdd("Overlay : " + ex.Message); }
        }
        var menu = new StackPanel();
        var clock = new TextBlock { FontSize = 40, FontWeight = FontWeights.Bold, Foreground = Br(cyan) };
        if (nintLabel != null || logoOnly != null)          // logo de la console à droite de l'heure (sans texte)
        {
            var clockRow = new Grid();
            clockRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            clockRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            clockRow.Children.Add(clock);
            var platName = nintLabel ?? logoOnly;
            FrameworkElement platLogo = null; try { platLogo = PlatformIcons.Create(platName, 56, Br(cyan)); } catch { }          // logo de la console (les mêmes que dans tes collections), sans texte
            var platBox = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (platLogo != null) platBox.Children.Add(platLogo);
            else platBox.Children.Add(new TextBlock { Text = platName == "GameCube" ? "Nintendo GameCube" : platName, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Br(cyan), VerticalAlignment = VerticalAlignment.Center });          // sans logo disponible : le nom en lettres
            Grid.SetColumn(platBox, 1); clockRow.Children.Add(platBox);
            menu.Children.Add(clockRow);
        }
        else menu.Children.Add(clock);
        menu.Children.Add(new TextBlock { Text = g != null ? g.Name : "Aucun jeu détecté", FontSize = 15, Foreground = grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
        var liveTb = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = txtBr, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 0, 0, 10), Visibility = g != null ? Visibility.Visible : Visibility.Collapsed };
        menu.Children.Add(liveTb);
        // vignettes rangées par catégories : MON JEU, SON & MUSIQUE, ACTIONS (3 par ligne)
        int CatOf(int k) => entries[k].Page >= 0 ? 0 : "⏮⏯⏭🔉🔇🔊".Contains(entries[k].Icon) ? 1 : 2;
        string[] catNames = { "MON JEU", "SON & MUSIQUE", "ACTIONS" };
        var tRow = new int[entries.Count]; var tCol = new int[entries.Count];
        System.Windows.Controls.Primitives.UniformGrid tiles = null; int gRow = 0, cCount = 0, lastCat = -1;
        for (int i = 0; i < entries.Count; i++)
        {
            int idx = i, cat = CatOf(i);
            if (cat != lastCat)
            {
                if (lastCat >= 0) gRow += (cCount + 2) / 3;
                lastCat = cat; cCount = 0;
                menu.Children.Add(new TextBlock { Text = catNames[cat], FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Br(cyan), Margin = new Thickness(4, 12, 0, 2) });
                tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
                menu.Children.Add(tiles);
            }
            tRow[i] = gRow + cCount / 3; tCol[i] = cCount % 3; cCount++;
            var ic = new TextBlock { Text = entries[i].Icon, FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, Foreground = txtBr };
            var tx = new TextBlock { Text = entries[i].Label, FontSize = 12.5, Foreground = txtBr, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; st.Children.Add(ic); st.Children.Add(tx);
            var b = new Border { Height = 92, Padding = new Thickness(6), Margin = new Thickness(4), CornerRadius = new CornerRadius(wiiLook ? 22 : 12), BorderThickness = new Thickness(1.5), Child = st };
            b.MouseEnter += (_, _) => { if (padMode) return; sel = idx; UpdateSel(); };
            b.MouseLeftButtonUp += (_, _) => { if (!padMode) Run(idx); };
            rows.Add(b); rowTxt.Add(tx); tiles.Children.Add(b);
        }
        int Near(int row, int col)          // vignette la plus proche dans la ligne demandée, -1 s'il n'y en a pas
        {
            int best = -1;
            for (int k = 0; k < tRow.Length; k++) if (tRow[k] == row && (best < 0 || Math.Abs(tCol[k] - col) < Math.Abs(tCol[best] - col))) best = k;
            return best;
        }
        UpdateSel();
        var toastTb = new TextBlock { FontSize = 13, Foreground = Br(cyan), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        menu.Children.Add(toastTb);
        var wiiDiagTb = new TextBlock { FontSize = 11, Foreground = grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };          // lecture brute de la Wiimote (aide au réglage du Nunchuk)
        menu.Children.Add(wiiDiagTb);
        var toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); toastTb.Visibility = Visibility.Collapsed; };
        ovToast = msg => { toastTb.Text = msg; toastTb.Visibility = Visibility.Visible; toastTimer.Stop(); toastTimer.Start(); };
        menu.Children.Add(new TextBlock { Text = "✚ : choisir    Ⓐ : valider\nⒷ / bouton Xbox ou NVIDIA : fermer\nstick droit, LB / RB : défiler\nSuccès : Ⓐ puis ✚ + Ⓐ = astuce du trophée", FontSize = 12, Foreground = Br(tintC, 0x80), Margin = new Thickness(0, 18, 0, 0) });

        var left = new Border { Width = 440, Background = panelBg, BorderBrush = Br(tintC, 0x20), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(wiiLook ? 30 : 14), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Stretch, Child = new ScrollViewer { Content = menu, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false } };
        var right = new Border { Background = panelBg, BorderBrush = Br(tintC, 0x20), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(wiiLook ? 30 : 14), Padding = new Thickness(24), Margin = new Thickness(20, 0, 0, 0), Child = pageHost };

        if (wiiLook) { foreach (var pnl in new[] { left, right }) pnl.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = 0.35, Color = Color.FromRgb(0x20, 0x50, 0x80) }; }          // panneaux blancs arrondis avec ombre douce, comme le menu Wii
        var main = new Grid { Margin = new Thickness(60, 50, 60, 50), MaxWidth = 1300 };
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.Children.Add(left); Grid.SetColumn(right, 1); main.Children.Add(right);
        double sc = Math.Max(0.6, Math.Min(2.2, SystemParameters.PrimaryScreenHeight / 1080.0));
        main.LayoutTransform = new ScaleTransform(sc, sc);

        var root = new Grid { Background = wiiLook ? Br(Color.FromRgb(0xC8, 0xE0, 0xF2), 0x70) : Br(Colors.Black, 0x80) };         // voile léger : le jeu reste bien visible derrière
        root.Children.Add(main);

        bool opaqueWin = false;          // RMG (N64) : le journal montre l'overlay « visible au premier plan » mais l'écran reste sur le jeu : une fenêtre transparente (calque) n'est pas affichée par-dessus son plein écran → fenêtre opaque
        IntPtr rmgHwnd = IntPtr.Zero;
        try { foreach (var qr in Process.GetProcessesByName("RMG")) { try { if (qr.MainWindowHandle != IntPtr.Zero) { rmgHwnd = qr.MainWindowHandle; opaqueWin = true; } } catch { } } } catch { }
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = !opaqueWin, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
            Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight,
            Background = opaqueWin ? Br(Color.FromRgb(0x14, 0x1C, 0x2C)) : Brushes.Transparent, Content = root, ShowActivated = false, FontFamily = new FontFamily("Segoe UI"), Foreground = txtBr,
        };
        w.SourceInitialized += (_, _) => OvNoActivate(w);

        // manette branchée : elle seule pilote l'overlay (curseur caché et figé, souris ignorée)
        bool anyPad = false;
        for (uint u = 0; u < 4 && !anyPad; u++) { try { anyPad = XInputState(u, out _) == 0; } catch { } }
        if (!anyPad && ShieldBridge.Active) anyPad = true;          // SHIELD lue directement
        if (anyPad)
        {
            padMode = true;
            Mouse.OverrideCursor = Cursors.None;
            if (GetCursorPos(out var cp)) OvPin(cp.X, cp.Y);
            w.PreviewMouseDown += (_, e) => e.Handled = true;
            w.PreviewMouseUp += (_, e) => e.Handled = true;
            w.PreviewMouseMove += (_, e) => e.Handled = true;
            w.PreviewMouseWheel += (_, e) => e.Handled = true;
        }

        void Tick()
        {
            clock.Text = DateTime.Now.ToString("HH:mm");
            try { int pg = entries[sel].Page; if (pg == 4) RefreshSys(); } catch { }
            if (g == null) return;
            DateTime st; bool has; lock (liveStart) has = liveStart.TryGetValue(g.Id, out st);
            liveTb.Text = has ? "⏱  " + ((int)(DateTime.Now - st).TotalHours).ToString("00") + (DateTime.Now - st).ToString(@"\:mm\:ss") + "  de jeu" : "⏱  session en cours";          // temps de jeu réel, à la seconde
            sessionTb.Text = has ? ((int)(DateTime.Now - st).TotalHours).ToString("00") + (DateTime.Now - st).ToString(@"\:mm\:ss") : "en cours";
            try { totalTb.Text = PlayFmt(PlayMinutesTotal(g)); } catch { }
        }
        Tick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            Tick();
            try { var hh = new System.Windows.Interop.WindowInteropHelper(w).Handle; if (hh != IntPtr.Zero) OvSetPos(hh, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); } catch { }      // le jeu reprend parfois le premier plan : on remet l'overlay au-dessus (sans focus)
        };
        timer.Start();
        var padTestTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };          // test des boutons : rafraîchi 6 fois par seconde tant que la page Manettes est ouverte
        padTestTimer.Tick += (_, _) => { try { if (entries[sel].Page == 6) RefreshPads(); } catch { } };
        padTestTimer.Start();
        // le jeu reprend sans cesse le premier plan (surtout en plein écran sans bordure) : on remet l'overlay au-dessus toutes les 250 ms
        void Top() { try { var hh = new System.Windows.Interop.WindowInteropHelper(w).Handle; if (hh != IntPtr.Zero) OvSetPos(hh, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); } catch { } }
        var topTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        topTimer.Tick += (_, _) => Top();
        topTimer.Start();
        // plein écran « exclusif » : le jeu garde le dessus malgré tout. On vérifie que l'overlay est bien visible au centre de l'écran ; sinon il prend le premier plan
        // (le jeu passe en arrière-plan le temps de l'overlay et reprend le focus à la fermeture)
        IntPtr gameHwnd = OvFg(); bool forcedFg = false; int visTries = 0;
        var visTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        visTimer.Tick += (_, _) =>
        {
            try
            {
                var hh = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (hh == IntPtr.Zero || !w.IsVisible || visTries >= 10) return;
                var tf = PresentationSource.FromVisual(w)?.CompositionTarget?.TransformToDevice;
                double sx = tf?.M11 ?? 1, sy = tf?.M22 ?? 1;
                var cp = new OvPt { X = (int)((w.Left + w.ActualWidth / 2) * sx), Y = (int)((w.Top + w.ActualHeight / 2) * sy) };
                if (OvAncestor(OvFromPoint(cp), 2) == hh) { visTries = 0; return; }          // visible : rien à faire
                visTries++; forcedFg = true;
                OvForeground(hh);
            }
            catch { }
        };
        visTimer.Start();

        // navigation à la manette (lecture toutes les 33 ms)
        int lastMask = -1; long nextStep = 0;
        var padTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(33) };
        padTimer.Tick += (_, _) =>
        {
            try
            {
                int m = 0, ry = 0; bool found = false;
                for (uint u = 0; u < 4 && !found; u++)
                {
                             // la manette virtuelle (neutre) est ignorée
                    if (XInputState(u, out var st) != 0) continue;
                    found = true;
                    m = st.Buttons; ry = st.RY;
                    if (wiiLook) wiiDiagTb.Text = "Manette Xbox n°" + u + " : LX " + st.LX + "  LY " + st.LY + "  boutons 0x" + st.Buttons.ToString("X");          // quelle manette pilote l'overlay
                    if ((m & 1) != 0 || st.LY > 16000) m |= 0x10000;        // haut
                    if ((m & 2) != 0 || st.LY < -16000) m |= 0x20000;       // bas
                    if ((m & 4) != 0 || st.LX < -16000) m |= 0x40000;       // gauche
                    if ((m & 8) != 0 || st.LX > 16000) m |= 0x80000;        // droite
                }
                if (!found && ShieldBridge.TryGetState(out var sbt, out _, out _, out var slx, out var sly, out _, out var sry))
                {
                    found = true; m = sbt; ry = sry;
                    if ((m & 1) != 0 || sly > 16000) m |= 0x10000;
                    if ((m & 2) != 0 || sly < -16000) m |= 0x20000;
                    if ((m & 4) != 0 || slx < -16000) m |= 0x40000;
                    if ((m & 8) != 0 || slx > 16000) m |= 0x80000;
                }
                if (!found && WiimotePad.TryGetOverlay(out var wm0))          // Wiimote (croix, A, B) ou Nunchuk (stick, Z = A, C = B)
                {
                    found = true; m = wm0; ry = 0;
                    if (wiiLook) wiiDiagTb.Text = "Wiimote : " + WiimotePad.OvDiag + " · " + WiimotePad.OvCenter;
                    if ((m & 1) != 0) m |= 0x10000; if ((m & 2) != 0) m |= 0x20000; if ((m & 4) != 0) m |= 0x40000; if ((m & 8) != 0) m |= 0x80000;
                }
                if (!found) return;
                if (lastMask < 0) { lastMask = m; return; }                // touches déjà enfoncées à l'ouverture : ignorées
                int dirs = m & 0xF0000;
                bool step = false; long now = Environment.TickCount64;
                if (dirs == 0) nextStep = 0;
                else if (dirs != (lastMask & 0xF0000) || nextStep == 0) { step = true; nextStep = now + 260; }
                else if (now >= nextStep) { step = true; nextStep = now + 100; }
                if (inList)          // on parcourt la liste des trophées : ✚ choisir, Ⓐ guide, Ⓑ / ◀ retour au menu
                {
                    if (step) { if ((dirs & 0x10000) != 0 && aSel > 0) aSel--; else if ((dirs & 0x20000) != 0 && aSel < aRows.Count - 1) aSel++; HighlightA(); }
                    int pr2 = m & ~lastMask; lastMask = m;
                    if ((pr2 & 0x1000) != 0 && aRows.Count > 0) ShowGuide(aRows[aSel].It, aRows[aSel].Guide);          // Ⓐ : l'astuce s'affiche sous le succès, dans l'overlay
                    if ((pr2 & 0x4000) != 0 && aRows.Count > 0) { OpenGuideWeb(aRows[aSel].It); return; }          // Ⓧ : fenêtre de guide web (facultatif)
                    if ((pr2 & (0x2000 | 4)) != 0)          // Ⓑ / ◀ : referme d'abord l'astuce ouverte, sinon retour au menu
                    {
                        if (aRows.Count > 0 && aRows[aSel].Guide.Visibility == Visibility.Visible) aRows[aSel].Guide.Visibility = Visibility.Collapsed;
                        else { inList = false; HighlightA(); }
                    }
                    return;
                }
                if (inMusic)          // liste des musiques : ✚ choisir, Ⓐ lire, Ⓑ / ◀ retour
                {
                    if (step) { if ((dirs & 0x10000) != 0 && mSel > 0) mSel--; else if ((dirs & 0x20000) != 0 && mSel < mRows.Count - 1) mSel++; HighlightM(); }
                    int pr3 = m & ~lastMask; lastMask = m;
                    if ((pr3 & 0x1000) != 0 && mRows.Count > 0) { MusicPlay(mSel); ovToast?.Invoke("🎵 " + MusicNow); RefreshMusic(); HighlightM(); }
                    if ((pr3 & (0x2000 | 4)) != 0) { inMusic = false; HighlightM(); }
                    return;
                }
                if (step)
                {
                    if ((dirs & 0x10000) != 0) { int n = Near(tRow[sel] - 1, tCol[sel]); if (n >= 0) { sel = n; UpdateSel(); } }
                    else if ((dirs & 0x20000) != 0) { int n = Near(tRow[sel] + 1, tCol[sel]); if (n >= 0) { sel = n; UpdateSel(); } }
                    else if ((dirs & 0x40000) != 0) { if (sel > 0 && tRow[sel - 1] == tRow[sel]) { sel--; UpdateSel(); } }
                    else if ((dirs & 0x80000) != 0) { if (sel < rows.Count - 1 && tRow[sel + 1] == tRow[sel]) { sel++; UpdateSel(); } }
                }
                var cs2 = CurScroll();
                if (Math.Abs(ry) > 9000 && cs2 != null) cs2.ScrollToVerticalOffset(Math.Max(0, cs2.VerticalOffset - ry / 32768.0 * 40));
                int pressed = m & ~lastMask;
                lastMask = m;
                if ((pressed & 0x100) != 0 && cs2 != null) cs2.ScrollToVerticalOffset(Math.Max(0, cs2.VerticalOffset - 400));    // LB : page précédente
                if ((pressed & 0x200) != 0 && cs2 != null) cs2.ScrollToVerticalOffset(cs2.VerticalOffset + 400);                  // RB : page suivante
                if ((pressed & 0x1000) != 0) { Run(sel); return; }          // A
                if ((pressed & 0x2000) != 0) { w.Close(); return; }         // B
            }
            catch { }
        };
        padTimer.Start();

        w.Closed += (_, _) =>
        {
            timer.Stop(); padTestTimer.Stop(); topTimer.Stop(); visTimer.Stop(); padTimer.Stop(); toastTimer.Stop(); ovToast = null;
            if (forcedFg && gameHwnd != IntPtr.Zero) OvForeground(gameHwnd);          // le jeu reprend le focus
            OvUnpin(); Mouse.OverrideCursor = null;
            overlayWin = null; OvResumeEmu();          // le jeu reprend
            if (rmgHwnd != IntPtr.Zero) { try { ShowWindow(rmgHwnd, 9); OvForeground(rmgHwnd); } catch { } }          // RMG réduit pendant l'overlay : on le restaure
        };
        bool rmgClosing = false;
        w.Closing += (_, e) =>          // RMG : il est restauré pendant que l'overlay reste affiché, puis l'overlay se ferme (pas de bureau visible entre les deux)
        {
            if (rmgHwnd == IntPtr.Zero || rmgClosing) return;
            rmgClosing = true; e.Cancel = true;
            try { OvResumeEmu(); ShowWindow(rmgHwnd, 9); OvForeground(rmgHwnd); } catch { }
            var closeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            closeDelay.Tick += (_, _) => { closeDelay.Stop(); try { w.Close(); } catch { } };
            closeDelay.Start();
        };
        overlayWin = w;
        try { w.Opacity = opaqueWin ? 1 : 0; w.Show(); }
        catch (Exception exShow) { LogAdd("Overlay : affichage impossible : " + exShow.Message); try { w.Close(); } catch { } overlayWin = null; OvResumeEmu(); return; }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));          // apparition en fondu
        fade.Completed += (_, _) => { w.BeginAnimation(UIElement.OpacityProperty, null); w.Opacity = 1; };          // l'animation lâche l'opacité (la capture d'écran la modifie)
        if (!opaqueWin) w.BeginAnimation(UIElement.OpacityProperty, fade);          // fenêtre opaque (RMG) : affichée d'emblée, sans fondu (le bureau ne doit pas apparaître)
        Top();
        if (rmgHwnd != IntPtr.Zero)          // plein écran RMG : il reste devant l'overlay → on le réduit le temps de l'overlay (restauré à la fermeture)
        {
            try { ShowWindow(rmgHwnd, 6); LogAdd("Overlay : RMG réduit le temps de l'overlay"); var hw0 = new System.Windows.Interop.WindowInteropHelper(w).Handle; if (hw0 != IntPtr.Zero) OvForeground(hw0); } catch { }
        }
        if (wiiLook)          // jeu émulé : mis en pause une fois l'overlay affiché (un émulateur gelé avant l'affichage pouvait le garder caché)
        {
            var pauseDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            pauseDelay.Tick += (_, _) =>
            {
                pauseDelay.Stop();
                if (overlayWin != w) return;
                try
                {
                    var hhv = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    var tfv = PresentationSource.FromVisual(w)?.CompositionTarget?.TransformToDevice;
                    var cpv = new OvPt { X = (int)((w.Left + w.ActualWidth / 2) * (tfv?.M11 ?? 1)), Y = (int)((w.Top + w.ActualHeight / 2) * (tfv?.M22 ?? 1)) };
                    LogAdd("Overlay : fenêtre " + (w.IsVisible ? "visible" : "NON visible") + " · au premier plan au centre : " + (OvAncestor(OvFromPoint(cpv), 2) == hhv));
                }
                catch { }
                OvPauseEmu();
            };
            pauseDelay.Start();
        }
    }

    void OverlayCapture(Game g)
    {
        var w = overlayWin;
        if (w != null) w.Opacity = 0;                    // l'overlay lui-même n'apparaît pas sur la capture
        Task.Delay(350).ContinueWith(_ => Dispatcher.Invoke(() =>
        {
            try
            {
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                using var bmp = new System.Drawing.Bitmap(b.Width, b.Height);
                using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                var dir = Path.Combine(Paths.Data, "Captures"); Directory.CreateDirectory(dir);
                var name = string.Concat((g?.Name ?? "Sanctuary").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
                var file = Path.Combine(dir, name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                SetStatus("📸 Capture enregistrée : " + file); ovToast?.Invoke("📸 Capture enregistrée");
            }
            catch (Exception ex) { LogAdd("Capture : " + ex.Message); }
            finally { if (w != null) w.Opacity = 1; }
        }));
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
    [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
    readonly List<int> ovPaused = new();          // émulateurs mis en pause par l'overlay (Dolphin, Snes9x, RMG…)
    /// <summary>Met l'émulateur en pause pendant que l'overlay est ouvert (gèle le processus : image, son et logique).</summary>
    void OvPauseEmu()
    {
        try
        {
            foreach (var p in QuitTargets())
                try { if (!ovPaused.Contains(p.Id) && NtSuspendProcess(p.Handle) == 0) { ovPaused.Add(p.Id); logs.Add("Overlay : " + p.ProcessName + " en pause"); } } catch { }
        }
        catch { }
    }
    void OvResumeEmu()
    {
        foreach (var id in ovPaused.ToList())
            try { using var p = Process.GetProcessById(id); NtResumeProcess(p.Handle); } catch { }
        ovPaused.Clear();
        try { File.Delete(OvPausedFile); } catch { }
    }

    static string OvPausedFile => Path.Combine(Paths.Data, "ov_paused.txt");

    /// <summary>Met le jeu PC en pause pendant l'overlay : processus du jeu connu (exécutable), sinon fenêtre au premier plan. Les émulateurs, le bureau et les navigateurs ne sont jamais gelés.</summary>
    void OvPauseGame(Game g)
    {
        var targets = new List<Process>();
        try { var exe = g != null ? LiveExeOf(g) : ""; if (!string.IsNullOrEmpty(exe)) targets.AddRange(Process.GetProcessesByName(exe)); } catch { }
        if (targets.Count == 0)
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg != IntPtr.Zero) { GetWindowThreadProcessId(fg, out var fpid); if (fpid != (uint)Environment.ProcessId) targets.Add(Process.GetProcessById((int)fpid)); }
            }
            catch { }
        }
        var skip = new[] { "explorer", "chrome", "msedge", "firefox", "brave", "opera", "vlc", "applicationframehost", "shellexperiencehost", "searchhost", "startmenuexperiencehost", "textinputhost", "lockapp", "dwm", "csrss", "winlogon", "steam", "steamwebhelper", "epicgameslauncher", "galaxyclient", "ubisoftconnect", "eadesktop", "origin" };
        var lines = new List<string>();
        foreach (var p in targets)
        {
            try
            {
                var n = p.ProcessName.ToLowerInvariant();
                if (p.Id == Environment.ProcessId || skip.Contains(n) || IsEmuProc(n)) continue;
                if (ovPaused.Contains(p.Id)) continue;
                if (NtSuspendProcess(p.Handle) == 0) { ovPaused.Add(p.Id); lines.Add(p.Id + "|" + n); LogAdd("Overlay : " + n + " en pause"); }
            }
            catch (Exception ex) { LogAdd("Overlay : pause impossible (" + ex.Message + ") — jeu lancé en administrateur ?"); }
        }
        try { if (lines.Count > 0) File.WriteAllLines(OvPausedFile, lines); } catch { }          // si Sanctuary plante, le jeu est repris au prochain démarrage
    }

    /// <summary>Au démarrage : reprend un jeu resté gelé par un overlay interrompu (plantage de Sanctuary).</summary>
    void OvRecoverPaused()
    {
        try
        {
            if (!File.Exists(OvPausedFile)) return;
            foreach (var ln in File.ReadAllLines(OvPausedFile))
            {
                var parts = ln.Split('|');
                if (parts.Length != 2 || !int.TryParse(parts[0], out var id)) continue;
                try { using var p = Process.GetProcessById(id); if (p.ProcessName.ToLowerInvariant() == parts[1]) NtResumeProcess(p.Handle); } catch { }
            }
            File.Delete(OvPausedFile);
        }
        catch { }
    }

    /// <summary>Jeu émulé en cours (lancé depuis Sanctuary) : le suivi de session le connaît même quand aucun exécutable n'est repérable.</summary>
    Game EmuPlayingGame()
    {
        int[] ids; lock (playTracking) ids = playTracking.ToArray();
        foreach (var id in ids)
        {
            Game found = null;
            lock (lib.Lock) lib.Games.TryGetValue(id.ToString(), out found);
            found ??= EmuDetectedGames().FirstOrDefault(x => x.Id == id);
            if (found != null) return found;
        }
        try          // titre de la fenêtre de l'émulateur (Dolphin : « … | Donkey Kong Country Returns (SF8E01) ») : fonctionne aussi pour un jeu lancé hors de Sanctuary
        {
            var titles = QuitTargets().Select(q => { try { return NormName(q.MainWindowTitle ?? ""); } catch { return ""; } }).Where(t => t.Length > 0).ToList();
            if (titles.Count > 0)
            {
                var best = EmuDetectedGames().Where(x => NormName(x.Name).Length >= 4 && titles.Any(t => t.Contains(NormName(x.Name)))).OrderByDescending(x => NormName(x.Name).Length).FirstOrDefault();
                if (best != null) return best;
            }
        }
        catch { }
        if (lastEmuGame != null && QuitTargets().Length > 0) return lastEmuGame;          // l'émulateur tourne : c'est le dernier jeu lancé depuis Sanctuary
        return null;
    }

    void OverlayQuitGame(Game g)
    {
        OvResumeEmu();          // un processus gelé ne se ferme pas proprement
        var procs = new List<Process>();
        var exe = LiveExeOf(g);
        if (!string.IsNullOrEmpty(exe)) { try { procs.AddRange(Process.GetProcessesByName(exe)); } catch { } }
        else if (g.SteamLaunchId > 0)
        {
            // jeu Steam sans exécutable connu : processus dans steamapps\common avec une fenêtre
            foreach (var p in Process.GetProcesses())
                try { if (p.MainWindowHandle != IntPtr.Zero && (p.MainModule?.FileName ?? "").IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0) procs.Add(p); } catch { }
        }
        if (procs.Count == 0) { try { procs.AddRange(QuitTargets()); } catch { } }          // jeu émulé (Dolphin, Snes9x, RMG…) : on ferme l'émulateur
        if (procs.Count == 0) { SetStatus("Overlay : processus du jeu introuvable."); return; }
        foreach (var p in procs)
            try { if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill(); } catch { }
        overlayWin?.Close();
        var bpDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };          // jeu quitté : retour à l'interface d'où il a été lancé (Big Picture, fenêtre principale ou fiche du jeu)
        bpDelay.Tick += (_, _) => { bpDelay.Stop(); ReturnToLaunchUi(); };
        bpDelay.Start();
    }

    /// <summary>Boutons actuellement pressés sur la première manette Xbox (réelle ou virtuelle), avec leurs noms Xbox.</summary>
    string PadPressedNow()
    {
        try
        {
            XPadState xs = default; bool ok = false; string src = "Xbox";
            for (uint u = 0; u < 4 && !ok; u++) ok = XInputState(u, out xs) == 0;
            if (!ok && ShieldBridge.TryGetState(out var sb, out var slt, out var srt, out var slx, out var sly, out var srx, out var sry)) { xs = default; xs.Buttons = sb; xs.LT = slt; xs.RT = srt; xs.LX = slx; xs.LY = sly; xs.RX = srx; xs.RY = sry; ok = true; src = "SHIELD direct"; }
            if (!ok) return "(aucune manette lue)";
            return PadMaskName(PadMaskOf(xs)).Replace("aucune", "(rien)") + "   [" + src + "]   stick G " + xs.LX + "," + xs.LY + "   stick D " + xs.RX + "," + xs.RY + "   option souris Windows : " + (cfg.PadWindows ? "oui" : "non");
        }
        catch { }
        return "(aucune manette lue)";
    }

    /// <summary>Télécharge (GitHub) et lance l'installeur d'un pilote Nefarius ; Windows demande l'autorisation administrateur.</summary>
    async Task InstallDriverAsync(string repo, string label, TextBlock status)
    {
        try
        {
            status.Text = "Téléchargement de " + label + "…";
            using var http = Ds4Http();
            var url = await GitHubAssetAsync(http, repo, n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (url == null) { status.Text = "⚠ " + label + " : téléchargement impossible (pas de connexion ?)."; return; }
            var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sanctuary_" + label.ToLowerInvariant() + ".exe");
            await System.IO.File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
            status.Text = "Installation de " + label + " : accepte la demande Windows (administrateur)… un redémarrage du PC peut être demandé.";
            using var p = Process.Start(new ProcessStartInfo(tmp) { UseShellExecute = true, Verb = "runas" });
            if (p != null) await Task.Run(() => p.WaitForExit(240000));
        }
        catch (System.ComponentModel.Win32Exception) { status.Text = "⚠ Autorisation administrateur refusée."; }
        catch (Exception ex) { status.Text = "⚠ " + label + " : " + ex.Message; }
    }

    /// <summary>Isolation de la manette (HidHide + ViGEmBus) : pendant l'overlay le jeu ne reçoit que du neutre, la manette sert à naviguer dans l'overlay.</summary>
    async Task StartPadIsolationAsync(TextBlock status = null)
    {
        var r = await PadIsolation.EnableAsync(() => overlayWin != null);
        try { LogAdd("Isolation manette : " + r.Message); } catch { }
        if (!r.Ok) { cfg.PadIsolation = false; cfg.Save(); }
        if (status != null) status.Text = (r.Ok ? "✔ " : "⚠ ") + r.Message;
    }

    /// <summary>Paramètres > Overlay : pause du jeu pendant l'overlay, pilote ViGEmBus (SHIELD) et diagnostic SHIELD.</summary>
    void BuildOverlayPage()
    {
        var p = OverlayPanel; p.Children.Clear();
        var hint = TryFindResource("Hint") as Style; var muted = TryFindResource("MutedBrush") as Brush;
        var pauseChk = new CheckBox { Content = "Mettre le jeu en pause pendant l'overlay", IsChecked = cfg.OverlayPause, Margin = new Thickness(0, 0, 0, 4) };
        pauseChk.Click += (_, _) => { cfg.OverlayPause = pauseChk.IsChecked == true; cfg.Save(); };
        p.Children.Add(pauseChk);
        p.Children.Add(new TextBlock { Style = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), Text = "Le jeu PC est gelé tant que l'overlay est ouvert : tu navigues à la manette sans qu'elle fasse bouger ton personnage, et il reprend à la fermeture. Évite-le en ligne : un jeu gelé trop longtemps peut te déconnecter. Les émulateurs ne sont jamais gelés." });
        var isoChk = new CheckBox { Content = "Isoler la manette du jeu pendant l'overlay (HidHide + ViGEmBus)", IsChecked = cfg.PadIsolation, Margin = new Thickness(0, 0, 0, 4) };
        var isoStat = new TextBlock { Foreground = muted, Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap, Text = PadIsolation.Active ? "✔ Isolation active." : (PadIsolation.Missing() ?? "") };
        isoChk.Click += async (_, _) =>
        {
            isoChk.IsEnabled = false;
            if (isoChk.IsChecked == true) { cfg.PadIsolation = true; cfg.Save(); isoStat.Text = "Activation… (Windows peut demander l'autorisation administrateur)"; await StartPadIsolationAsync(isoStat); isoChk.IsChecked = cfg.PadIsolation; }
            else { cfg.PadIsolation = false; cfg.Save(); var r = await PadIsolation.DisableAsync(); isoStat.Text = (r.Ok ? "✔ " : "⚠ ") + r.Message; }
            isoChk.IsEnabled = true;
        };
        var showBtn = new Button { Content = "👁  Réafficher la manette", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4), ToolTip = "Si la manette est restée cachée aux jeux (HidHide) : la rend de nouveau visible" };
        showBtn.Click += async (_, _) => { showBtn.IsEnabled = false; cfg.PadIsolation = false; cfg.Save(); isoChk.IsChecked = false; var r = await PadIsolation.DisableAsync(); isoStat.Text = (r.Ok ? "✔ " : "⚠ ") + r.Message; showBtn.IsEnabled = true; };
        var hhBtn = new Button { Content = "⬇  HidHide", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
        hhBtn.Click += async (_, _) => { hhBtn.IsEnabled = false; await InstallDriverAsync("nefarius/HidHide", "HidHide", isoStat); hhBtn.IsEnabled = true; isoStat.Text = "HidHide : " + (PadIsolation.HidHideCli != null ? "installé ✔ (redémarre le PC si besoin)." : "non installé."); };
        p.Children.Add(isoChk);
        p.Children.Add(new TextBlock { Style = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Text = "La vraie manette est cachée aux jeux et transmise par une manette Xbox virtuelle : overlay ouvert, le jeu ne reçoit rien. Nécessite ViGEmBus et HidHide ; l'autorisation administrateur est demandée une seule fois. Si Sanctuary est fermé, la manette reste cachée aux jeux : relance Sanctuary ou utilise « Réafficher la manette »." });
        p.Children.Add(hhBtn); p.Children.Add(showBtn); p.Children.Add(isoStat);
        var status = new TextBlock { Foreground = muted, Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
        status.Text = "ViGEmBus (nécessaire pour la manette NVIDIA SHIELD) : " + (ShieldBridge.BusInstalled() ? "installé." : "non installé.");
        var b1 = new Button { Content = "⬇  ViGEmBus", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left }; b1.Click += async (_, _) => { b1.IsEnabled = false; await InstallDriverAsync("nefarius/ViGEmBus", "ViGEmBus", status); b1.IsEnabled = true; status.Text = "ViGEmBus : " + (ShieldBridge.BusInstalled() ? "installé ✔ (redémarre le PC si besoin)." : "non installé."); };
        p.Children.Add(b1); p.Children.Add(status);
        // diagnostic manette NVIDIA SHIELD
        var sh = new TextBlock { Foreground = muted, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
        void ShRefresh()
        {
            int sid = ShieldBridge.FindShield();
            bool hid0955 = HidDevicesText().Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
            sh.Text = "Manette NVIDIA SHIELD\n"
                + "  ViGEmBus : " + (ShieldBridge.BusInstalled() ? "installé" : "NON installé (bouton ViGEmBus ci-dessus, puis redémarre le PC)") + "\n"
                + "  Vue par Windows (HID) : " + (hid0955 ? "oui" : "non") + "\n"
                + "  Vue comme joystick : " + (sid >= 0 ? "oui (n°" + sid + ")" : "non") + "\n"
                + "  Lecture directe HID : " + (ShieldBridge.HidPath != null ? "ouverte" : "non") + "\n"
                + "  Bouton NVIDIA (appareil secondaire) : " + ShieldBridge.RawLast + "\n"
                + "  Manette Xbox virtuelle : " + (ShieldBridge.Active ? "active ✔" : "inactive") + "\n"
                + "  Boutons pressés (vus comme Xbox) : " + PadPressedNow();
        }
        ShRefresh();
        var shTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        shTimer.Tick += (_, _) => { if (!sh.IsVisible) { shTimer.Stop(); return; } ShRefresh(); };
        shTimer.Start();
        p.Children.Add(sh);
        var calRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var calBtn = new Button { Content = "🎯  Calibrer les boutons de la SHIELD", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var calReset = new Button { Content = "↺  Par défaut", Padding = new Thickness(12, 6, 12, 6) };
        var calInfo = new TextBlock { Foreground = muted, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        calReset.Click += (_, _) => { ShieldBridge.ResetMap(); calInfo.Text = "Boutons remis par défaut."; };
        calBtn.Click += (_, _) =>
        {
            if (!ShieldBridge.Active) { calInfo.Text = "⚠ La manette Xbox virtuelle n'est pas active : allume la SHIELD et attends quelques secondes."; return; }
            string[] names = { "A", "B", "X", "Y", "LB (épaule gauche)", "RB (épaule droite)", "Vue (Back)", "Menu (Start)", "L3 (clic du stick gauche)", "R3 (clic du stick droit)" };
            var map = new int[10]; int step = 0; int seq = ShieldBridge.PressSeq; long since = Environment.TickCount64;
            calBtn.IsEnabled = false; calInfo.Text = "Appuie sur : " + names[0];
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            t.Tick += (_, _) =>
            {
                if (ShieldBridge.PressSeq == seq) { if (Environment.TickCount64 - since > 20000) { t.Stop(); calBtn.IsEnabled = true; calInfo.Text = "Calibration annulée (aucun bouton pendant 20 s)."; } return; }
                seq = ShieldBridge.PressSeq; since = Environment.TickCount64;
                int u = ShieldBridge.LastPressed;
                if (map.Take(step).Contains(u)) return;      // déjà attribué
                map[step++] = u;
                if (step < 10) { calInfo.Text = "✔ Pris. Appuie sur : " + names[step]; return; }
                t.Stop(); ShieldBridge.Map = map; ShieldBridge.SaveMap(); calBtn.IsEnabled = true; calInfo.Text = "✔ Calibration enregistrée.";
            };
            t.Start();
        };
        var gBtn = new Button { Content = "🎯  Définir le bouton NVIDIA (overlay)", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        gBtn.Click += (_, _) =>
        {
            if (!ShieldBridge.Active) { calInfo.Text = "⚠ La manette Xbox virtuelle n'est pas active : allume la SHIELD et attends quelques secondes."; return; }
            int seq2 = ShieldBridge.PressSeq; long since2 = Environment.TickCount64;
            gBtn.IsEnabled = false; calInfo.Text = "Appuie sur le bouton NVIDIA du centre de la manette (15 s)…";
            var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            t2.Tick += (_, _) =>
            {
                if (ShieldBridge.PressSeq == seq2) { if (Environment.TickCount64 - since2 > 15000) { t2.Stop(); gBtn.IsEnabled = true; calInfo.Text = "Rien reçu : Sanctuary ne voit pas ce bouton (voir la ligne « Bouton NVIDIA » plus haut)."; } return; }
                t2.Stop(); gBtn.IsEnabled = true; ShieldBridge.SaveGuide(ShieldBridge.LastPressed);
                calInfo.Text = "✔ Bouton NVIDIA enregistré (n°" + ShieldBridge.LastPressed + ") : il ouvre l'overlay pendant un jeu.";
            };
            t2.Start();
        };
        calRow.Children.Add(calBtn); calRow.Children.Add(calReset); calRow.Children.Add(gBtn);
        p.Children.Add(calRow); p.Children.Add(calInfo);
        p.Children.Add(new TextBlock { Style = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Text = "Si Sanctuary se ferme anormalement, la manette reste cachée aux jeux : utilise « Réafficher la manette »." });
    }
}
