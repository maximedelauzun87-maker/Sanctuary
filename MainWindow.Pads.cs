using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres : liste des manettes enregistrées (détection par Windows, nom personnalisable).</summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct JoyCapsW
    {
        public ushort Mid, Pid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Xmin, Xmax, Ymin, Ymax, Zmin, Zmax, NumButtons, PeriodMin, PeriodMax, Rmin, Rmax, Umin, Umax, Vmin, Vmax, Caps, MaxAxes, NumAxes, MaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string OemVxD;
    }
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint joyGetDevCapsW(UIntPtr id, out JoyCapsW caps, uint size);

    /// <summary>Manettes branchées en ce moment : (clé, nom du pilote). Plusieurs manettes identiques reçoivent un numéro (#1, #2…).</summary>
    List<(string Key, string Driver, uint Id)> PadsPresent()
    {
        var res = new List<(string, string, uint)>(); var seen = new Dictionary<string, int>();
        for (uint id = 0; id < 16; id++)
        {
            try
            {
                var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                if (joyGetDevCapsW((UIntPtr)id, out var caps, (uint)Marshal.SizeOf<JoyCapsW>()) != 0) continue;
                var baseKey = $"{caps.Mid:X4}:{caps.Pid:X4}";
                res.Add((baseKey, string.IsNullOrWhiteSpace(caps.Name) ? "Manette" : caps.Name.Trim(), id));
            }
            catch { }
        }
        return res;
    }

    /// <summary>Type de manette d'après le fabricant (identifiant USB) : Xbox, PlayStation, SHIELD, Nintendo…</summary>
    static string PadTypeOf(string key, string driver)
    {
        var vid = key.Length >= 4 ? key.Substring(0, 4).ToUpperInvariant() : "";
        return vid switch
        {
            "045E" => "Manette Xbox",
            "054C" => "Manette PlayStation",
            "057E" => "Manette Nintendo",
            "0955" => "NVIDIA SHIELD",
            "28DE" => "Steam Controller",
            "046D" => "Manette Logitech",
            "2DC8" => "Manette 8BitDo",
            "0F0D" => "Manette HORI",
            "0079" => "Manette générique",
            _ => string.IsNullOrWhiteSpace(driver) ? "Manette" : driver
        };
    }

    string padListSig; System.Windows.Threading.DispatcherTimer padListTimer;
    /// <summary>Tant que Paramètres est ouvert, la liste des manettes se met à jour toute seule quand on en branche ou débranche une.</summary>
    void StartPadListTimer()
    {
        if (padListTimer != null) return;
        padListTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        padListTimer.Tick += (_, _) =>
        {
            try
            {
                if (!PadRegPanel.IsVisible || PadRegPanel.IsKeyboardFocusWithin) return;
                var sig = string.Join(",", PadsPresent().Select(x => x.Key)) + "|" + (cfg.Pads?.Count ?? 0);
                if (sig != padListSig) { padListSig = sig; BuildPadRegs(); }
            }
            catch { }
        };
        padListTimer.Start();
    }

    void PadDetect_Click(object sender, RoutedEventArgs e)
    {
        var present = PadsPresent();
        if (present.Count == 0) { SetStatus("Aucune manette détectée : branche-la (ou allume-la) puis réessaie."); BuildPadRegs(); return; }
        cfg.Pads ??= new(); int added = 0;
        foreach (var (key, drv, _) in present)
            if (!cfg.Pads.Any(p => p.Key == key)) { cfg.Pads.Add(new PadReg { Key = key, Driver = drv, Name = key.StartsWith("0955:") ? "NVIDIA SHIELD" : "Manette " + (cfg.Pads.Count + 1) }); added++; }
        cfg.Save(); BuildPadRegs();
        SetStatus(added > 0 ? $"✔ {added} manette(s) enregistrée(s)." : "Ces manettes sont déjà enregistrées.");
    }

    void BuildPadRegs()
    {
        PadRegPanel.Children.Clear();
        cfg.Pads ??= new();
        // toute manette détectée est ajoutée toute seule à la liste (Xbox, PlayStation, SHIELD, générique…), avec son type
        try
        {
            foreach (var sp in PadsPresent())
                if (!cfg.Pads.Any(x => x.Key == sp.Key)) { cfg.Pads.Add(new PadReg { Key = sp.Key, Driver = sp.Driver, Name = PadTypeOf(sp.Key, sp.Driver) }); cfg.Save(); }
        }
        catch { }
        StartPadListTimer();
        // une manette vue en double par Windows (même modèle) n'est enregistrée qu'une fois : on fusionne les anciennes entrées « #1 / #2 »
        bool fused = false;
        foreach (var pr in cfg.Pads) if (pr.Key.Contains('#')) { pr.Key = pr.Key.Substring(0, pr.Key.IndexOf('#')); fused = true; }
        foreach (var grp in cfg.Pads.GroupBy(x => x.Key).Where(x => x.Count() > 1).ToList())
        {
            var keep = grp.FirstOrDefault(x => x.OpenMask != 0) ?? grp.First();
            foreach (var extra in grp.Where(x => x != keep).ToList()) cfg.Pads.Remove(extra);
            fused = true;
        }
        if (fused) cfg.Save();
        var present = PadsPresent().Select(x => x.Key).ToHashSet();
        if (cfg.Pads.Count == 0) { PadRegPanel.Children.Add(new TextBlock { Text = "Aucune manette enregistrée pour l'instant.", Foreground = Res("MutedBrush"), FontSize = 12 }); return; }
        foreach (var pad in cfg.Pads.ToList())
        {
            var p = pad; bool on = present.Contains(p.Key);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new TextBlock { Text = on ? "● connectée" : "○ absente", Width = 96, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Foreground = on ? new SolidColorBrush(Color.FromRgb(90, 220, 140)) : Res("MutedBrush") };
            var box = new TextBox { Text = p.Name, MinWidth = 200, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Nom de la manette (modifiable) · " + p.Driver };
            box.LostFocus += (_, _) => { var t = box.Text.Trim(); if (t.Length > 0 && t != p.Name) { p.Name = t; cfg.Save(); } };
            var del = new Button { Content = "✖", Padding = new Thickness(10, 4, 10, 4), ToolTip = "Retirer cette manette de la liste", Margin = new Thickness(8, 0, 0, 0) };
            del.Click += (_, _) => { cfg.Pads.Remove(p); cfg.Save(); BuildPadRegs(); };
            var info = new TextBlock { Text = "   " + PadTypeOf(p.Key, p.Driver) + "  ·  " + p.Key, FontSize = 12, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, ToolTip = p.Driver };
            Grid.SetColumn(box, 1); Grid.SetColumn(info, 2); Grid.SetColumn(del, 3);
            row.Children.Add(dot); row.Children.Add(box); row.Children.Add(info); row.Children.Add(del);
            PadRegPanel.Children.Add(row);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RawDevList { public IntPtr Handle; public uint Type; }
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceList([Out] RawDevList[] list, ref uint count, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfoW(IntPtr dev, uint cmd, System.Text.StringBuilder data, ref uint size);
    /// <summary>Tous les appareils HID vus par Windows (VID/PID) : permet de voir la manette même si elle n'est ni Xbox ni joystick classique.</summary>
    static string HidDevicesText()
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            uint n = 0; uint sz = (uint)Marshal.SizeOf<RawDevList>();
            GetRawInputDeviceList(null, ref n, sz);
            var l = new RawDevList[n];
            if (n > 0 && GetRawInputDeviceList(l, ref n, sz) != uint.MaxValue)
                foreach (var d in l.Take((int)n).Where(x => x.Type == 2))
                {
                    uint len = 512; var name = new System.Text.StringBuilder(512);
                    if (GetRawInputDeviceInfoW(d.Handle, 0x20000007, name, ref len) == uint.MaxValue) continue;
                    var t = name.ToString(); int a = t.IndexOf("VID", StringComparison.OrdinalIgnoreCase);
                    if (a < 0) continue;
                    sb.AppendLine("   HID : " + t.Substring(a, Math.Min(34, t.Length - a)) + (ShieldBridge.IsShieldPath(t) ? "   ← NVIDIA" : ""));
                }
        }
        catch (Exception ex) { sb.AppendLine("   (lecture HID impossible : " + ex.Message + ")"); }
        return sb.Length == 0 ? "   (aucun)\n" : sb.ToString();
    }

    static string PadBtnNames(uint mask) { var l = new List<string>(); for (int i = 0; i < 20; i++) if ((mask & (1u << i)) != 0) l.Add("B" + (i + 1)); return string.Join(" + ", l); }

    System.Windows.Threading.DispatcherTimer padOpenTimer;
    void RecordPadOpen(PadReg p, Button btn)
    {
        padOpenTimer?.Stop();
        btn.Content = "Appuie sur 2 boutons ou plus…"; btn.IsEnabled = false;
        uint last = 0; int ticks = 0;
        padOpenTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        padOpenTimer.Tick += (_, _) =>
        {
            try
            {
                var mine = PadsPresent().Where(x => x.Key == p.Key).ToList();
                if (mine.Count == 0) { padOpenTimer.Stop(); BuildPadRegs(); SetStatus("Manette introuvable : rallume-la."); return; }
                uint m = 0;
                foreach (var me in mine)
                {
                    var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                    if (joyGetPosEx(me.Id, ref ji) == 0) m |= ji.Buttons & 0xFFFFF;
                }
                if (m == last && m != 0) ticks++; else { last = m; ticks = 0; }
                if (ticks < 8) return;
                padOpenTimer.Stop();
                int bits = 0; for (uint x = m; x != 0; x &= x - 1) bits++;
                if (bits < 2) { SetStatus("Il faut au moins 2 boutons : réessaie."); BuildPadRegs(); return; }
                p.OpenMask = m; cfg.Save(); BuildPadRegs();
                SetStatus($"✔ « {p.Name} » ouvre le Big Picture avec {PadBtnNames(m)}.");
            }
            catch { padOpenTimer.Stop(); BuildPadRegs(); }
        };
        padOpenTimer.Start();
    }

    // ---- ouverture du Big Picture avec les boutons enregistrés pour chaque manette
    readonly Dictionary<uint, bool> padRegDown = new(); Dictionary<uint, PadReg> padRegIds = new(); int padRegTick;
    void PollPadRegs()
    {
        if (cfg.Pads == null || !cfg.Pads.Any(x => x.OpenMask != 0)) return;
        try
        {
            if (padRegTick++ % 40 == 0)      // correspondance numéro Windows → manette enregistrée, relue de temps en temps
                padRegIds = PadsPresent().Select(x => (x.Id, Reg: cfg.Pads.FirstOrDefault(r => r.Key == x.Key && r.OpenMask != 0))).Where(x => x.Reg != null).ToDictionary(x => x.Id, x => x.Reg);
            foreach (var (id, reg) in padRegIds)
            {
                var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                bool held = (ji.Buttons & reg.OpenMask) == reg.OpenMask;
                bool was = padRegDown.GetValueOrDefault(id);
                padRegDown[id] = held;
                if (held && !was && bigWin == null) { logs.Add($"Manette « {reg.Name} » : boutons enregistrés → Big Picture"); ToggleBigPicture(); }
            }
        }
        catch { }
    }

    // ---- testeur : montre en direct ce que Windows reçoit de chaque manette
    void PadTest_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 13, Foreground = Brushes.White, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
        var win = new Window { Title = "Test des manettes", Width = 640, Height = 520, Owner = this, Background = new SolidColorBrush(Color.FromRgb(20, 24, 36)),
            Content = new ScrollViewer { Content = tb, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            var sb = new System.Text.StringBuilder("Appuie sur les boutons de ta manette : ils doivent s'afficher ici.\n\n");
            bool any = false;
            for (uint u = 0; u < 4; u++)
            {
                try
                {
                    if (XInputState(u, out var xs) != 0) continue;
                    any = true;
                    sb.AppendLine($"XInput (Xbox) #{u + 1} : boutons 0x{xs.Buttons:X4}  LT {xs.LT}  RT {xs.RT}  stick {xs.LX},{xs.LY} / {xs.RX},{xs.RY}");
                }
                catch { }
            }
            for (uint id = 0; id < 16; id++)
            {
                try
                {
                    var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                    if (joyGetPosEx(id, ref ji) != 0) continue;
                    any = true;
                    string name = joyGetDevCapsW((UIntPtr)id, out var caps, (uint)Marshal.SizeOf<JoyCapsW>()) == 0 ? $"{caps.Name} ({caps.Mid:X4}:{caps.Pid:X4})" : "?";
                    sb.AppendLine($"Joystick Windows #{id} {name}\n   boutons : {(ji.Buttons == 0 ? "aucun" : PadBtnNames(ji.Buttons & 0xFFFFFFF))}   croix(POV) : {(ji.POV == 0xFFFF || ji.POV == 0xFFFFFFFF ? "-" : (ji.POV / 100).ToString() + "°")}\n   axes X {ji.X}  Y {ji.Y}  Z {ji.Z}  R {ji.R}  U {ji.U}  V {ji.V}");
                }
                catch (Exception ex) { sb.AppendLine("Erreur : " + ex.Message); break; }
            }
            { var rawTxt = RawPad.Describe(); if (rawTxt != null) { any = true; sb.AppendLine(rawTxt); } }
            if (!any) sb.AppendLine("Aucune manette détectée par Windows.\nVérifie : récepteur USB bien branché, manette allumée, piles, et essaie un autre port USB.");
            sb.AppendLine("\nAppareils HID vus par Windows :"); sb.Append(HidDevicesText());
            tb.Text = sb.ToString();
        };
        win.Closed += (_, _) => timer.Stop();
        timer.Start(); win.Show();
    }
}
