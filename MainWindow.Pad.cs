using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Ouvre / ferme le Big Picture : bouton en haut à droite, bouton Partage de la manette Xbox, ou Vue + Menu en même temps.</summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct JoyInfoEx { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, POV, Reserved1, Reserved2; }
    [DllImport("winmm.dll")] static extern uint joyGetPosEx(uint id, ref JoyInfoEx info);
    [StructLayout(LayoutKind.Sequential)]
    struct XPadState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XInputState14(uint user, out XPadState state);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint XInputState910(uint user, out XPadState state);
    // XInputGetStateEx (ordinal 100) : même structure, mais renvoie aussi le bouton Xbox (Guide = 0x0400)
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint XInputStateEx14(uint user, out XPadState state);
    bool exBroken, padLogged;
    bool PadGuide(uint u)
    {
        if (exBroken) return false;
        try { return XInputStateEx14(u, out var gs) == 0 && (gs.Buttons & 0x0400) != 0; }
        catch { exBroken = true; return false; }
    }
    bool padOld;
    uint XInputState(uint user, out XPadState st)
    {
        try { return padOld ? XInputState910(user, out st) : XInputState14(user, out st); }
        catch (DllNotFoundException) { if (padOld) throw; padOld = true; return XInputState910(user, out st); }
    }

    readonly DispatcherTimer shareTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    uint lastShareMask; bool comboDown;
    BigPictureWindow bigWin;

    void InitSharePad()
    {
        shareTimer.Tick += (_, _) => PollShare();
        shareTimer.Start();
        WiimotePad.QuitCombo += () => Dispatcher.BeginInvoke(new Action(WiimoteQuitGame));
        WiimotePad.OverlayBtn = "1+2";          // 1 + 2 maintenus une demi-seconde pendant un jeu Wii / GameCube : succès du jeu en cours
        WiimotePad.OverlayDown += () => Dispatcher.BeginInvoke(new Action(RetroAchToggle));
        WiimotePad.HomeDown += () => Dispatcher.BeginInvoke(new Action(() => { if (DolphinRunning()) { logs.Add("Wiimote : Accueil ignoré (un émulateur tourne)"); return; } long hnow = Environment.TickCount64; if (hnow - wiiHomeLast < 1000 || hnow - bpClosedAt < 1000) { logs.Add("Wiimote : Accueil ignoré (anti-rebond)"); return; } wiiHomeLast = hnow; if (StartCard.Busy) { logs.Add("Wiimote : Accueil ignoré (ouverture du Big Picture en cours)"); return; } if (bigWin != null && !bigWin.IsActive) { logs.Add("Wiimote : Accueil → retour au Big Picture"); try { bigWin.Show(); if (bigWin.WindowState == WindowState.Minimized) bigWin.WindowState = WindowState.Normal; bigWin.Activate(); SteamDialogPad.ForceForeground(new System.Windows.Interop.WindowInteropHelper(bigWin).Handle); } catch { } return; } logs.Add("Wiimote : Accueil → Big Picture"); ToggleBigPicture(); }));      // bouton Accueil de la Wiimote : ouvre / ferme le Big Picture
        try { PadWinCheck.IsChecked = cfg.PadWindows; } catch { }
        ShieldBridge.StartRaw();
        _ = MusicDir;          // crée le dossier « Musique »                              // bouton NVIDIA (appareil HID secondaire de la SHIELD)
        InitPadMouse();
    }


    void NoMusic_Click(object sender, RoutedEventArgs e)
    {
        cfg.BigMusic = ""; cfg.Save(); RefreshMusicSettings();
    }

    void BigPicture_Click(object sender, RoutedEventArgs e) => ToggleBigPicture();

    internal void ToggleBigPicture()
    {
        if (StartCard.Busy) return;
        if (bigWin != null) { bigWin.Close(); return; }
        StopMusicPreview();
        StartCard.Run("B I G   P I C T U R E", OpenBigPicture, PrepareBigPicture);
    }

    void PrepareBigPicture()      // construite pendant que le cadre est affiché
    {
        if (bigWin != null) return;
        try { bigWin = new BigPictureWindow(this); bigWin.Closed += (_, _) => { bigWin = null; bpClosedAt = Environment.TickCount64; }; }
        catch (Exception ex) { bigWin = null; logs.Add("Big Picture : " + ex); }
    }

    void OpenBigPicture()
    {
        try
        {
            if (bigWin == null) PrepareBigPicture();
            if (bigWin == null) throw new InvalidOperationException("fenêtre non créée (voir le Journal)");
            bigWin.Show();
            bigWin.Activate();
            try { if (IsVisible && WindowState != WindowState.Minimized) WindowState = WindowState.Minimized; } catch { }          // Sanctuary bureau est réduit pendant le Big Picture
        }
        catch (Exception ex)
        {
            bigWin = null;
            logs.Add("Big Picture : " + ex);
            MessageBox.Show(this, "Le Big Picture n'a pas pu s'ouvrir :\n\n" + ex.Message + (ex.InnerException != null ? "\n" + ex.InnerException.Message : ""), "Big Picture", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    bool shieldWas, shieldLogged;
    /// <summary>Manette NVIDIA SHIELD (vue comme un joystick, pas comme une Xbox) : Vue + Menu ensemble ouvre le Big Picture.</summary>
    long shieldTry; string shieldLastMsg;
    long eightTry; bool eightLogged;
    void PollShieldOpen()
    {
        if (!eightLogged && Environment.TickCount64 - eightTry > 10000) { eightTry = Environment.TickCount64; var h8 = RawPad.HintNonXInput(); if (h8 != null) { eightLogged = true; logs.Add(h8); } }          // 8BitDo / Switch en mode D-input : une seule ligne d'aide dans le Journal
        // manette SHIELD → manette Xbox virtuelle (ViGEmBus), vérifié toutes les 3 s
        long now = Environment.TickCount64;
        if (!ShieldBridge.Active && now - shieldTry > 1500)
        {
            shieldTry = now;
            var (ok, msg) = ShieldBridge.Start();
            if (msg.Length > 0 && msg != shieldLastMsg) { logs.Add(msg); shieldLastMsg = msg; }      // chaque message n'est écrit qu'une fois dans le Journal
        }
        if (ShieldBridge.Active)
        {
            // lecture directe de la SHIELD (marche même si la manette Xbox virtuelle n'est pas utilisable) : Vue + Menu, Vue + B ou bouton NVIDIA hors jeu
            bool hd = false;
            try { if (ShieldBridge.TryGetState(out var sb, out _, out _, out _, out _, out _, out _) && ((sb & 0x30) == 0x30 || (sb & 0x2020) == 0x2020)) hd = true; } catch { }
            if (!hd && ShieldBridge.GuideDown && !GameRunningNow) hd = true;
            if (hd && !shieldWas && bigWin == null && !GameRunningNow) { logs.Add("Manette SHIELD : Vue + Menu → Big Picture"); ToggleBigPicture(); }
            shieldWas = hd; return;
        }
        bool held = false;
        try
        {
            for (uint id = 0; id < 8 && !held; id++)
            {
                var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                if (joyGetDevCapsW((UIntPtr)id, out var c, (uint)Marshal.SizeOf<JoyCapsW>()) != 0) continue;
                string nm = (c.Name ?? "").ToUpperInvariant();
                if (c.Mid != 0x0955 && !nm.Contains("NVIDIA") && !nm.Contains("SHIELD")) continue;      // 0x0955 = NVIDIA
                if (!shieldLogged) { shieldLogged = true; logs.Add($"Manette SHIELD vue par Windows : {c.Name} ({c.Mid:X4}:{c.Pid:X4}), joystick #{id}"); }
                uint bt = ji.Buttons;
                if ((bt & 0xC0) == 0xC0 || (bt & 0x42) == 0x42) held = true;      // Vue + Menu, ou Vue + B (comme la manette Xbox)
            }
        }
        catch { }
        if (!held)
        {
            try { if (RawPad.TryGet(out var rbt, out _, out _, out _, out _, out _, out _) && ((rbt & 0x30) == 0x30 || (rbt & 0x2020) == 0x2020)) held = true; }      // Vue + Menu ou Vue + B
            catch { }
        }
        if (held && !shieldWas && bigWin == null && !GameRunningNow) { logs.Add("Manette SHIELD : Vue + Menu → Big Picture"); ToggleBigPicture(); }
        shieldWas = held;
    }

    long wiiHomeLast, bpClosedAt;          // anti-rebond : Accueil ne rouvre pas le Big Picture dans les 2 s qui suivent sa fermeture
    int shareIdle, stickHold; bool wiiHomeWas, wiiConnLogged; string wiiDiagLogged;
    long rpcsChk; bool rpcsRun;
    /// <summary>RPCS3 tourne-t-il ? (vérifié au plus une fois par seconde)</summary>
    bool Rpcs3Running()
    {
        long now = Environment.TickCount64;
        if (now - rpcsChk > 1000) { rpcsChk = now; try { var ps = System.Diagnostics.Process.GetProcessesByName("rpcs3"); rpcsRun = ps.Length > 0; foreach (var x in ps) x.Dispose(); } catch { rpcsRun = false; } }
        return rpcsRun;
    }
    /// <summary>Combinaison active : celle de RPCS3 (différente de l'overlay de RPCS3) pendant qu'un jeu RPCS3 tourne.</summary>
    int ActivePadMask() => Rpcs3Running() ? (cfg.Ps3PadMask != 0 ? cfg.Ps3PadMask : 0x380) : cfg.PadMask;   // défaut : LB + RB + R3

    bool retroOverlay; long achComboSince;
    /// <summary>Succès du jeu Dolphin en cours : ouvre l'overlay (Dolphin est mis en pause) ou le referme. Wiimote : 1 + 2 maintenus ; manette Xbox : LB + RB + Y maintenus.</summary>
    void RetroAchToggle()
    {
        try
        {
            if (overlayWin != null) { overlayWin.Close(); return; }
            if (!DolphinRunning()) return;
            try { WiimotePad.OverlayCalibrate(); } catch { }
            logs.Add("Succès Wii : ouverture de l'overlay · " + WiimotePad.OvDiag + " · " + WiimotePad.OvCenter);
            retroOverlay = true; try { ShowOverlay(); } finally { retroOverlay = false; }
        }
        catch { }
    }
    void PollAchCombo()
    {
        if (overlayWin != null || !DolphinRunning()) { achComboSince = 0; return; }
        bool held = false;
        try { for (uint u = 0; u < 4 && !held; u++) if (XInputState(u, out var xs) == 0 && (xs.Buttons & 0x8300) == 0x8300 && (xs.Buttons & 0x30) == 0) held = true; } catch { }          // LB + RB + Y (sans Start ni Back : la combinaison pour quitter)
        if (!held) { achComboSince = 0; return; }
        long now = Environment.TickCount64;
        if (achComboSince == 0) { achComboSince = now; return; }
        if (now - achComboSince >= 500) { achComboSince = 0; RetroAchToggle(); }
    }
    /// <summary>+ et − maintenus 1,5 s sur la Wiimote pendant un jeu Wii : ferme Dolphin tout de suite, sans la question « arrêter l'émulation ? ».</summary>
    void WiimoteQuitGame() => QuitDolphin("Wiimote : + et − maintenus");

    long dolphinChk, quitSince; bool dolphinRun;
    static readonly string[] QuitProcs = { "Dolphin", "Cemu", "snes9x", "snes9x-x64", "RMG", "retroarch", "bsnes", "Mesen" };      // émulateurs fermés par le combo manette (Dolphin, Snes9x, RMG…)
    static System.Diagnostics.Process[] QuitTargets() => QuitProcs.SelectMany(n => System.Diagnostics.Process.GetProcessesByName(n)).ToArray();
    /// <summary>Dolphin tourne-t-il ? (vérifié au plus une fois par seconde)</summary>
    bool DolphinRunning()
    {
        long now = Environment.TickCount64;
        if (now - dolphinChk > 1000) { dolphinChk = now; try { var ps = QuitTargets(); dolphinRun = ps.Any(q => { try { return q.MainWindowHandle != IntPtr.Zero; } catch { return false; } }); foreach (var x in ps) x.Dispose(); } catch { dolphinRun = false; } }          // un processus resté en arrière-plan, sans fenêtre, ne compte pas
        return dolphinRun;
    }

    /// <summary>Manette (Xbox, DualShock via DS4Windows…) pendant un jeu Dolphin : Menu (Start) + Back maintenus 1,5 s ferment Dolphin, sans question.</summary>
    void PollQuitCombo()
    {
        if (!DolphinRunning()) { quitSince = 0; return; }
        bool held = false;
        try { for (uint u = 0; u < 4 && !held; u++) if (XInputState(u, out var xs) == 0 && (xs.Buttons & 0x30) == 0x30) held = true; } catch { }
        if (!held) { quitSince = 0; return; }
        long now = Environment.TickCount64;
        if (quitSince == 0) { quitSince = now; return; }
        if (now - quitSince >= 1500) { quitSince = 0; QuitDolphin("Manette : Menu + Back maintenus"); }
    }

    void QuitDolphin(string by)
    {
        var procs = QuitTargets();
        if (procs.Length == 0) return;
        dolphinChk = 0; dolphinRun = false;
        logs.Add(by + " → fermeture de l'émulateur");
        System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var p in procs)
                try { p.Kill(true); } catch { }
        });
    }

    void PollShare()
    {
        { var wd = WiimotePad.Diag; if (!string.IsNullOrEmpty(wd) && wd != wiiDiagLogged) { wiiDiagLogged = wd; logs.Add(wd); } }
        bool wiiNow = WiimotePad.Connected;
        if (wiiNow != wiiConnLogged) { wiiConnLogged = wiiNow; logs.Add(wiiNow ? "Wiimote : détectée (bouton Accueil = Big Picture)" : "Wiimote : déconnectée"); }
        if (WiimotePad.TryGet(out _, out var wiiHome)) { wiiHomeWas = wiiHome; } else wiiHomeWas = false;      // bouton Accueil de la Wiimote : ouvre / ferme le Big Picture
        // (ouverture du Big Picture par boutons enregistrés par manette : retirée)                  // boutons enregistrés par manette (Paramètres) ; coupés pendant RPCS3 (conflit avec son overlay)
        PollShieldOpen();
        PollQuitCombo(); PollAchCombo();                                     // quitter un jeu Dolphin / SNES / N64 à la manette
        PollDisplayCombo();                                  // Menu + stick droit : changer d'écran
        PollOverlayGuide();                                  // bouton Xbox central pendant un jeu : overlay Sanctuary
        if (cfg.PadCombo == 2) return;                      // combinaison désactivée : Controller Companion ou le raccourci Ctrl + Alt + B s'en chargent
        if (shareIdle > 0) { shareIdle--; return; }        // aucune manette : on ne sonde qu'environ une fois par seconde
        bool combo = false, anyPad = false, bothSticks = false;
        try
        {
            for (uint u = 0; u < 4 && !combo; u++)
            {
                uint r;
                try { r = XInputState(u, out var xs); if (r == 0) { anyPad = true; if (!padLogged) { padLogged = true; logs.Add("Manette Xbox détectée (emplacement " + u + ")"); } if (cfg.PadCombo == 3) { if ((xs.Buttons & 0xC0) == 0xC0) bothSticks = true; } else if (cfg.PadCombo == 4) { if ((xs.Buttons & 0x2020) == 0x2020) bothSticks = true; } else if (cfg.PadCombo == 5) { { int pm = ActivePadMask(); if (pm != 0 && (PadMaskOf(xs) & pm) == pm) bothSticks = true; } } else if (cfg.PadCombo == 1 ? ((xs.Buttons & 0x10) != 0 && (xs.Buttons & 0x300) == 0x300) : (xs.Buttons & 0x30) == 0x30) combo = true; } }
                catch { continue; }
                if (!combo && cfg.PadCombo == 0 && PadGuide(u)) combo = true;                      // bouton Xbox central
            }
        }
        catch { }
        if (cfg.PadCombo >= 3) { stickHold = bothSticks ? stickHold + 1 : 0; combo = stickHold >= 1; }        // L3 + R3 (3) ou Vue + B (4) maintenus environ 1 s
        if (cfg.PadCombo >= 4 && bigWin != null) combo = false;        // Vue + B : sert seulement à ouvrir (B ferme déjà le Big Picture)
        if (combo && !comboDown)
        {
            if (!ovGuideEaten) { logs.Add("Manette : Vue + Menu / bouton Xbox → Big Picture"); ToggleBigPicture(); }
        }
        comboDown = combo;

        try
        {
            uint extra = 0;
            if (cfg.PadCombo == 0)
            for (uint id = 0; id < 4; id++)
            {
                var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                anyPad = true;
                extra |= ji.Buttons & 0xFFFF0000;           // bouton Partage = bouton 17
            }
            uint pressed = extra & ~lastShareMask;
            lastShareMask = extra;
            if (pressed != 0) { logs.Add($"Manette : bouton supplémentaire 0x{pressed:X} → Big Picture"); ToggleBigPicture(); }
        }
        catch { }
        if (!anyPad) shareIdle = 7;
    }
}
