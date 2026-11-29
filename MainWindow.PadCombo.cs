using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Combinaison de manette personnalisée pour ouvrir le Big Picture : on maintient les boutons voulus une seconde, Sanctuary les mémorise. Permet de choisir une combinaison que Controller Companion n'utilise pas.</summary>
public partial class MainWindow
{
    static int PadMaskOf(XPadState st) => st.Buttons | (st.LT > 120 ? 0x10000 : 0) | (st.RT > 120 ? 0x20000 : 0);

    static string PadMaskName(int m)
    {
        var parts = new List<string>();
        (int Bit, string Name)[] names =
        {
            (0x1000, "A"), (0x2000, "B"), (0x4000, "X"), (0x8000, "Y"), (0x100, "LB"), (0x200, "RB"), (0x10000, "LT"), (0x20000, "RT"),
            (0x20, "Vue"), (0x10, "Menu"), (0x400, "Xbox"), (0x40, "L3"), (0x80, "R3"), (0x1, "Haut"), (0x2, "Bas"), (0x4, "Gauche"), (0x8, "Droite"),
        };
        foreach (var (bit, name) in names) if ((m & bit) != 0) parts.Add(name);
        return parts.Count == 0 ? "aucune" : string.Join(" + ", parts);
    }

    DispatcherTimer padRecTimer;
    int padRecMask, padRecTicks;

    void PadResetPs3_Click(object sender, RoutedEventArgs e)
    {
        cfg.Ps3PadMask = 0; cfg.Save(); PadRecordPs3Info.Text = "Pendant RPCS3 : " + PadMaskName(0x380) + ".";
    }

    void PadReset_Click(object sender, RoutedEventArgs e)
    {
        cfg.PadMask = 0x2020; cfg.PadCombo = 5; cfg.Save();
        PadRecordInfo.Text = "Combinaison actuelle : " + PadMaskName(cfg.PadMask) + ".";
    }

    bool padRecPs3;
    void PadRecordPs3_Click(object sender, RoutedEventArgs e) { padRecPs3 = true; PadRecord_Start(); }
    void PadRecord_Click(object sender, RoutedEventArgs e) { padRecPs3 = false; PadRecord_Start(); }

    void PadRecord_Start()
    {
        padRecMask = 0; padRecTicks = 0;
        PadRecordInfo.Text = "Appuyez sur la combinaison voulue (au moins 2 boutons) et gardez-la une demi-seconde…";
        PadRecordBtn.IsEnabled = false;
        padRecTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        padRecTimer.Tick -= PadRecTick; padRecTimer.Tick += PadRecTick;
        padRecTimer.Start();
    }

    void PadRecTick(object s, EventArgs e)
    {
        try
        {
            XPadState st = default; bool found = false;
            for (uint u = 0; u < 4 && !found; u++) found = XInputState(u, out st) == 0;
            if (!found) { PadRecordInfo.Text = "Aucune manette détectée."; padRecTimer.Stop(); PadRecordBtn.IsEnabled = true; return; }
            int m = PadMaskOf(st);
            if (m == padRecMask && m != 0) padRecTicks++; else { padRecMask = m; padRecTicks = 0; }
            if (padRecTicks >= 4)
            {
                padRecTimer.Stop(); PadRecordBtn.IsEnabled = true;
                int bits = 0; for (int x = m; x != 0; x &= x - 1) bits++;
                if (bits < 2) { PadRecordInfo.Text = "Il faut au moins 2 boutons : réessayez."; return; }
                if (padRecPs3) { cfg.Ps3PadMask = m; cfg.Save(); PadRecordPs3Info.Text = "Pendant RPCS3 : " + PadMaskName(m) + "."; return; }
                cfg.PadMask = m; cfg.PadCombo = 5; cfg.Save();
                PadComboBox.SelectedIndex = 5;
                PadRecordInfo.Text = "Combinaison actuelle : " + PadMaskName(m) + ".";
            }
        }
        catch { padRecTimer.Stop(); PadRecordBtn.IsEnabled = true; }
    }
}
