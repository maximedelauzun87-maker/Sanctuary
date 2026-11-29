using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RAWGame;

/// <summary>Pendant que la fenêtre d'installation de l'app Xbox est affichée (« Choisir un disque », « Suivant »…) : la manette la pilote comme au clavier.
/// Croix ou stick gauche haut/gauche = Maj+Tab (élément précédent), bas/droite = Tab (suivant), A = Entrée (valider / Suivant), B = Échap (fermer).</summary>
static class XboxDialogPad
{
    [StructLayout(LayoutKind.Sequential)] struct XS { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGet(uint user, out XS st);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int dx, int dy, uint d, UIntPtr e);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    static int running;

    /// <summary>Rectangle (écran) de la boîte d'installation dans l'app Xbox : on remonte depuis son titre / ses boutons jusqu'au conteneur plus petit que la fenêtre.</summary>
    static bool FindDialog(IntPtr h, out RC box)
    {
        box = default;
        try
        {
            if (!GetWindowRect(h, out var wr)) return false;
            int ww = wr.R - wr.L, wh = wr.B - wr.T; if (ww < 400 || wh < 300) return false;
            var root = System.Windows.Automation.AutomationElement.FromHandle(h);
            var all = root.FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
            // la boîte est ancrée sur son titre ; ses autres éléments (disques, « Suivant »…) ont le même bord gauche : le bouton « Installer » de la page derrière ne compte pas
            var rx = new System.Text.RegularExpressions.Regex(@"(Choisir un disque|Choose a drive|Select a drive)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            System.Windows.Rect title = System.Windows.Rect.Empty;
            for (int i = 0; i < all.Count && i < 4000; i++)
            {
                var e = all[i]; string name; try { name = e.Current.Name; } catch { continue; }
                if (string.IsNullOrEmpty(name) || !rx.IsMatch(name)) continue;
                var bb = e.Current.BoundingRectangle; if (bb.IsEmpty || bb.Width < 4) continue;
                title = bb; break;
            }
            if (title.IsEmpty) return false;
            double l = title.Left, t = title.Top, r = title.Right, b = title.Bottom;
            for (int i = 0; i < all.Count && i < 4000; i++)
            {
                var e = all[i]; System.Windows.Rect bb; try { bb = e.Current.BoundingRectangle; if (string.IsNullOrEmpty(e.Current.Name)) continue; } catch { continue; }
                if (bb.IsEmpty || bb.Width < 4) continue;
                if (Math.Abs(bb.Left - title.Left) > 30 || bb.Top < title.Top - 10 || bb.Top > title.Top + 650 || bb.Width > 700) continue;
                r = Math.Max(r, bb.Right); b = Math.Max(b, bb.Bottom);
            }
            double padX = 26, below = 190;
            box = new RC { L = Math.Max(wr.L, (int)(l - padX)), T = Math.Max(wr.T, (int)(t - 48)), R = Math.Min(wr.R, (int)(r + padX)), B = Math.Min(wr.B, (int)(b + below)) };
            return box.R - box.L > 200 && box.B - box.T > 150 && (box.R - box.L) < ww * 0.9;
        }
        catch { return false; }
    }

    /// <summary>Ne laisse visible que la boîte d'installation : le reste de la fenêtre Xbox est découpé (région de fenêtre).</summary>
    static void Clip(IntPtr h, RC box)
    {
        if (!UseClip) return;
        if (!GetWindowRect(h, out var wr)) return;
        SetWindowRgn(h, CreateRectRgn(box.L - wr.L, box.T - wr.T, box.R - wr.L, box.B - wr.T), true);
    }
    const bool UseClip = false;          // la découpe de la fenêtre donne un écran noir avec l'app Xbox (rendu WinUI) : désactivée
    static void ClipEmpty(IntPtr h) { if (!UseClip) return; try { SetWindowRgn(h, CreateRectRgn(0, 0, 1, 1), true); } catch { } }
    static void Unclip(IntPtr h) { try { SetWindowRgn(h, IntPtr.Zero, true); } catch { } }

    static void Key(byte vk, bool shift = false)
    {
        if (shift) keybd_event(0x10, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero);
        if (shift) keybd_event(0x10, 0, 2, UIntPtr.Zero);
    }

    static Process XboxApp() => Process.GetProcessesByName("XboxPcApp").Concat(Process.GetProcessesByName("GamingApp")).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);

    public static bool Running => running == 1;

    public static void Start()
    {
        if (Interlocked.Exchange(ref running, 1) == 1) return;
        SteamDialogPad.Active = true;          // le Big Picture et la souris-manette de Sanctuary ne réagissent pas (B ne doit pas fermer le Big Picture)
        SteamDialogPad.BigPictureCursor(false);         // le pointeur reste visible
        _ = Task.Run(async () =>
        {
            try
            {
                ushort last = 0, lastStick = 0; int stickHeld = 0; bool seen = false; int lost = 0; IntPtr clipped = IntPtr.Zero; RC cur = default; bool haveBox = false, placed = false; double fx = 0, fy = 0; int seenAt = 0, miss = 0; ushort last0 = 0; bool wasFound = false;
                for (int t = 0; t < 3600; t++)          // 3 minutes au maximum
                {
                    await Task.Delay(50);
                    var app = XboxApp();
                    if (app == null) { if (seen) break; if (t > 400) break; continue; }
                    var h = app.MainWindowHandle;
                    if (!seen)
                    {
                        seen = true; await Task.Delay(600);
                        if (IsIconic(h)) ShowWindow(h, 9);
                        keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(h);
                        ClipEmpty(h); clipped = h; seenAt = t;          // toute l'app Xbox est masquée : seule la boîte « Choisir un disque » sera montrée
                    }
                    GetWindowThreadProcessId(GetForegroundWindow(), out var fpid);
                    if (t % (haveBox ? 10 : 5) == 0)          // la fenêtre se réduit à la boîte d'installation
                    {
                        if (FindDialog(h, out var bx)) { miss = 0; wasFound = true; if (!haveBox || bx.L != cur.L || bx.T != cur.T || bx.R != cur.R || bx.B != cur.B) { Unclip(h); Clip(h, bx); } clipped = h; cur = bx; haveBox = true; }
                        else
                        {
                            miss++;
                            if (wasFound && miss >= 2) { Unclip(h); clipped = IntPtr.Zero; break; }          // boîte fermée (l'app reste ouverte, B ne sert plus) (« Suivant » : l'installation démarre) : l'app Xbox est réduite
                            if (!wasFound && t - seenAt > 600) { Unclip(h); clipped = IntPtr.Zero; haveBox = false; }          // boîte jamais trouvée (30 s) : l'app réapparaît normalement
                        }
                    }
                    // B ou Retour : on revient toujours au Big Picture, même si l'app Xbox n'a pas (ou plus) le focus
                    {
                        XS s0 = default; bool f0 = false;
                        try { for (uint u = 0; u < 4 && !f0; u++) f0 = XGet(u, out s0) == 0; } catch { }
                        if (f0)
                        {
                            bool back = ((s0.Buttons & ~last0) & 0x2020) != 0; last0 = s0.Buttons;
                            if (back)
                            {
                                // 1er B : la boîte « Choisir un disque » se ferme (retour à l'accueil / à la page du jeu) ; 2e B, sans boîte : l'app Xbox se ferme et le Big Picture revient
                                if (FindDialog(h, out _)) { if (fpid == (uint)app.Id) Key(0x1B); await Task.Delay(300); continue; }
                                Unclip(h); clipped = IntPtr.Zero; ShowWindow(h, 6); break;
                            }
                        }
                    }
                    if (fpid != (uint)app.Id) { if (++lost > 200) break; last = 0; continue; }          // l'app Xbox n'est plus au premier plan (10 s) : fin
                    lost = 0;
                    XS st = default; bool found = false;
                    try { for (uint u = 0; u < 4 && !found; u++) found = XGet(u, out st) == 0; } catch { return; }
                    if (!found) continue;
                    ushort pressed = (ushort)(st.Buttons & ~last); last = st.Buttons;
                    // sans pointeur : croix ou stick gauche = de case en case (Tab / Maj+Tab), A = valider (Entrée), B = fermer
                    ushort stick = (ushort)((st.LY > 12000 ? 1 : 0) | (st.LY < -12000 ? 2 : 0) | (st.LX < -12000 ? 4 : 0) | (st.LX > 12000 ? 8 : 0));
                    pressed |= (ushort)(stick & ~lastStick);
                    if (stick == 0) stickHeld = 0; else if (stick != lastStick) stickHeld = 0; else stickHeld++;
                    if (stickHeld > 8 && stickHeld % 4 == 0) pressed |= stick;
                    lastStick = stick;
                    if ((pressed & 0x0005) != 0) Key(0x09, true);          // haut / gauche : case précédente
                    if ((pressed & 0x000A) != 0) Key(0x09);                  // bas / droite : case suivante
                    if ((pressed & 0x1000) != 0) Key(0x0D);                  // A : valide la case (disque, « Suivant »)
                    if ((pressed & 0x0010) != 0) Key(0x0D);                  // Start : Entrée
                }
            }
            catch { }
            finally { try { var a = XboxApp(); if (a != null) Unclip(a.MainWindowHandle); } catch { } SteamDialogPad.BigPictureCursor(false); SteamDialogPad.BackToBigPicture(); await Task.Delay(300); SteamDialogPad.Active = false; Interlocked.Exchange(ref running, 0); }
        });
    }
}
