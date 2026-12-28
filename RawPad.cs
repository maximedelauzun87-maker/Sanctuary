using Windows.Gaming.Input;

namespace RAWGame;

/// <summary>Lecture des manettes HID « modernes » (NVIDIA SHIELD en Bluetooth / USB…) que Windows ne propose ni en XInput ni en joystick classique.</summary>
static class RawPad
{
    static (RawGameController C, bool[] B, GameControllerSwitchPosition[] S, double[] A)? Pick()
    {
        try
        {
            (RawGameController, bool[], GameControllerSwitchPosition[], double[])? first = null;
            foreach (var c in RawGameController.RawGameControllers)
            {
                try { if (Gamepad.FromGameController(c) != null) continue; } catch { }      // les manettes Xbox passent déjà par XInput
                if (c.HardwareVendorId == 0x057E) continue;      // Nintendo (Pro Controller, Joy-Con, Wiimote) : autre disposition des boutons, elle ouvrait / fermait le Big Picture toute seule
                var b = new bool[c.ButtonCount]; var s = new GameControllerSwitchPosition[c.SwitchCount]; var a = new double[c.AxisCount];
                c.GetCurrentReading(b, s, a);
                if (b.Length < 4) continue;
                bool act = b.Any(x => x) || s.Any(x => x != GameControllerSwitchPosition.Center) || a.Take(4).Any(v => Math.Abs(v - 0.5) > 0.3);
                if (act) return (c, b, s, a);
                first ??= (c, b, s, a);
            }
            return first;
        }
        catch { return null; }
    }

    public static string Describe()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in RawGameController.RawGameControllers)
            {
                var b = new bool[c.ButtonCount]; var s = new GameControllerSwitchPosition[c.SwitchCount]; var a = new double[c.AxisCount];
                c.GetCurrentReading(b, s, a);
                string pressed = string.Join(" + ", Enumerable.Range(0, b.Length).Where(i => b[i]).Select(i => "B" + (i + 1)));
                sb.AppendLine($"HID « {c.DisplayName} » ({c.HardwareVendorId:X4}:{c.HardwareProductId:X4}) : {b.Length} boutons, {a.Length} axes\n   boutons : {(pressed.Length == 0 ? "aucun" : pressed)}   croix : {(s.Length > 0 ? s[0].ToString() : "-")}   axes : {string.Join(" ", a.Take(6).Select(v => v.ToString("0.00")))}");
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
        catch { return null; }
    }

    /// <summary>Boutons au format Xbox (mêmes bits que XInput), sticks −32767..32767, gâchettes 0..255.</summary>
    public static bool TryGet(out ushort btn, out short lx, out short ly, out short rx, out short ry, out byte lt, out byte rt)
    {
        btn = 0; lx = ly = rx = ry = 0; lt = rt = 0;
        var p = Pick(); if (p == null) return false;
        var (_, b, s, a) = p.Value;
        bool D(int i) => i < b.Length && b[i];
        if (D(0)) btn |= 0x1000; if (D(1)) btn |= 0x2000; if (D(2)) btn |= 0x4000; if (D(3)) btn |= 0x8000;
        if (D(4)) btn |= 0x100; if (D(5)) btn |= 0x200;
        if (D(6)) btn |= 0x20; if (D(7)) btn |= 0x10; if (D(8)) btn |= 0x40; if (D(9)) btn |= 0x80;
        if (s.Length > 0)
            switch (s[0])
            {
                case GameControllerSwitchPosition.Up: btn |= 0x1; break;
                case GameControllerSwitchPosition.UpRight: btn |= 0x1 | 0x8; break;
                case GameControllerSwitchPosition.Right: btn |= 0x8; break;
                case GameControllerSwitchPosition.DownRight: btn |= 0x2 | 0x8; break;
                case GameControllerSwitchPosition.Down: btn |= 0x2; break;
                case GameControllerSwitchPosition.DownLeft: btn |= 0x2 | 0x4; break;
                case GameControllerSwitchPosition.Left: btn |= 0x4; break;
                case GameControllerSwitchPosition.UpLeft: btn |= 0x1 | 0x4; break;
            }
        short Ax(int i, bool inv) { if (i >= a.Length) return 0; double v = (a[i] - 0.5) * 2; if (inv) v = -v; return (short)Math.Clamp((int)(v * 32767), -32767, 32767); }
        lx = Ax(0, false); ly = Ax(1, true); rx = Ax(2, false); ry = Ax(3, true);
        if (a.Length > 4 && a[4] > 0.8) lt = 255;
        if (a.Length > 5 && a[5] > 0.8) rt = 255;
        return true;
    }

    /// <summary>Une manette 8BitDo (ou Nintendo / Switch) vue par Windows mais pas comme une manette Xbox : texte d'aide pour la passer en mode X-input, sinon null.</summary>
    public static string HintNonXInput()
    {
        try
        {
            foreach (var c in RawGameController.RawGameControllers)
            {
                try { if (Gamepad.FromGameController(c) != null) continue; } catch { }
                if (c.HardwareVendorId == 0x2DC8 || c.HardwareVendorId == 0x057E)
                    return $"Manette « {c.DisplayName} » ({c.HardwareVendorId:X4}:{c.HardwareProductId:X4}) vue en mode Switch / D-input, pas comme une manette Xbox : Sanctuary et les émulateurs ne la pilotent pas dans ce mode. Passe-la en mode X-input (8BitDo SN30 Pro : éteinte, maintiens Start + X en l'allumant ; voir son mode d'emploi), puis rebranche-la.";
            }
        }
        catch { }
        return null;
    }
}
