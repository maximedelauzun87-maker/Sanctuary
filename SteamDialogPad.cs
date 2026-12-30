using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RAWGame;

/// <summary>Pendant que la boîte « Installer » de Steam est affichée : la manette déplace le curseur d'un élément à l'autre (cases, disques, Installer, Annuler)
/// et A clique. La fenêtre principale de Steam (grande) est réduite pour qu'il ne reste que la boîte. Sans dépendre du titre de la fenêtre.</summary>
static class SteamDialogPad
{
    [StructLayout(LayoutKind.Sequential)] struct XS { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGet(uint user, out XS st);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")] static extern IntPtr CreateCursor(IntPtr inst, int xHot, int yHot, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cur, uint id);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint p1, IntPtr p2, uint flags);

    static int running;
    /// <summary>Branché sur le Journal de Sanctuary : dit si la boîte « Installer » de Steam a été trouvée (et sa taille), ou la liste des fenêtres Steam vues si elle ne l'est pas.</summary>
    public static Action<string> Log;
    static string Dump()
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            var ids = Process.GetProcessesByName("steamwebhelper").Concat(Process.GetProcessesByName("steam")).Select(p => (uint)p.Id).ToHashSet();
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out var pid); if (!ids.Contains(pid)) return true;
                if (!GetWindowRect(h, out var r)) return true;
                int w = r.R - r.L, hh = r.B - r.T; if (w < 50 || hh < 50) return true;
                sb.Append($" [{w}x{hh}{(IsWindowVisible(h) ? "" : " invisible")}{(IsIconic(h) ? " réduite" : "")}]");
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return sb.Length == 0 ? " aucune" : sb.ToString();
    }
    /// <summary>Vrai tant que la manette pilote la boîte Steam : le Big Picture et la souris-manette de Sanctuary ne réagissent pas (B ne doit pas fermer le Big Picture).</summary>
    public static volatile bool Active;
    /// <summary>Vrai tant que la boîte « Installer » de Steam est affichée : la souris-manette de Sanctuary doit alors fonctionner dessus.</summary>
    public static volatile bool DialogOpen;
    public static bool IsRunning => Volatile.Read(ref running) == 1;
    static bool hidden;

    /// <summary>Rend le curseur système invisible (le clic et le survol fonctionnent toujours) ; Show() le rétablit.</summary>
    static void Hide()
    {
        if (hidden) return; hidden = true;
        try
        {
            foreach (var id in new uint[] { 32512, 32513, 32514, 32649, 32650, 32515, 32646, 32648 })
            {
                var and = new byte[128]; Array.Fill(and, (byte)0xFF); var xor = new byte[128];      // 32x32 : tout transparent
                var c = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, xor);
                if (c != IntPtr.Zero) SetSystemCursor(c, id);
            }
        }
        catch { }
    }
    static bool bpWant;
    /// <summary>Big Picture ouvert et au premier plan : curseur système invisible (même si JoyXoff ou une autre appli déplace la souris) ; rétabli dès qu'il perd le focus ou se ferme.</summary>
    public static void BigPictureCursor(bool on) { bpWant = on; if (on) Hide(); else Show(); }
    /// <summary>Filet de sécurité : si le Big Picture n'est pas au premier plan, le pointeur Windows est toujours rétabli.</summary>
    public static void ForceRestore() { bpWant = false; hidden = false; try { SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0); } catch { } }
    public static bool IsHidden => hidden;
    static void Show() { if (bpWant || !hidden) return; hidden = false; try { SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0); } catch { } }      // SPI_SETCURSORS : curseurs d'origine

    // éléments de la boîte (fraction de la largeur, de la hauteur) : 0 raccourci bureau, 1 raccourci menu, 2 disque 1, 3 disque 2, 4 Installer, 5 Annuler
    static readonly (double X, double Y)[] Spots = { (0.07, 0.30), (0.50, 0.30), (0.50, 0.56), (0.50, 0.67), (0.39, 0.91), (0.78, 0.91) };
    static readonly int[] Up = { 0, 1, 0, 2, 3, 1 }, Down = { 2, 2, 3, 4, 4, 5 }, Left = { 0, 0, 2, 3, 4, 4 }, Right = { 1, 1, 2, 3, 5, 5 };

    /// <summary>Réduit la fenêtre principale de Steam pendant quelques secondes (lancement d'un jeu : Steam reste en arrière-plan).</summary>
    public static void KeepBackground(int seconds)
    {
        // la fenêtre de Steam n'est plus réduite par Sanctuary
    }

    /// <summary>Remet une fenêtre de Sanctuary au premier plan, sans qu'elle soit réduite : restaure si besoin, puis force le focus (Windows refuse parfois SetForegroundWindow sans la touche Alt).</summary>
    public static void ForceForeground(IntPtr h)
    {
        if (h == IntPtr.Zero) return;
        if (IsIconic(h)) ShowWindow(h, 9);      // SW_RESTORE
        keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
        SetForegroundWindow(h);
    }

    public static void Start()
    {
        if (Interlocked.Exchange(ref running, 1) == 1) return;
        Active = true;
        _ = Task.Run(async () =>
        {
            try
            {
                ushort last = 0, lastStick = 0; bool seen = false; int gone = 0; IntPtr dlgPrev = IntPtr.Zero; int pos = 4, stickHeld = 0; bool cursorShown = false;
                for (int t = 0; t < 2400; t++)      // 2 minutes au maximum : ensuite Steam s'ouvre normalement
                {
                    await Task.Delay(50);
                    var dlg = Scan();      // réduit la grande fenêtre Steam, renvoie la boîte d'installation
                    DialogOpen = dlg != IntPtr.Zero;
                    if (dlg != IntPtr.Zero) { seen = true; gone = 0; cursorShown = true; BigPictureCursor(false); } else gone++;      // la boîte Steam est là : le pointeur réapparaît pour choisir
                    if (!seen && t > 260) { try { Log?.Invoke("Steam (boîte Installer) : non trouvée après 13 s ; fenêtres Steam vues :" + Dump()); } catch { } break; }
                    if (seen && gone > 12) break;
                    if (dlg == IntPtr.Zero) { last = 0; dlgPrev = IntPtr.Zero; continue; }
                    GetWindowRect(dlg, out var r);
                    if (dlg != dlgPrev) { dlgPrev = dlg; pos = 4; try { Log?.Invoke($"Steam (boîte Installer) : trouvée, {r.R - r.L}x{r.B - r.T}, curseur placé sur Installer."); } catch { } try { SetForegroundWindow(dlg); } catch { } Goto(r, pos); }
                    XS st = default; bool found = false;
                    try { for (uint u = 0; u < 4 && !found; u++) found = XGet(u, out st) == 0; } catch { return; }
                    if (!found) continue;
                    ushort pressed = (ushort)(st.Buttons & ~last); last = st.Buttons;
                    ushort stick = (ushort)((st.LY > 12000 ? 1 : 0) | (st.LY < -12000 ? 2 : 0) | (st.LX < -12000 ? 4 : 0) | (st.LX > 12000 ? 8 : 0));
                    pressed |= (ushort)(stick & ~lastStick);
                    if (stick == 0) stickHeld = 0; else if (stick != lastStick) stickHeld = 0; else stickHeld++;
                    if (stickHeld > 8 && stickHeld % 4 == 0) pressed |= stick;      // stick maintenu : l'élément suivant toutes les 0,2 s
                    lastStick = stick;      // stick gauche = croix
                    int np = pos;
                    if ((pressed & 0x0001) != 0) np = Up[pos];
                    if ((pressed & 0x0002) != 0) np = Down[pos];
                    if ((pressed & 0x0004) != 0) np = Left[pos];
                    if ((pressed & 0x0008) != 0) np = Right[pos];
                    if ((pressed & 0x000F) != 0) { pos = np; Goto(r, pos); }                                                              // le curseur se pose sur l'élément : Steam le surligne
                    if ((pressed & 0x1000) != 0) { await ClickAt(r, pos); }      // A : clic sur l'élément choisi (au départ : le bouton Installer)
                    if ((pressed & 0x0010) != 0) { pos = 4; await ClickAt(r, 4); }      // Start : clique directement sur Installer
                    if ((pressed & 0x2000) != 0) { keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero); }                  // B : Échap (annuler)
                }
            }
            catch { }
            finally { Show(); BigPictureCursor(false); DialogOpen = false; BackToBigPicture(); await Task.Delay(300); Active = false; Interlocked.Exchange(ref running, 0); }
        });
    }

    /// <summary>La boîte est finie (ou n'est jamais venue) : le Big Picture reprend le premier plan et le focus, sinon il reste « bloqué » derrière Steam.</summary>
    public static void BackToBigPicture()
    {
        try
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    foreach (System.Windows.Window w in System.Windows.Application.Current.Windows)
                        if (w is BigPictureWindow && w.IsVisible) { ForceForeground(new System.Windows.Interop.WindowInteropHelper(w).Handle); w.Activate(); w.Focus(); }
                }
                catch { }
            }));
        }
        catch { }
    }

    static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
    static void Tab(bool shift) { if (shift) keybd_event(0x10, 0, 0, UIntPtr.Zero); Key(0x09); if (shift) keybd_event(0x10, 0, 2, UIntPtr.Zero); }

    static async Task ClickAt(RECT r, int i)
    {
        Goto(r, i); await Task.Delay(60);      // laisse à Steam le temps de voir le curseur arriver avant le clic
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(40); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }

    static void Goto(RECT r, int i)
    {
        int w = r.R - r.L, h = r.B - r.T;
        SetCursorPos(r.L + (int)(w * Spots[i].X), r.T + (int)(h * Spots[i].Y));
    }

    /// <summary>Réduit les grandes fenêtres Steam (principale) et renvoie la boîte d'installation (fenêtre Steam de taille moyenne), sinon 0.</summary>
    static IntPtr Scan()
    {
        IntPtr dlg = IntPtr.Zero;
        try
        {
            var ids = Process.GetProcessesByName("steamwebhelper").Concat(Process.GetProcessesByName("steam")).Select(p => (uint)p.Id).ToHashSet();
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                GetWindowThreadProcessId(h, out var pid); if (!ids.Contains(pid)) return true;
                if (!GetWindowRect(h, out var r)) return true;
                int w = r.R - r.L, hh = r.B - r.T;
                if (w >= 900 && hh >= 600) ShowWindow(h, 7);      // grande fenêtre de Steam : réduite (sans prendre le focus) pendant la boîte d'installation, il ne reste que la boîte
                else if (w >= 300 && w <= 880 && hh >= 300 && hh <= 800) dlg = h;
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return dlg;
    }
}
