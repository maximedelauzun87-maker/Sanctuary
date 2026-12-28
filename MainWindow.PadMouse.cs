using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Pilote tout Sanctuary à la manette : stick gauche = pointeur de la souris, A = clic, X = clic droit, stick droit = molette.</summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PtI { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PtI p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);

    const uint MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_RIGHTDOWN = 0x8, MOUSEEVENTF_RIGHTUP = 0x10, MOUSEEVENTF_WHEEL = 0x800;

    readonly DispatcherTimer padMouseTimer = new() { Interval = TimeSpan.FromMilliseconds(6) };      // ~160 Hz : mouvement fluide
    double padFx, padFy; ushort padMouseBtns; double padWheel; double wiiPx = -1, wiiPy;
    readonly Stopwatch padClock = Stopwatch.StartNew();
    double padLastMs; int padIdle;

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    double padSx, padSy; long padAllowChk; bool padAllowVal;
    bool PadMouseAllowedCached()
    {
        long t = Environment.TickCount64;
        if (t - padAllowChk > 60) { padAllowChk = t; padAllowVal = PadMouseAllowed(); }
        return padAllowVal;
    }

    int padRate = 6;
    /// <summary>Cadence du curseur manette : 6 ms quand une manette est utilisée, 100 ms quand Sanctuary n'est pas au premier plan, 1 s sans manette (le processeur se repose).</summary>
    void SetPadRate(int ms)
    {
        if (padRate == ms) return;
        if (ms <= 8) padLastMs = padClock.Elapsed.TotalMilliseconds;
        padRate = ms; padMouseTimer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    void InitPadMouse()
    {
        try { timeBeginPeriod(1); } catch { }      // horloge Windows à 1 ms : le timer est enfin régulier
        MakeWindowsResizable();
        padMouseTimer.Tick += (_, _) => PadMouseStep();
        padMouseTimer.Start();
    }

    /// <summary>Le Big Picture et sa fiche ont leur propre navigation à la manette ; la souris manette sert pour le reste de Sanctuary.</summary>
    /// <summary>Remet en route le curseur manette (arrêté quand la fenêtre principale est cachée) : fenêtres ouvertes depuis le Big Picture.</summary>
    internal void EnsurePadMouse() { try { padMouseTimer.Start(); } catch { } }

    /// <summary>Un jeu tourne (lancé depuis Sanctuary / le Big Picture) : le Big Picture ne doit plus réagir à la souris ni au curseur manette derrière lui.</summary>
    internal bool GameRunningNow => livePlaying.Count > 0 || AnyEmulatorRunning();

    long emuChk; volatile bool emuRun; string emuSeen = ""; volatile bool emuScanning;
    /// <summary>Un émulateur (RPCS3, DuckStation, PCSX2, PPSSPP, Snes9x, Dolphin…) tourne-t-il ? Réponse immédiate (dernière lecture) ; la liste des processus est relue en arrière-plan au plus une fois par seconde, jamais sur l'interface.</summary>
    internal bool AnyEmulatorRunning()
    {
        long now = Environment.TickCount64;
        if (now - emuChk > 1000 && !emuScanning)
        {
            emuChk = now; emuScanning = true;
            Task.Run(() =>
            {
                bool found = false; string seen = "";
                try
                {
                    foreach (var p in Process.GetProcesses())
                    {
                        try { var n = p.ProcessName.ToLowerInvariant(); if ((n.StartsWith("rpcs3") || n.StartsWith("duckstation") || n.StartsWith("pcsx2") || n.StartsWith("ppsspp") || n.StartsWith("snes9x") || n.StartsWith("rmg") || n.StartsWith("retroarch") || n.StartsWith("xenia") || n.StartsWith("bsnes") || n.StartsWith("mesen") || n.StartsWith("dolphin")) && p.MainWindowHandle != IntPtr.Zero) { found = true; seen = n; } } catch { }          // un processus sans fenêtre (resté en arrière-plan) ne compte pas
                        finally { p.Dispose(); }
                        if (found) break;
                    }
                }
                catch { }
                string prev = emuSeen;
                emuRun = found; emuSeen = found ? seen : "";
                if (found && prev != seen) { try { Dispatcher.BeginInvoke(new Action(() => LogAdd("Émulateur détecté : " + seen + " (la manette lui est confiée, le Big Picture ne bouge plus)"))); } catch { } }
                emuScanning = false;
            });
        }
        return emuRun;
    }

    DateTime padExternalUntil = DateTime.MinValue;
    /// <summary>Installation lancée depuis le Big Picture : la fenêtre de la plateforme (Steam, Xbox…) s'ouvre ; le curseur manette (stick gauche, A = clic) y fonctionne pendant quelques minutes.</summary>
    internal void EnableExternalPad(int seconds = 180) { padExternalUntil = DateTime.Now.AddSeconds(seconds); EnsurePadMouse(); }

    void PadWinCheck_Click(object sender, RoutedEventArgs e) { cfg.PadWindows = PadWinCheck.IsChecked == true; cfg.Save(); EnsurePadMouse(); }

    long fsChk; bool fsOther;
    /// <summary>Un autre programme (un jeu) occupe tout l'écran au premier plan : la manette lui appartient. Le bureau (explorer) ne compte pas.</summary>
    bool OtherFullscreenForeground()
    {
        long now = Environment.TickCount64;
        if (now - fsChk < 500) return fsOther;
        fsChk = now; fsOther = false;
        try
        {
            var fg = GetForegroundWindow(); if (fg == IntPtr.Zero) return false;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) return false;
            if (!GetWindowRect(fg, out var rc) || rc.Right - rc.Left < GetSystemMetrics(0) - 2 || rc.Bottom - rc.Top < GetSystemMetrics(1) - 2) return false;
            using var pr = Process.GetProcessById((int)pid);
            var n = pr.ProcessName.ToLowerInvariant();
            fsOther = n != "explorer" && n != "searchhost" && n != "shellexperiencehost" && n != "startmenuexperiencehost";
        }
        catch { }
        return fsOther;
    }

    bool PadMouseAllowed()
    {
        if (overlayWin != null) return false;        // overlay ouvert : la manette lui appartient
        bool external = DateTime.Now < padExternalUntil;      // installation demandée par Sanctuary (client STOVE, Steam…) : la manette pilote la fenêtre de la plateforme
        if (!external && livePlaying.Count > 0) return false;      // un jeu tourne : la manette est au jeu, Sanctuary ne bouge jamais la souris
        if (!external && AnyEmulatorRunning()) return false;      // jeu d'émulation en cours : la manette est à l'émulateur, pas de souris manette
        bool anySanctuaryActive = Application.Current.Windows.OfType<Window>().Any(w => w.IsActive);
        if (cfg.PadWindows && !anySanctuaryActive && !(bigWin != null && bigWin.IsVisible && bigWin.IsActive)) return !OtherFullscreenForeground();      // souris manette dans tout Windows
        if (DateTime.Now >= padExternalUntil && !anySanctuaryActive) return false;
        if (bigWin != null && bigWin.IsVisible && bigWin.IsActive) return false;      // Big Picture lui-même : pas de curseur à la manette (navigation par zones) ; ses fenêtres (Éditer les métadonnées…) l'ont
        if (Application.Current.Windows.OfType<MediaWindow>().Any(w => w.IsActive)) return false;      // le visionneur a sa propre commande (◀ ▶, A, B, Y)
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);

    void PadMouseStep()
    {
        try
        {
            // rien à faire si Sanctuary n'est pas au premier plan (ou caché dans la zone de notification) : on ne sonde même pas la manette
            if (AchGuideWindow.Open || SteamDialogPad.Active || !PadMouseAllowedCached()) { padLastMs = padClock.Elapsed.TotalMilliseconds; SetPadRate(100); return; }
            // pas de manette : on ne sonde les 4 emplacements qu'une fois par seconde (interroger une manette absente coûte cher)
            if (padIdle > 0) { padIdle--; return; }

            XPadState st = default; bool found = false;
            for (uint u = 0; u < 4 && !found; u++) found = XInputState(u, out st) == 0;
            if (!found && ShieldBridge.TryGetState(out var shb, out var shlt, out var shrt, out var shlx, out var shly, out var shrx, out var shry)) { st = default; st.Buttons = shb; st.LT = shlt; st.RT = shrt; st.LX = shlx; st.LY = shly; st.RX = shrx; st.RY = shry; found = true; }      // SHIELD lue directement
            bool wiiDesk = false, wiiPtr = false;
            if (!found && WiimotePad.TryGetDesk(out var wdb, out var wlx, out var wly))          // Wiimote (+ Nunchuk) : pointeur infrarouge, ou stick du Nunchuk
            {
                st = default; found = true; wiiDesk = true;
                ushort wb2 = (ushort)(wdb & 0x1000);          // A / Z = clic gauche
                if ((wdb & 0x2000) != 0) wb2 |= 0x4000;          // B (gâchette) / C = clic droit
                if ((wdb & 0x1) != 0) wb2 |= 0x1; if ((wdb & 0x2) != 0) wb2 |= 0x2;          // haut / bas de la croix = molette
                st.Buttons = wb2; st.LX = wlx; st.LY = wly;
                if (WiimotePad.TryPointer(out var pnx, out var pny))
                {
                    wiiPtr = true;
                    double tx0 = pnx * GetSystemMetrics(0), ty0 = pny * GetSystemMetrics(1);
                    if (wiiPx < 0) { wiiPx = tx0; wiiPy = ty0; }
                    wiiPx += (tx0 - wiiPx) * 0.4; wiiPy += (ty0 - wiiPy) * 0.4;
                    SetCursorPos((int)Math.Round(wiiPx), (int)Math.Round(wiiPy));
                    st.LX = 0; st.LY = 0;
                }
            }
            if (!wiiPtr) wiiPx = -1;
            if (!found) { padMouseBtns = 0; padIdle = 0; SetPadRate(1000); return; }
            SetPadRate(6);

            // durée réelle écoulée : la vitesse du pointeur ne dépend plus des à-coups du timer
            double now = padClock.Elapsed.TotalMilliseconds;
            double dt = Math.Clamp(now - padLastMs, 1, 50) / 16.0;      // 1 = un tick de 16 ms
            padLastMs = now;

            // déplacement du pointeur : zone morte circulaire, courbe progressive, gâchette gauche = précision, droite = turbo
            const double dead = 7500, max = 32767;
            bool big = bigWin != null && bigWin.IsActive;      // Big Picture : stick DROIT = curseur, clic = appui sur le stick (R3), clic droit = L3
            double lx = big ? st.RX : st.LX, ly = big ? st.RY : st.LY;
            double mag = Math.Sqrt(lx * lx + ly * ly);
            double tx = 0, ty = 0;
            if (mag > dead)
            {
                double k = Math.Min(1, (mag - dead) / (max - dead));
                double speed = 1.2 * k + 27 * k * k;            // pixels par 16 ms : part de zéro, accélère en douceur
                if (st.LT > 100) speed *= 0.3;                  // précision
                else if (st.RT > 100) speed *= 2;               // turbo
                tx = lx / mag * speed; ty = -ly / mag * speed;
            }
            double alpha = 1 - Math.Exp(-dt * 0.6);             // lissage (~25 ms) : plus de saccades
            padSx += (tx - padSx) * alpha; padSy += (ty - padSy) * alpha;
            if (Math.Abs(padSx) < 0.005 && Math.Abs(padSy) < 0.005 && mag <= dead) { padSx = 0; padSy = 0; padFx = 0; padFy = 0; }
            else
            {
                padFx += padSx * dt; padFy += padSy * dt;
                int mx = (int)padFx, my = (int)padFy;
                padFx -= mx; padFy -= my;
                if ((mx != 0 || my != 0) && GetCursorPos(out var p)) SetCursorPos(p.X + mx, p.Y + my);
            }

            // clics : A = gauche (maintenu = glisser), X = droit
            ushort b = st.Buttons, pressed = (ushort)(b & ~padMouseBtns), released = (ushort)(~b & padMouseBtns);
            ushort lm = big ? (ushort)0x80 : (ushort)0x1000, rm = big ? (ushort)0x40 : (ushort)0x4000;
            if ((pressed & lm) != 0) mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            if ((released & lm) != 0) mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            if ((pressed & rm) != 0) mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
            if ((released & rm) != 0) mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
            padMouseBtns = b;
            if (big) return;                                   // pas de molette dans le Big Picture (il a sa propre navigation)

            // stick droit = molette ; haut / bas de la croix aussi
            double ry = Math.Abs(st.RY) > dead ? st.RY / max : 0;
            if ((b & 0x1) != 0) ry = Math.Max(ry, 0.4);
            if ((b & 0x2) != 0) ry = Math.Min(ry, -0.4);
            if (ry != 0)
            {
                padWheel += ry * 28 * dt;
                int w = (int)padWheel;
                if (w != 0) { padWheel -= w; mouse_event(MOUSEEVENTF_WHEEL, 0, 0, w, UIntPtr.Zero); }
            }
        }
        catch (DllNotFoundException) { padMouseTimer.Stop(); }
        catch { }
    }
}
