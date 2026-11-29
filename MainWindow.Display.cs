using System.Diagnostics;
using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    int dispLastDir;
    static readonly (string Arg, string Name)[] DispModes =
    {
        ("/internal", "écran 1 (PC uniquement)"), ("/external", "écran 2 (second écran uniquement)"),
        ("/clone", "dupliquer"), ("/extend", "étendre"),
    };

    /// <summary>Menu (manette Xbox) ou Back (SHIELD) maintenu + stick droit poussé : gauche = écran 1, droite = écran 2, bas = dupliquer, haut = étendre (comme Win+P).</summary>
    void PollDisplayCombo()
    {
        int dir = 0;
        int DirOf(ushort buttons, int rx, int ry, ushort mask)
        {
            if ((buttons & mask) == 0 || Math.Max(Math.Abs(rx), Math.Abs(ry)) <= 20000) return 0;
            return Math.Abs(rx) >= Math.Abs(ry) ? (rx < 0 ? 1 : 2) : (ry < 0 ? 3 : 4);      // 1 gauche, 2 droite, 3 bas, 4 haut
        }
        try
        {
            // manette Xbox : Menu (0x10) ; manette NVIDIA SHIELD : Back / Vue (0x20)
            for (uint u = 0; u < 4 && dir == 0; u++)
                if (XInputState(u, out var xs) == 0) dir = DirOf(xs.Buttons, xs.RX, xs.RY, ShieldBridge.Active ? (ushort)0x30 : (ushort)0x10);
            if (dir == 0 && ShieldBridge.TryGetState(out var sb, out var slt, out var srt, out var slx, out var sly, out var srx, out var sry)) dir = DirOf(sb, srx, sry, 0x20);
        }
        catch { }
        if (dir != 0 && dir != dispLastDir)
        {
            var m = DispModes[dir - 1];
            logs.Add("Manette : Menu + stick droit → affichage " + m.Name);
            try { SetStatus("Affichage : " + m.Name); } catch { }
            try { Process.Start(new ProcessStartInfo("DisplaySwitch.exe", m.Arg) { UseShellExecute = true, CreateNoWindow = true }); }
            catch (Exception ex) { logs.Add("DisplaySwitch : " + ex.Message); }
        }
        dispLastDir = dir;
    }
}
