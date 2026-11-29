using System.Runtime.InteropServices;
using System.Threading;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace RAWGame;

/// <summary>
/// Manette NVIDIA SHIELD : Windows la voit comme un joystick HID, pas comme une manette Xbox. Sanctuary la lit et la présente
/// comme une manette Xbox 360 virtuelle (ViGEmBus) : elle marche alors partout (Big Picture, ouverture, jeux).
/// </summary>
static class ShieldBridge
{
    [StructLayout(LayoutKind.Sequential)] struct JoyEx { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, POV, Res1, Res2; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort Mid, Pid; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint A1, A2, A3, A4, A5, A6, A7, A8, A9, A10, A11, A12, A13, A14, A15, A16, A17, A18, A19;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string OemVxD;
    }
    [DllImport("winmm.dll")] static extern uint joyGetPosEx(uint id, ref JoyEx info);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint joyGetDevCapsW(UIntPtr id, out Caps caps, uint size);

    static ViGEmClient client; static IXbox360Controller pad; static Thread loop; static volatile bool stop;
    public static bool Active { get; private set; }

    public static bool BusInstalled()
    {
        try { return Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus") != null; } catch { return false; }
    }

    /// <summary>Numéro Windows (joystick) de la manette SHIELD branchée, ou -1.</summary>
    public static int FindShield()
    {
        for (uint id = 0; id < 16; id++)
        {
            try
            {
                var ji = new JoyEx { Size = (uint)Marshal.SizeOf<JoyEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) continue;
                if (joyGetDevCapsW((UIntPtr)id, out var c, (uint)Marshal.SizeOf<Caps>()) != 0) continue;
                string nm = (c.Name ?? "").ToUpperInvariant();
                if (c.Mid == 0x0955 || nm.Contains("NVIDIA") || nm.Contains("SHIELD")) return (int)id;
            }
            catch { }
        }
        return -1;
    }

    // ---------- lecture directe HID (Windows ne la présente pas comme joystick classique) ----------
    [StructLayout(LayoutKind.Sequential)] struct RawList { public IntPtr Handle; public uint Type; }
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceList([Out] RawList[] l, ref uint n, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfoW(IntPtr dev, uint cmd, System.Text.StringBuilder data, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(IntPtr h, byte[] buf, uint len, out uint read, IntPtr ov);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(IntPtr h, IntPtr ov);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr pre);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pre);
    [StructLayout(LayoutKind.Sequential)] struct HidCaps { public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved; public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices, NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices; }
    [StructLayout(LayoutKind.Sequential)] struct HidValueCaps
    {
        public ushort UsagePage; public byte ReportID, IsAlias; public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute, HasNull, Reserved; public ushort BitSize, ReportCount;
        public ushort R1, R2, R3, R4, R5; public uint UnitsExp, Units; public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }
    [StructLayout(LayoutKind.Sequential)] struct HidBtnCaps
    {
        public ushort UsagePage; public byte ReportID, IsAlias; public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute; public uint R1, R2, R3, R4, R5, R6, R7, R8, R9, R10;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }
    [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int type, [Out] HidBtnCaps[] caps, ref ushort len, IntPtr pre);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pre, out HidCaps caps);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, [Out] HidValueCaps[] caps, ref ushort len, IntPtr pre);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint len, IntPtr pre, byte[] report, uint reportLen);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr pre, byte[] report, uint reportLen);

    // correspondance bouton SHIELD (numéro HID) → A, B, X, Y, LB, RB, Vue, Menu, L3, R3 ; réglable par la calibration
    public static int[] Map = { 1, 2, 4, 5, 7, 8, 11, 12, 14, 15 };      // défaut : disposition « Android » de la SHIELD
    public static volatile int LastPressed, PressSeq;
    static string MapFile => System.IO.Path.Combine(Paths.Data, "shield_map.txt");
    public static void LoadMap()
    {
        try
        {
            if (!System.IO.File.Exists(MapFile)) return;
            var a = System.IO.File.ReadAllText(MapFile).Split(',').Select(x => int.Parse(x.Trim())).ToArray();
            if (a.Length == 10 && a.All(x => x >= 1 && x <= 99)) Map = a;
        }
        catch { }
    }
    /// <summary>Numéro (interne) du bouton NVIDIA du centre dans le rapport principal de la manette ; réglable depuis Paramètres > Overlay.</summary>
    public static int GuideRaw = 0;      // 0 = non défini : aucun bouton n'ouvre l'overlay tant que tu n'as pas choisi le bouton
    static string GuideFile => System.IO.Path.Combine(Paths.Data, "shield_guide.txt");
    public static void LoadGuide() { try { if (System.IO.File.Exists(GuideFile) && int.TryParse(System.IO.File.ReadAllText(GuideFile).Trim(), out var g) && g >= 1 && g <= 99) GuideRaw = g; } catch { } }
    public static void SaveGuide(int g) { GuideRaw = g; try { System.IO.File.WriteAllText(GuideFile, g.ToString()); } catch { } }
    public static void SaveMap() { try { System.IO.File.WriteAllText(MapFile, string.Join(",", Map)); } catch { } }
    public static void ResetMap() { Map = new[] { 1, 2, 4, 5, 7, 8, 11, 12, 14, 15 }; try { System.IO.File.Delete(MapFile); } catch { } }

    // dernier état lu (format manette Xbox) : sert au Big Picture même sans ViGEmBus
    static volatile ushort PubButtons; static short PubLX, PubLY, PubRX, PubRY; static byte PubLT, PubRT; static long PubTick;
    public static bool TryGetState(out ushort buttons, out byte lt, out byte rt, out short lx, out short ly, out short rx, out short ry)
    {
        buttons = PubButtons; lt = PubLT; rt = PubRT; lx = PubLX; ly = PubLY; rx = PubRX; ry = PubRY;
        return Active && Environment.TickCount64 - PubTick < 1500;
    }

    /// <summary>Chemin HID d'une manette NVIDIA (VID 0955) : en USB « VID_0955 », en Bluetooth « VID&00020955 » (ou 0001).</summary>
    public static bool IsShieldPath(string p) => p != null && System.Text.RegularExpressions.Regex.IsMatch(p, @"VID[_&](?:000[12])?0955", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Bouton Guide de la SHIELD (lu en direct, sert aussi sans ViGEmBus).</summary>
    static volatile bool hidGuide;
    public static volatile bool RawGuide;                       // bouton NVIDIA lu par « Raw Input » (appareil secondaire de la manette)
    public static bool GuideDown => hidGuide || RawGuide;      // bouton défini par toi, ou « Accueil » NVIDIA vu par Raw Input
    /// <summary>Dernier message d'un appareil HID secondaire de la manette (pour le diagnostic).</summary>
    public static string RawLast = "(aucun)";

    // ---------- bouton NVIDIA : sur la SHIELD, il passe par un appareil HID « secondaire » (commandes multimédia) ----------
    [StructLayout(LayoutKind.Sequential)] struct RawDev { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices([In] RawDev[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint headerSize);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] static extern uint GetRawInputDeviceInfoBytes(IntPtr dev, uint cmd, byte[] data, ref uint size);
    static readonly Dictionary<IntPtr, int> rawPageOf = new();
    static System.Windows.Interop.HwndSource rawSrc;
    static readonly Dictionary<IntPtr, bool> rawIsShield = new();

    /// <summary>À appeler une fois, depuis le thread de l'interface : crée une fenêtre invisible qui reçoit les commandes multimédia des appareils NVIDIA.</summary>
    public static void StartRaw()
    {
        if (rawSrc != null) return;
        try
        {
            var p = new System.Windows.Interop.HwndSourceParameters("SanctuaryShieldRaw") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 };      // fenêtre « message seulement »
            rawSrc = new System.Windows.Interop.HwndSource(p);
            rawSrc.AddHook(RawHook);
            var d = new[]
            {
                new RawDev { UsagePage = 0x0C, Usage = 0x00, Flags = 0x120, Target = rawSrc.Handle },      // commandes multimédia (Accueil, Retour…)
                new RawDev { UsagePage = 0x01, Usage = 0x80, Flags = 0x100, Target = rawSrc.Handle },      // contrôles système
                new RawDev { UsagePage = 0xFF00, Usage = 0x00, Flags = 0x120, Target = rawSrc.Handle },     // page propriétaire NVIDIA (si présente)
                new RawDev { UsagePage = 0x01, Usage = 0x06, Flags = 0x100, Target = rawSrc.Handle },      // clavier (journal uniquement, si la manette en expose un)
            };
            foreach (var one in d) RegisterRawInputDevices(new[] { one }, 1, (uint)Marshal.SizeOf<RawDev>());
        }
        catch { }
    }

    static IntPtr RawHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x00FF) return IntPtr.Zero;      // WM_INPUT
        try
        {
            uint size = 0; uint head = (uint)(IntPtr.Size == 8 ? 24 : 16);
            GetRawInputData(lParam, 0x10000003, null, ref size, head);
            if (size == 0 || size > 4096) return IntPtr.Zero;
            var buf = new byte[size];
            if (GetRawInputData(lParam, 0x10000003, buf, ref size, head) == uint.MaxValue) return IntPtr.Zero;
            uint type = BitConverter.ToUInt32(buf, 0);
            IntPtr dev = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(buf, 8) : (IntPtr)BitConverter.ToInt32(buf, 8);
            if (type != 2 && type != 1) return IntPtr.Zero;
            if (!rawIsShield.TryGetValue(dev, out bool shield))
            {
                uint len = 1024; var nm = new System.Text.StringBuilder(1024);
                shield = GetRawInputDeviceInfoW(dev, 0x20000007, nm, ref len) != uint.MaxValue && IsShieldPath(nm.ToString());
                rawIsShield[dev] = shield;
            }
            if (!shield) return IntPtr.Zero;
            if (type == 1)
            {
                ushort fl = BitConverter.ToUInt16(buf, (int)head + 2), vk = BitConverter.ToUInt16(buf, (int)head + 6);
                RawLast = "clavier touche " + vk + ((fl & 1) == 0 ? " appui" : " relâché");      // journal seulement
                return IntPtr.Zero;
            }
            if (!rawPageOf.TryGetValue(dev, out int pg))
            {
                var inf = new byte[64]; uint isz = 64; pg = 0;
                if (GetRawInputDeviceInfoBytes(dev, 0x2000000b, inf, ref isz) != uint.MaxValue) pg = BitConverter.ToUInt16(inf, 20) * 65536 + BitConverter.ToUInt16(inf, 22);
                rawPageOf[dev] = pg;
            }
            if (pg == 0x10005 || pg == 0x10004) return IntPtr.Zero;      // la manette elle-même : gérée par la lecture directe
            int off = (int)head; uint hidSize = BitConverter.ToUInt32(buf, off), count = BitConverter.ToUInt32(buf, off + 4);
            if (hidSize == 0 || count == 0) return IntPtr.Zero;
            int data = off + 8; bool down = false;
            for (int i = 1; i < hidSize && data + i < buf.Length; i++) if (buf[data + i] != 0) down = true;      // octet 0 = numéro de rapport
            if (hidSize == 1 && buf[data] != 0) down = true;
            bool home = false;      // « AC Home » (0x0223) = bouton NVIDIA ; « AC Back » (0x0224) est le bouton Retour : ignoré
            if (down) for (int i = 1; i + 1 < hidSize && data + i + 1 < buf.Length; i++) if (buf[data + i] == 0x23 && buf[data + i + 1] == 0x02) { home = true; break; }
            RawGuide = home;
            RawLast = (down ? "appui " : "relâché ") + "[page " + (pg >> 16).ToString("X") + "/" + (pg & 0xFFFF).ToString("X") + "] " + BitConverter.ToString(buf, data, (int)Math.Min(hidSize, 8));
        }
        catch { }
        return IntPtr.Zero;
    }

    static IntPtr hidHandle = new IntPtr(-1);
    public static string HidPath { get; private set; }

    /// <summary>Chemin HID de la manette NVIDIA (VID 0955, page « jeu » : manette ou joystick), ou null.</summary>
    static string FindHidShield()
    {
        try
        {
            uint n = 0; uint sz = (uint)Marshal.SizeOf<RawList>();
            GetRawInputDeviceList(null, ref n, sz);
            var l = new RawList[n];
            if (n == 0 || GetRawInputDeviceList(l, ref n, sz) == uint.MaxValue) return null;
            foreach (var d in l.Take((int)n).Where(x => x.Type == 2))
            {
                uint len = 1024; var nm = new System.Text.StringBuilder(1024);
                if (GetRawInputDeviceInfoW(d.Handle, 0x20000007, nm, ref len) == uint.MaxValue) continue;
                var path = nm.ToString();
                if (!IsShieldPath(path)) continue;
                var h = CreateFileW(path, 0x80000000 | 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h == new IntPtr(-1)) h = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h == new IntPtr(-1)) continue;
                bool ok = false;
                if (HidD_GetPreparsedData(h, out var pre))
                {
                    if (HidP_GetCaps(pre, out var caps) == 0x110000 && caps.UsagePage == 1 && (caps.Usage == 4 || caps.Usage == 5) && caps.InputReportByteLength > 0) ok = true;
                    HidD_FreePreparsedData(pre);
                }
                CloseHandle(h);
                if (ok) return path;
            }
        }
        catch { }
        return null;
    }

    static (bool Ok, string Message) StartHid()
    {
        var path = FindHidShield(); if (path == null) return (false, "");
        var h = CreateFileW(path, 0x80000000 | 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) h = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return (false, "Manette SHIELD : accès refusé (erreur " + Marshal.GetLastWin32Error() + ").");
        hidHandle = h; HidPath = path;
        string note = "";
        try
        {
            if (!BusInstalled()) throw new Exception("ViGEmBus absent");
            client = new ViGEmClient();
            pad = client.CreateXbox360Controller();
            pad.AutoSubmitReport = false;
            pad.Connect();
        }
        catch (Exception ex)
        {
            try { pad?.Disconnect(); } catch { }
            try { client?.Dispose(); } catch { }
            pad = null; client = null; note = " (manette Xbox virtuelle indisponible : " + ex.Message + " ; la manette reste utilisable dans Sanctuary)";
        }
        stop = false;
        loop = new Thread(() => HidLoop(h)) { IsBackground = true, Name = "ShieldBridgeHid" };
        loop.Start();
        Active = true;
        return (true, pad != null ? "Manette SHIELD (lecture directe) → manette Xbox virtuelle active." : "Manette SHIELD lue directement" + note);
    }

    static void HidLoop(IntPtr h)
    {
        IntPtr pre = IntPtr.Zero;
        try
        {
            if (!HidD_GetPreparsedData(h, out pre)) return;
            HidP_GetCaps(pre, out var caps);
            ushort nv = caps.NumberInputValueCaps; var vc = new HidValueCaps[Math.Max((int)nv, 1)];
            HidP_GetValueCaps(0, vc, ref nv, pre);
            var rng = new Dictionary<(ushort, ushort), (int Min, int Max, int Bits)>();
            for (int i = 0; i < nv; i++)
            {
                if (vc[i].IsRange != 0) for (ushort u = vc[i].UsageMin; u <= vc[i].UsageMax && u < vc[i].UsageMin + 16; u++) rng[(vc[i].UsagePage, u)] = (vc[i].LogicalMin, vc[i].LogicalMax, vc[i].BitSize);
                else rng[(vc[i].UsagePage, vc[i].UsageMin)] = (vc[i].LogicalMin, vc[i].LogicalMax, vc[i].BitSize);
            }
            double Val(ushort page, ushort usage, byte[] rep, uint len, out bool has)
            {
                has = false;
                if (!rng.TryGetValue((page, usage), out var r)) return 0;
                if (HidP_GetUsageValue(0, page, 0, usage, out uint v, pre, rep, len) != 0x110000) return 0;
                if (r.Max <= r.Min) return 0;
                has = true;
                long vv = v;      // axe signé (ex. -128..127) : le « zéro » du stick n'est pas au milieu des valeurs brutes
                if (r.Min < 0 && r.Bits > 0 && r.Bits < 32 && (v & (1u << (r.Bits - 1))) != 0) vv = (long)v - (1L << r.Bits);
                return Math.Clamp((vv - r.Min) / (double)(r.Max - r.Min), 0, 1);
            }
            short Ax(byte[] rep, ushort page, ushort usage, bool invert)
            {
                double v = Val(page, usage, rep, (uint)rep.Length, out bool has);
                if (!has) return 0;      // axe absent : centre (avant, il valait « plein haut » et la souris partait seule)
                short a = Axis(v, invert);
                return Math.Abs((int)a) < 2500 ? (short)0 : a;
            }
            short Axis(double v, bool invert) { int a = (int)((v - 0.5) * 65534); if (invert) a = -a; return (short)Math.Clamp(a, -32767, 32767); }
            // tous les boutons du descripteur, quelle que soit leur page (jeu, bureau, grand public : Démarrer, Retour, Accueil…)
            ushort nb = caps.NumberInputButtonCaps; var bc = new HidBtnCaps[Math.Max((int)nb, 1)];
            HidP_GetButtonCaps(0, bc, ref nb, pre);
            var pages = new List<ushort>(); for (int i = 0; i < nb; i++) if (!pages.Contains(bc[i].UsagePage)) pages.Add(bc[i].UsagePage);
            if (!pages.Contains((ushort)9)) pages.Add(9);
            var ids = new Dictionary<(ushort, ushort), int>(); int nextId = 40;
            int IdOf(ushort page, ushort usage)
            {
                if (page == 9 && usage >= 1 && usage <= 39) return usage;
                if (ids.TryGetValue((page, usage), out var id)) return id;
                if (nextId >= 99) return 0;
                ids[(page, usage)] = nextId; return nextId++;
            }
            var buf = new byte[caps.InputReportByteLength]; var usages = new ushort[48]; bool[] prevRaw = new bool[100];
            LoadMap(); LoadGuide();
            while (!stop)
            {
                if (!ReadFile(h, buf, (uint)buf.Length, out uint got, IntPtr.Zero) || got == 0) break;
                var p = pad;
                uint ul = (uint)usages.Length; Array.Clear(usages);
                bool[] raw = new bool[100];
                foreach (var pg in pages)
                {
                    ul = (uint)usages.Length;
                    if (HidP_GetUsages(0, pg, 0, usages, ref ul, pre, buf, (uint)buf.Length) != 0x110000) continue;
                    for (int i = 0; i < ul; i++) { int id = IdOf(pg, usages[i]); if (id <= 0) continue; if (!prevRaw[id]) { LastPressed = id; PressSeq++; } raw[id] = true; }
                }
                prevRaw = raw;
                var m = Map; bool[] b = new bool[11]; for (int k = 0; k < 10; k++) b[k + 1] = raw[m[k]];
                // b[1..10] = A, B, X, Y, LB, RB, Vue, Menu, L3, R3 (après correspondance Map)
                p?.SetButtonState(Xbox360Button.A, b[1]); p?.SetButtonState(Xbox360Button.B, b[2]); p?.SetButtonState(Xbox360Button.X, b[3]); p?.SetButtonState(Xbox360Button.Y, b[4]);
                p?.SetButtonState(Xbox360Button.LeftShoulder, b[5]); p?.SetButtonState(Xbox360Button.RightShoulder, b[6]);
                p?.SetButtonState(Xbox360Button.Back, b[7]); p?.SetButtonState(Xbox360Button.Start, b[8]);
                // bouton Xbox / Guide (ouvre l'overlay : pause, succès…) : bouton NVIDIA du centre uniquement ; Back et Start vont au jeu
                bool guide = raw[GuideRaw]; hidGuide = guide; p?.SetButtonState(Xbox360Button.Guide, guide);
                p?.SetButtonState(Xbox360Button.LeftThumb, b[9]); p?.SetButtonState(Xbox360Button.RightThumb, b[10]);
                double hat = Val(1, 0x39, buf, (uint)buf.Length, out bool hasHat);
                int hv = -1; if (hasHat && rng.TryGetValue((1, 0x39), out var hr)) { HidP_GetUsageValue(0, 1, 0, 0x39, out uint hraw, pre, buf, (uint)buf.Length); int idx = (int)hraw - hr.Min; if (idx >= 0 && idx <= hr.Max - hr.Min) hv = idx; }
                p?.SetButtonState(Xbox360Button.Up, hv == 0 || hv == 1 || hv == 7); p?.SetButtonState(Xbox360Button.Right, hv >= 1 && hv <= 3);
                p?.SetButtonState(Xbox360Button.Down, hv >= 3 && hv <= 5); p?.SetButtonState(Xbox360Button.Left, hv >= 5 && hv <= 7);
                p?.SetAxisValue(Xbox360Axis.LeftThumbX, Ax(buf, 1, 0x30, false));
                p?.SetAxisValue(Xbox360Axis.LeftThumbY, Ax(buf, 1, 0x31, true));
                p?.SetAxisValue(Xbox360Axis.RightThumbX, Ax(buf, 1, 0x32, false));
                p?.SetAxisValue(Xbox360Axis.RightThumbY, Ax(buf, 1, 0x35, true));
                double lt = Val(2, 0xC5, buf, (uint)buf.Length, out bool hl), rt = Val(2, 0xC4, buf, (uint)buf.Length, out bool hr2);
                if (!hl) lt = Val(1, 0x33, buf, (uint)buf.Length, out _); if (!hr2) rt = Val(1, 0x34, buf, (uint)buf.Length, out _);      // repli : gâchettes sur Rx / Ry
                p?.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)(lt * 255)); p?.SetSliderValue(Xbox360Slider.RightTrigger, (byte)(rt * 255));
                {
                    ushort xb = 0;
                    if (hv == 0 || hv == 1 || hv == 7) xb |= 0x1; if (hv >= 3 && hv <= 5) xb |= 0x2; if (hv >= 5 && hv <= 7) xb |= 0x4; if (hv >= 1 && hv <= 3) xb |= 0x8;
                    if (b[8]) xb |= 0x10; if (b[7]) xb |= 0x20; if (b[9]) xb |= 0x40; if (b[10]) xb |= 0x80; if (b[5]) xb |= 0x100; if (b[6]) xb |= 0x200;
                    if (b[1]) xb |= 0x1000; if (b[2]) xb |= 0x2000; if (b[3]) xb |= 0x4000; if (b[4]) xb |= 0x8000;
                    PubButtons = xb; PubLX = Ax(buf, 1, 0x30, false); PubLY = Ax(buf, 1, 0x31, true);
                    PubRX = Ax(buf, 1, 0x32, false); PubRY = Ax(buf, 1, 0x35, true);
                    PubLT = (byte)(lt * 255); PubRT = (byte)(rt * 255); PubTick = Environment.TickCount64;
                }
                p?.SubmitReport();
            }
        }
        catch { }
        finally { if (pre != IntPtr.Zero) HidD_FreePreparsedData(pre); Active = false; }
    }

    public static (bool Ok, string Message) Start()
    {
        try
        {
            if (Active) return (true, "");
            if (pad != null || client != null) Stop();      // restes d'une session précédente (manette éteinte puis rallumée)
            int id = FindShield(); if (id < 0) return StartHid();
            if (!BusInstalled()) return (false, "ViGEmBus n'est pas installé (il s'installe avec DS4Windows dans Paramètres).");
            client = new ViGEmClient();
            pad = client.CreateXbox360Controller();
            pad.AutoSubmitReport = false;
            pad.Connect();
            stop = false;
            uint jid = (uint)id;
            loop = new Thread(() => Loop(jid)) { IsBackground = true, Name = "ShieldBridge" };
            loop.Start();
            Active = true;
            return (true, "Manette SHIELD → manette Xbox virtuelle active.");
        }
        catch (Exception ex) { try { Stop(); } catch { } return (false, "Manette SHIELD : " + ex.Message); }
    }

    public static void Stop()
    {
        stop = true; Active = false;
        try { if (hidHandle != new IntPtr(-1)) { CancelIoEx(hidHandle, IntPtr.Zero); } } catch { }
        try { loop?.Join(300); } catch { }
        try { pad?.Disconnect(); } catch { }
        try { client?.Dispose(); } catch { }
        try { if (hidHandle != new IntPtr(-1)) { CloseHandle(hidHandle); hidHandle = new IntPtr(-1); } } catch { }
        pad = null; client = null; loop = null;
    }

    static void Loop(uint id)
    {
        int miss = 0;
        while (!stop)
        {
            try
            {
                var ji = new JoyEx { Size = (uint)Marshal.SizeOf<JoyEx>(), Flags = 0xFF };
                if (joyGetPosEx(id, ref ji) != 0) { if (++miss > 100) break; Thread.Sleep(20); continue; }   // manette éteinte : on s'arrête, le sondage la relancera
                miss = 0;
                uint bt = ji.Buttons;
                var p = pad; if (p == null) break;
                p.SetButtonState(Xbox360Button.A, (bt & 1) != 0); p.SetButtonState(Xbox360Button.B, (bt & 2) != 0);
                p.SetButtonState(Xbox360Button.X, (bt & 8) != 0); p.SetButtonState(Xbox360Button.Y, (bt & 16) != 0);
                p.SetButtonState(Xbox360Button.LeftShoulder, (bt & 64) != 0); p.SetButtonState(Xbox360Button.RightShoulder, (bt & 128) != 0);
                p.SetButtonState(Xbox360Button.Back, (bt & 1024) != 0); p.SetButtonState(Xbox360Button.Start, (bt & 2048) != 0); p.SetButtonState(Xbox360Button.Guide, (bt & 4096) != 0);
                p.SetButtonState(Xbox360Button.LeftThumb, (bt & 8192) != 0); p.SetButtonState(Xbox360Button.RightThumb, (bt & 16384) != 0);
                uint pov = ji.POV & 0xFFFF; bool hasPov = pov != 0xFFFF && pov <= 36000;
                p.SetButtonState(Xbox360Button.Up, hasPov && (pov >= 31500 || pov <= 4500));
                p.SetButtonState(Xbox360Button.Right, hasPov && pov >= 4500 && pov <= 13500);
                p.SetButtonState(Xbox360Button.Down, hasPov && pov >= 13500 && pov <= 22500);
                p.SetButtonState(Xbox360Button.Left, hasPov && pov >= 22500 && pov <= 31500);
                p.SetAxisValue(Xbox360Axis.LeftThumbX, (short)Math.Clamp((int)ji.X - 32767, -32767, 32767));
                p.SetAxisValue(Xbox360Axis.LeftThumbY, (short)Math.Clamp(32767 - (int)ji.Y, -32767, 32767));
                p.SetAxisValue(Xbox360Axis.RightThumbX, (short)Math.Clamp((int)ji.Z - 32767, -32767, 32767));
                p.SetAxisValue(Xbox360Axis.RightThumbY, (short)Math.Clamp(32767 - (int)ji.R, -32767, 32767));
                p.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)(ji.U > 50000 ? 255 : 0));
                p.SetSliderValue(Xbox360Slider.RightTrigger, (byte)(ji.V > 50000 ? 255 : 0));
                p.SubmitReport();
            }
            catch { }
            Thread.Sleep(8);
        }
        Active = false;
    }
}
