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

    /// <summary>Modèle de la première manette branchée (« Xbox 360 », « DualShock 4 »…), ou null s'il n'y en a pas : affiché en bas du Big Picture.</summary>
    internal string FirstPadModel(int rank = 0, int count = 0)          // rank / count : manette utilisée parmi les manettes XInput actives (si le nombre correspond à celui de Windows)
    {
        try
        {
            var all = PadsPresent();
            if (count > 0) { var xi = all.Where(x => x.Key.StartsWith("045E:")).ToList(); if (xi.Count == count) all = xi; }          // les emplacements XInput ne correspondent qu'aux manettes vues comme des Xbox : on cherche la manette utilisée parmi elles
            var p = count > 1 && all.Count == count && rank >= 0 && rank < all.Count ? all[rank] : all.FirstOrDefault();
            bool ds4 = false; try { ds4 = Ds4Running(); } catch { }
            if (ds4 && (p.Key == null || p.Key == "045E:028E")) return "DualShock 4";      // DS4Windows en marche : la « Xbox 360 » vue par Windows (ou rien, si la vraie manette est masquée) est la DualShock 4
            return p.Key == null ? null : PadModelOf(p.Key, p.Driver);
        }
        catch { return null; }
    }

    static long btHintAt; static bool btHint; static string btName = ""; static List<string> btNames = new();
    /// <summary>Une manette 8BitDo est-elle connectée en Bluetooth ? (lu en arrière-plan, valeur gardée 15 s ; jamais bloquant)</summary>
    internal static bool Bt8BitDoConnected() { Bt8BitDoName(); return btHint; }

    /// <summary>Modèle 8BitDo connecté en Bluetooth d'après son nom (« 8BitDo M30 », « 8BitDo SN30 Pro »…), ou vide.</summary>
    internal static string Bt8BitDoName()
    {
        if (Environment.TickCount64 - btHintAt > 15000)
        {
            btHintAt = Environment.TickCount64;
            _ = Task.Run(async () =>
            {
                try
                {
                    var sel = Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected);
                    var devs = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(sel);
                    var hits = devs.Select(d => d.Name ?? "").Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"8bitdo|sn30|m30", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
                    var nice = hits.Select(h => System.Text.RegularExpressions.Regex.IsMatch(h, @"m30", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? "8BitDo M30"
                           : System.Text.RegularExpressions.Regex.IsMatch(h, @"sn30", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? "8BitDo SN30 Pro" : h.Replace(" gamepad", "").Trim()).Distinct().OrderBy(x => x).ToList();
                    btNames = nice; btHint = nice.Count > 0;
                    btName = nice.Count > 0 ? nice[0] : "";
                }
                catch { btHint = false; btName = ""; btNames = new(); }
            });
        }
        return btName;
    }

    /// <summary>Noms des manettes connectées en ce moment (le nom choisi dans la liste des manettes, sinon le modèle détecté), pour la vignette de Big Picture.</summary>
    static List<string> padNamesMem = new(); static long padNamesAt; static readonly object padNamesGate = new();
    internal List<string> PadNamesConnected()          // lu en arrière-plan (au plus toutes les 2 s) : Big Picture ne fait plus d'appels Windows sur son fil principal, donc plus de saccades
    {
        if (Environment.TickCount64 - padNamesAt > 2000)
        {
            padNamesAt = Environment.TickCount64;
            _ = Task.Run(() => { var l = ComputePadNames(); lock (padNamesGate) padNamesMem = l; });
        }
        lock (padNamesGate) return new List<string>(padNamesMem);
    }

    List<string> ComputePadNames()
    {
        var names = new List<string>();
        try
        {
            bool ds4 = false; try { ds4 = Ds4Running(); } catch { }
            foreach (var p in PadsPresent())
            {
                var reg = cfg.Pads?.FirstOrDefault(x => x.Key == p.Key);
                string n = reg != null && !string.IsNullOrWhiteSpace(reg.Name) ? reg.Name.Trim() : (ds4 && p.Key == "045E:028E" ? "DualShock 4" : PadModelOf(p.Key, p.Driver));
                if (!names.Contains(n)) names.Add(n);
            }
        }
        catch { }
        return names;
    }

    /// <summary>Tous les modèles 8BitDo connectés en Bluetooth (triés par nom).</summary>
    internal static List<string> Bt8BitDoNames() { Bt8BitDoName(); return btNames; }

    /// <summary>Manettes branchées en ce moment : (clé, nom du pilote). Plusieurs manettes identiques reçoivent un numéro (#1, #2…).</summary>
    List<(string Key, string Driver, uint Id)> PadsPresent()
    {
        var res = new List<(string, string, uint)>(); var seen = new Dictionary<string, int>(); int n045 = 0;
        for (uint id = 0; id < 16; id++)
        {
            try
            {
                var ji = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                if (joyGetDevCapsW((UIntPtr)id, out var caps, (uint)Marshal.SizeOf<JoyCapsW>()) != 0) continue;
                var baseKey = $"{caps.Mid:X4}:{caps.Pid:X4}";
                if (IsPhantomPad(baseKey, caps.Name)) continue;      // Wiimote / DolphinBar : gérées à part, ce ne sont pas des manettes à lister
                if (baseKey.StartsWith("045E:") && Bt8BitDoNames() is { Count: > 0 } bns) baseKey += "~" + bns[Math.Min(n045++, bns.Count - 1)];          // 8BitDo en X-input : même référence que toutes les Xbox, on la distingue par son nom Bluetooth (M30 et SN30 = deux lignes)
                res.Add((baseKey, string.IsNullOrWhiteSpace(caps.Name) ? "Manette" : caps.Name.Trim(), id));
            }
            catch { }
        }
        // DS4Windows fait passer une DualShock pour une Xbox 360 virtuelle : on ne garde que la vraie manette
        if (res.Any(x => x.Item1.StartsWith("054C:")) && res.Any(x => x.Item1 == "045E:028E") && Ds4Running()) res.RemoveAll(x => x.Item1 == "045E:028E");
        return res;
    }

    /// <summary>Wiimote, DolphinBar et autres récepteurs : vus comme « manette Nintendo » par Windows même éteints, donc jamais listés ici.</summary>
    static bool IsPhantomPad(string key, string name)
    {
        var k = key.ToUpperInvariant(); var n = (name ?? "").ToLowerInvariant();
        if (k.StartsWith("057E:0306") || k.StartsWith("057E:0330") || k.StartsWith("057E:0337")) return true;
        return n.Contains("dolphinbar") || n.Contains("mayflash") || n.Contains("rvl-") || n.Contains("wiimote");
    }

    /// <summary>Nom du modèle quand on le connaît (identifiant USB), sinon le type.</summary>
    static string PadModelOf(string key, string driver)
    {
        if (key.Contains('~')) return key.Substring(key.IndexOf('~') + 1);          // nom Bluetooth (8BitDo M30…)
        switch (key.ToUpperInvariant())
        {
            case "045E:028E": return "Xbox 360";
            case "045E:02D1": case "045E:02DD": case "045E:02E3": case "045E:02EA": return "Xbox One";
            case "045E:0B12": case "045E:0B13": return "Xbox Series";
            case "054C:05C4": case "054C:09CC": return "DualShock 4";
            case "054C:0CE6": return "DualSense (PS5)";
            case "054C:0268": return "DualShock 3";
            case "057E:2009": return "Switch Pro Controller";
            case "057E:2006": return "Joy-Con (gauche)";
            case "057E:2007": return "Joy-Con (droit)";
            case "0955:7210": case "0955:7214": return "NVIDIA SHIELD";
            case "28DE:1102": case "28DE:1205": return "Steam Controller";
        }
        return PadTypeOf(key, driver);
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
                var sig = string.Join(",", PadsPresent().Select(x => x.Key)) + "|" + (cfg.Pads?.Count ?? 0) + "|" + WiimotePad.Connected + WiimotePad.Nunchuk;
                if (sig != padListSig) { padListSig = sig; BuildPadRegs(); }
            }
            catch { }
        };
        padListTimer.Start();
    }

    /// <summary>Retire de la liste toutes les manettes absentes (anciennes références, doublons) ; celles qui sont branchées sont gardées.</summary>
    void PadClean_Click(object sender, RoutedEventArgs e)
    {
        cfg.Pads ??= new();
        var present = PadsPresent().Select(x => x.Key).ToHashSet();
        int n = cfg.Pads.RemoveAll(x => !present.Contains(x.Key));
        if (n > 0) cfg.Save();
        BuildPadRegs();
        SetStatus(n > 0 ? $"🧹 {n} manette(s) absente(s) retirée(s) de la liste." : "Aucune manette absente à retirer.");
    }

    void PadDetect_Click(object sender, RoutedEventArgs e)
    {
        var present = PadsPresent();
        if (present.Count == 0) { SetStatus("Aucune manette détectée : branche-la (ou allume-la) puis réessaie."); BuildPadRegs(); return; }
        cfg.Pads ??= new(); int added = 0;
        foreach (var (key, drv, _) in present)
            if (!cfg.Pads.Any(p => p.Key == key)) { cfg.Pads.Add(new PadReg { Key = key, Driver = drv, Name = PadModelOf(key, drv) }); added++; }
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
                if (!cfg.Pads.Any(x => x.Key == sp.Key)) { cfg.Pads.Add(new PadReg { Key = sp.Key, Driver = sp.Driver, Name = PadModelOf(sp.Key, sp.Driver) }); cfg.Save(); }
        }
        catch { }
        StartPadListTimer();
        if (cfg.Pads.RemoveAll(x => IsPhantomPad(x.Key, x.Driver)) > 0) cfg.Save();
        if (cfg.Pads.Any(x => x.Key.StartsWith("054C:")) && Ds4Exe() != null && cfg.Pads.RemoveAll(x => x.Key == "045E:028E") > 0) cfg.Save();      // la Xbox 360 virtuelle de DS4Windows n'est pas une vraie manette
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
        bool wiiOn = WiimotePad.Connected, nunOn = WiimotePad.Nunchuk;
        if (!cfg.Pads.Any(x => present.Contains(x.Key)) && !wiiOn && !nunOn)
        {
            var empty = new Border { Background = Res("CardBrush"), BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14) };
            empty.Child = new TextBlock { Text = "🎮  Aucune manette détectée : branche-la ou allume-la, elle apparaîtra ici toute seule.", Foreground = Res("MutedBrush"), FontSize = 13, TextWrapping = TextWrapping.Wrap };
            PadRegPanel.Children.Add(empty);
            return;
        }
        int nOn = cfg.Pads.Count(x => present.Contains(x.Key)) + (wiiOn ? 1 : 0) + (nunOn ? 1 : 0);
        PadRegPanel.Children.Add(new TextBlock { Text = nOn == 0 ? "Aucune manette connectée" : nOn == 1 ? "1 manette connectée" : nOn + " manettes connectées", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"), Margin = new Thickness(2, 0, 0, 8) });
        // Wiimote et Nunchuk : toujours dans la liste, avec leur état
        foreach (var (wIcon, wName, wInfo, wOn) in new[] { ("🎮", "Wiimote", "Wiimote · pointeur infrarouge, + et − pour quitter un jeu", wiiOn), ("🕹", "Nunchuk", "Nunchuk · stick = croix, Z = A, C = B (branché sur la Wiimote)", nunOn) })
        {
            if (!wOn) continue;          // seules les manettes détectées sont listées
            var wcard = new Border { Background = Res("CardBrush"), BorderBrush = wOn ? new SolidColorBrush(Color.FromArgb(0x90, 90, 220, 140)) : Res("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8), Opacity = wOn ? 1 : 0.7 };
            var wrow = new Grid();
            wrow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            wrow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            wrow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var wico = new TextBlock { Text = wIcon, FontSize = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var wmid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            wmid.Children.Add(new TextBlock { Text = wName, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
            wmid.Children.Add(new TextBlock { Text = wInfo, FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            var wpill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                Background = wOn ? new SolidColorBrush(Color.FromArgb(0x40, 90, 220, 140)) : new SolidColorBrush(Color.FromArgb(0x30, 160, 160, 170)) };
            wpill.Child = new TextBlock { Text = wOn ? "● Connecté" : "○ Absent", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = wOn ? new SolidColorBrush(Color.FromRgb(110, 235, 160)) : Res("MutedBrush") };
            Grid.SetColumn(wmid, 1); Grid.SetColumn(wpill, 2);
            wrow.Children.Add(wico); wrow.Children.Add(wmid); wrow.Children.Add(wpill);
            wcard.Child = wrow; PadRegPanel.Children.Add(wcard);
        }
        foreach (var pad in cfg.Pads.OrderByDescending(x => present.Contains(x.Key)).ToList())
        {
            var p = pad; bool on = present.Contains(p.Key);
            if (!on) continue;          // seules les manettes détectées sont listées (les réglages des absentes restent enregistrés)
            var card = new Border { Background = Res("CardBrush"), BorderBrush = on ? new SolidColorBrush(Color.FromArgb(0x90, 90, 220, 140)) : Res("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8), Opacity = on ? 1 : 0.7 };
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new TextBlock { Text = "🎮", FontSize = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            // nom écrit comme celui de la Wiimote ; un clic dessus permet de le renommer
            var nameHost = new ContentControl { HorizontalAlignment = HorizontalAlignment.Left, Focusable = false };
            var nameTxt = new TextBlock { Text = p.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Cursor = System.Windows.Input.Cursors.IBeam, ToolTip = "Clique pour renommer la manette" };
            nameHost.Content = nameTxt;
            nameTxt.MouseLeftButtonUp += (_, _) =>
            {
                var ed = new TextBox { Text = p.Name, MinWidth = 220, FontSize = 15, FontWeight = FontWeights.SemiBold };
                void Done()
                {
                    var t = ed.Text.Trim(); if (t.Length > 0 && t != p.Name) { p.Name = t; cfg.Save(); }
                    nameTxt.Text = p.Name; nameHost.Content = nameTxt;
                }
                ed.LostFocus += (_, _) => Done();
                ed.KeyDown += (_, ke) => { if (ke.Key == System.Windows.Input.Key.Enter || ke.Key == System.Windows.Input.Key.Escape) { if (ke.Key == System.Windows.Input.Key.Escape) ed.Text = p.Name; Done(); } };
                nameHost.Content = ed; ed.Focus(); ed.SelectAll();
            };
            var info = new TextBlock { Text = PadModelOf(p.Key, p.Driver), FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, ToolTip = "Identifiant USB " + p.Key + " · " + p.Driver };
            mid.Children.Add(nameHost);          // seulement le nom de la manette
            nameHost.ToolTip = info.ToolTip;
            var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                Background = on ? new SolidColorBrush(Color.FromArgb(0x40, 90, 220, 140)) : new SolidColorBrush(Color.FromArgb(0x30, 160, 160, 170)) };
            pill.Child = new TextBlock { Text = on ? "● Connectée" : "○ Absente", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = on ? new SolidColorBrush(Color.FromRgb(110, 235, 160)) : Res("MutedBrush") };
            var del = new Button { Content = "✖", Padding = new Thickness(10, 4, 10, 4), ToolTip = "Retirer cette manette de la liste", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            del.Click += (_, _) => { cfg.Pads.Remove(p); cfg.Save(); BuildPadRegs(); };
            Grid.SetColumn(mid, 1); Grid.SetColumn(pill, 2); Grid.SetColumn(del, 3);
            row.Children.Add(icon); row.Children.Add(mid); row.Children.Add(pill); row.Children.Add(del);
            card.Child = row;
            PadRegPanel.Children.Add(card);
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
                    sb.AppendLine("   HID : " + t.Substring(a) + (ShieldBridge.IsShieldPath(t) ? "   ← NVIDIA" : ""));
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
        string btDump = "(lecture en cours…)";
        _ = Task.Run(async () =>
        {
            try
            {
                var sel = Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected);
                var devs = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(sel, new[] { "System.Devices.Aep.DeviceAddress" });
                var lines = devs.Select(d => "   " + d.Name + " · " + (d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var ad) ? ad : "?") + " · " + d.Id).ToList();
                btDump = lines.Count == 0 ? "   (aucun)" : string.Join("\n", lines);
            }
            catch (Exception ex) { btDump = "   (lecture impossible : " + ex.Message + ")"; }
        });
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
                    string name = joyGetDevCapsW((UIntPtr)id, out var caps, (uint)Marshal.SizeOf<JoyCapsW>()) == 0 ? $"{caps.Name} ({caps.Mid:X4}:{caps.Pid:X4}) clé {caps.RegKey}" : "?";
                    sb.AppendLine($"Joystick Windows #{id} {name}\n   boutons : {(ji.Buttons == 0 ? "aucun" : PadBtnNames(ji.Buttons & 0xFFFFFFF))}   croix(POV) : {(ji.POV == 0xFFFF || ji.POV == 0xFFFFFFFF ? "-" : (ji.POV / 100).ToString() + "°")}\n   axes X {ji.X}  Y {ji.Y}  Z {ji.Z}  R {ji.R}  U {ji.U}  V {ji.V}");
                }
                catch (Exception ex) { sb.AppendLine("Erreur : " + ex.Message); break; }
            }
            { var rawTxt = RawPad.Describe(); if (rawTxt != null) { any = true; sb.AppendLine(rawTxt); } }
            { var hint8 = RawPad.HintNonXInput(); if (hint8 != null) sb.AppendLine("\n⚠ " + hint8); }
            if (!any) sb.AppendLine("Aucune manette détectée par Windows.\nVérifie : récepteur USB bien branché, manette allumée, piles, et essaie un autre port USB.");
            sb.AppendLine("\nAppareils HID vus par Windows :"); sb.Append(HidDevicesText());
            sb.AppendLine("\nAppareils Bluetooth connectés (nom · adresse · identifiant) :"); sb.AppendLine(btDump);
            tb.Text = sb.ToString();
        };
        win.Closed += (_, _) => timer.Stop();
        timer.Start(); win.Show();
    }
}
