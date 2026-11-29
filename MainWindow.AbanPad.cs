using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Jeux abandonware à la manette : tant qu'un jeu abandonware tourne, la manette Xbox simule le clavier et la souris (flèches, Entrée, Échap, Ctrl, Espace, Alt, Maj ; stick droit = souris).</summary>
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    DispatcherTimer abanPadTimer;
    string abanPadProc; DateTime abanPadStart;
    readonly HashSet<byte> abanKeysDown = new();
    bool abanLDown, abanRDown;

    // bouton manette -> touche (code virtuel, touche étendue)
    static readonly (int Mask, byte Vk, bool Ext)[] AbanPadMap =
    {
        (0x0001, 0x26, true), (0x0002, 0x28, true), (0x0004, 0x25, true), (0x0008, 0x27, true),      // croix : flèches
        (0x1000, 0x0D, false),      // A : Entrée
        (0x2000, 0x1B, false),      // B : Échap
        (0x4000, 0x11, false),      // X : Ctrl (tir)
        (0x8000, 0x20, false),      // Y : Espace
        (0x0100, 0x12, false),      // LB : Alt
        (0x0200, 0x10, false),      // RB : Maj
        (0x0010, 0x0D, false),      // Menu : Entrée
        (0x0020, 0x1B, false),      // Vue : Échap
    };

    /// <summary>Vrai si le jeu est rangé dans la collection Abandonware.</summary>
    bool IsAbanGame(Game g) => colStore.Collections.Any(c => c.Name.Trim().Equals("Abandonware", StringComparison.OrdinalIgnoreCase) && c.Games.Any(x => x.Id == g.Id));

    void StartAbanPad(LaunchOption o)
    {
        try
        {
            var exe = System.IO.Path.GetFileNameWithoutExtension(o.Target ?? "").ToLowerInvariant();
            abanPadProc = exe.Contains("dosbox") ? "dosbox" : exe;
            abanPadStart = DateTime.Now;
            abanPadTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            abanPadTimer.Tick -= AbanPadTick; abanPadTimer.Tick += AbanPadTick;
            abanPadTimer.Start();
            LogAdd("Abandonware : manette active (croix/stick = flèches, A = Entrée, B = Échap, X = Ctrl, Y = Espace, LB = Alt, RB = Maj, stick droit = souris, RT/LT = clic gauche/droit).");
        }
        catch (Exception ex) { LogAdd("Abandonware (manette) : " + ex.Message); }
    }

    void StopAbanPad()
    {
        abanPadTimer?.Stop();
        foreach (var vk in abanKeysDown.ToList()) AbanKey(vk, false);
        if (abanLDown) { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); abanLDown = false; }
        if (abanRDown) { mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero); abanRDown = false; }
    }

    void AbanKey(byte vk, bool down)
    {
        bool ext = vk is 0x25 or 0x26 or 0x27 or 0x28;
        uint flags = (ext ? 1u : 0u) | (down ? 0u : 2u);
        keybd_event(vk, (byte)MapVirtualKey(vk, 0), flags, UIntPtr.Zero);
        if (down) abanKeysDown.Add(vk); else abanKeysDown.Remove(vk);
    }

    int abanSlow;

    void AbanPadTick(object s, EventArgs e)
    {
        try
        {
            // fin : le jeu n'est plus lancé (après un délai de démarrage)
            if ((DateTime.Now - abanPadStart).TotalSeconds > 45 && ++abanSlow > 120)
            {
                abanSlow = 0;
                if (Process.GetProcesses().All(p => { try { return !p.ProcessName.ToLowerInvariant().Contains(abanPadProc); } catch { return true; } })) { StopAbanPad(); return; }
            }
            // les touches ne sont envoyées que si le jeu (et pas Sanctuary) est au premier plan
            var fg = GetForegroundWindow(); GetWindowThreadProcessId(fg, out var pid);
            if (pid == Environment.ProcessId || fg == IntPtr.Zero) { foreach (var vk in abanKeysDown.ToList()) AbanKey(vk, false); return; }

            XPadState st = default; bool found = false;
            for (uint u = 0; u < 4 && !found; u++) found = XInputState(u, out st) == 0;
            if (!found) return;

            int b = st.Buttons;
            const int dz = 14000;
            var want = new HashSet<byte>();
            foreach (var (mask, vk, _) in AbanPadMap) if ((b & mask) != 0) want.Add(vk);
            if (st.LX < -dz) want.Add(0x25); if (st.LX > dz) want.Add(0x27);
            if (st.LY > dz) want.Add(0x26); if (st.LY < -dz) want.Add(0x28);
            foreach (var vk in abanKeysDown.ToList()) if (!want.Contains(vk)) AbanKey(vk, false);
            foreach (var vk in want) if (!abanKeysDown.Contains(vk)) AbanKey(vk, true);

            // stick droit = souris ; RT = clic gauche, LT = clic droit
            int rx = st.RX, ry = st.RY;
            if (Math.Abs(rx) > dz || Math.Abs(ry) > dz) mouse_event(0x0001, rx / 2500, -ry / 2500, 0, UIntPtr.Zero);
            bool l = st.RT > 120, r = st.LT > 120;
            if (l != abanLDown) { mouse_event(l ? 0x0002u : 0x0004u, 0, 0, 0, UIntPtr.Zero); abanLDown = l; }
            if (r != abanRDown) { mouse_event(r ? 0x0008u : 0x0010u, 0, 0, 0, UIntPtr.Zero); abanRDown = r; }
        }
        catch { }
    }
}
