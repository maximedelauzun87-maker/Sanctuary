using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RAWGame;

/// <summary>Lecture directe d'une Wiimote appairée en Bluetooth (HID) : sert à naviguer dans Sanctuary et le Big Picture.
/// Boutons rendus au format XInput : croix, A, B, 1 (= X), 2 (= Y), + (= Menu), − (= Vue). Accueil ouvre / ferme le Big Picture.</summary>
public static class WiimotePad
{
    const ushort Up = 0x1, Down = 0x2, Left = 0x4, Right = 0x8, Menu = 0x10, View = 0x20, BtnA = 0x1000, BtnB = 0x2000, BtnX = 0x4000, BtnY = 0x8000;
    static volatile int buttons; static volatile bool home, connected;
    static Thread th; static volatile bool stop;
    public static bool Connected => connected;
    /// <summary>Dernier message de diagnostic (appareils Nintendo vus par Windows, erreur d'ouverture) ; écrit dans le Journal quand il change.</summary>
    public static volatile string Diag = "";
    /// <summary>Levé dès l'appui sur Accueil (sur le fil de lecture) : un appui très court n'est plus manqué.</summary>
    public static event Action HomeDown;
    /// <summary>Bouton qui ouvre l'overlay pendant un jeu : home, 1, 2, plus, minus (réglé dans Paramètres).</summary>
    public static volatile string OverlayBtn = "home";
    public static event Action OverlayDown;          // levé à l'appui sur le bouton choisi (hors Accueil, qui a son propre événement)
    static bool ovBtnPrev, ovFired; static long ovSince;
    static volatile int ovPadMask; static long ovPadTick; static byte lastFeedId;
    public static volatile string OvDiag = "aucun rapport reçu";          // dernier rapport lu pendant un jeu (pour le Journal)
    /// <summary>Boutons de la Wiimote / du Nunchuk pour naviguer dans l'overlay (même pendant un jeu Dolphin, où la Wiimote est lue en lecture seule) : masque façon XInput (croix, A, B, + = Start, − = Back).</summary>
    public static bool TryGetOverlay(out int mask)
    {
        mask = 0;
        if (!dolphinUp) { if (!connected) return false; mask = buttons; return true; }
        if (Environment.TickCount64 - Interlocked.Read(ref ovPadTick) > 4000) return false;
        mask = ovPadMask;
        if (Environment.TickCount64 - Interlocked.Read(ref ovPadTick) > 300) mask &= ~0xF;          // plus aucun rapport depuis 0,3 s : la direction n'est plus tenue (évite une direction « bloquée »)
        return true;
    }
    static volatile int ovSx = -1, ovSy = -1, ovCx = 128, ovCy = 128; static int ovDirKey, ovDirCnt; static volatile bool ovNeedCal;
    /// <summary>À l'ouverture de l'overlay : le stick du Nunchuk au repos devient le centre (certains Nunchuks ne reposent pas sur 128, d'où un déplacement « tout seul »).</summary>
    public static void OverlayCalibrate()
    {
        ovNeedCal = true; ovCx = ovCy = 128; ovDirKey = 0; ovDirCnt = 0;          // le centre est pris sur le tout premier rapport reçu après l'ouverture (la valeur mémorisée avant pouvait être périmée)
    }
    public static string OvCenter => "centre du stick " + ovCx + "," + ovCy;
    static void OverlayPadFeed(byte[] buf, int n)
    {
        byte b1 = buf[1], b2 = buf[2]; int m = 0;
        if ((b1 & 0x08) != 0) m |= Up; if ((b1 & 0x04) != 0) m |= Down; if ((b1 & 0x01) != 0) m |= Left; if ((b1 & 0x02) != 0) m |= Right;
        if ((b1 & 0x10) != 0) m |= Menu; if ((b2 & 0x10) != 0) m |= View;
        if ((b2 & 0x08) != 0) m |= BtnA; if ((b2 & 0x04) != 0) m |= BtnB;
        int off = buf[0] switch { 0x32 => 3, 0x34 => 3, 0x35 => 6, 0x36 => 13, 0x37 => 16, _ => -1 };          // début des octets de l'extension selon le type de rapport choisi par Dolphin
        if (off >= 0 && n >= off + 6)
        {
            int sx = buf[off], sy = buf[off + 1], nb = buf[off + 5];
            if (sx >= 10 && sx <= 245 && sy >= 10 && sy <= 245)          // Nunchuk branché (valeurs vraisemblables : 0 ou 255 = octets mal alignés ou extension absente, jamais une direction) : stick = croix, Z = A, C = B
            {
                ovSx = sx; ovSy = sy;
                if (ovNeedCal) { ovNeedCal = false; ovCx = sx; ovCy = sy; ovDirKey = 0; ovDirCnt = 0; }
                int dm = 0;          // seuils proportionnels à la course restante de chaque côté du centre (un Nunchuk au repos vers 200,190 reste utilisable dans les 4 sens)
                int tHx = Math.Max(18, (228 - ovCx) / 2), tLx = Math.Max(18, (ovCx - 28) / 2), tHy = Math.Max(18, (228 - ovCy) / 2), tLy = Math.Max(18, (ovCy - 28) / 2);
                if (sx < ovCx - tLx) dm |= Left; else if (sx > ovCx + tHx) dm |= Right;
                if (sy > ovCy + tHy) dm |= Up; else if (sy < ovCy - tLy) dm |= Down;
                if (dm != 0 && dm == ovDirKey) ovDirCnt++; else { ovDirKey = dm; ovDirCnt = dm != 0 ? 1 : 0; }
                // Pendant un jeu Dolphin, les octets du Nunchuk arrivent chiffrés (repos mesuré à 200,7 / 201,191 selon les sessions) : le stick et Z/C ne sont pas fiables.
                // Ils restent lus pour la ligne de diagnostic seulement ; l'overlay se pilote avec la croix de la Wiimote, A et B.
            }
        }
        OvDiag = "rapport 0x" + buf[0].ToString("X2") + " · boutons " + b1.ToString("X2") + "/" + b2.ToString("X2") + (off >= 0 && n >= off + 6 ? " · extension " + buf[off] + "," + buf[off + 1] + " / " + buf[off + 5] : " · sans extension lisible");
        ovPadMask = m; Interlocked.Exchange(ref ovPadTick, Environment.TickCount64);
        if (buf[0] != lastFeedId) { lastFeedId = buf[0]; Diag = "Wiimote pendant le jeu : rapport 0x" + buf[0].ToString("X2") + (off >= 0 ? " (extension lue à partir de l'octet " + off + ")" : " (sans extension : le stick du Nunchuk ne peut pas être lu)"); }          // diagnostic : visible dans le Journal
    }
    /// <summary>Bouton ou combinaison choisi pour l'overlay : appelé pour chaque rapport de boutons, même pendant un jeu (Dolphin pilote alors la Wiimote).</summary>
    static void OverlayTick(byte b1, byte b2)
    {
        bool k1 = (b2 & 0x02) != 0, k2 = (b2 & 0x01) != 0, pl = (b1 & 0x10) != 0, mi = (b2 & 0x10) != 0;          // boutons 1, 2, + et −
        string ob = OverlayBtn; bool combo = ob.Contains('+') && ob != "plus";
        bool ovNow = ob switch { "1" => k1, "2" => k2, "plus" => pl, "minus" => mi, "1+2" => k1 && k2, "plus+1" => pl && k1, "plus+2" => pl && k2, "minus+1" => mi && k1, "minus+2" => mi && k2, _ => false };
        if (!ovNow) { ovFired = false; ovSince = 0; }
        else if (!ovFired)
        {
            if (!combo) { ovFired = true; try { OverlayDown?.Invoke(); } catch { } }
            else if (ovSince == 0) ovSince = Environment.TickCount64;
            else if (Environment.TickCount64 - ovSince >= 500) { ovFired = true; try { OverlayDown?.Invoke(); } catch { } }          // combinaison tenue une demi-seconde : pas d'appel par erreur en jouant
        }
        ovBtnPrev = ovNow;
    }
    static volatile bool nunchuk, zHeld, wiiA;
    static volatile int deskBtns, stickRx = 128, stickRy = 128;
    /// <summary>Pour piloter la souris de Windows : boutons sans la croix fictive du stick, et stick du Nunchuk analogique (±32767 façon XInput).</summary>
    public static bool TryGetDesk(out ushort b, out short lx, out short ly)
    {
        b = (ushort)deskBtns; lx = ly = 0;
        if (!connected) return false;
        if (nunchuk) { lx = (short)Math.Clamp((stickRx - 128) * 256, -32767, 32767); ly = (short)Math.Clamp((stickRy - 128) * 256, -32767, 32767); }
        return true;
    }
    /// <summary>Un Nunchuk est branché sur la Wiimote.</summary>
    public static bool Nunchuk => connected && nunchuk;
    /// <summary>Bouton Z du Nunchuk enfoncé (compte comme A).</summary>
    public static bool ZHeld => zHeld;
    /// <summary>Bouton A de la Wiimote elle-même (clic du pointeur).</summary>
    public static bool WiimoteA => wiiA;

    static void InitExtension(SafeFileHandle h)
    {
        try
        {
            WriteMem(h, 0xA400F0, 0x55); WriteMem(h, 0xA400FB, 0x00);          // extension non chiffrée
            var m = new byte[22]; m[0] = 0x12; m[1] = 0x04; m[2] = 0x37; Out(h, m);
        }
        catch { }
    }

    // pointeur infrarouge (barre de capteur) : position normalisée 0..1 à l'écran, valable ~0,5 s après la dernière détection
    static volatile int ptrX = -1, ptrY = -1; static long ptrTick;
    /// <summary>Vrai si la Wiimote voit la barre de capteur : nx, ny = position visée (0..1).</summary>
    public static bool TryPointer(out double nx, out double ny)
    {
        nx = ptrX / 1000.0; ny = ptrY / 1000.0;
        return connected && ptrX >= 0 && Environment.TickCount64 - Interlocked.Read(ref ptrTick) < 500;
    }
    public static bool PointerActive => connected && ptrX >= 0 && Environment.TickCount64 - Interlocked.Read(ref ptrTick) < 500;

    static void WriteMem(SafeFileHandle h, int addr, params byte[] data)
    {
        var r = new byte[22]; r[0] = 0x16; r[1] = 0x04; r[2] = (byte)(addr >> 16); r[3] = (byte)(addr >> 8); r[4] = (byte)addr; r[5] = (byte)data.Length;
        Array.Copy(data, 0, r, 6, Math.Min(16, data.Length));
        Out(h, r); Thread.Sleep(40);
    }

    /// <summary>Allume la caméra infrarouge de la Wiimote et demande les rapports « boutons + accéléromètre + IR étendu » (0x33).</summary>
    static void EnableIr(SafeFileHandle h)
    {
        try
        {
            var a = new byte[22]; a[0] = 0x13; a[1] = 0x04; Out(h, a); Thread.Sleep(40);
            var b = new byte[22]; b[0] = 0x1A; b[1] = 0x04; Out(h, b); Thread.Sleep(40);
            WriteMem(h, 0xB00030, 0x01);
            WriteMem(h, 0xB00000, 0x02, 0x00, 0x00, 0x71, 0x01, 0x00, 0xAA, 0x00, 0x64);
            WriteMem(h, 0xB0001A, 0x63, 0x03);
            WriteMem(h, 0xB00033, 0x01);          // IR « basic » : 10 octets, laisse la place aux 6 octets du Nunchuk
            WriteMem(h, 0xB00030, 0x08);
            var m = new byte[22]; m[0] = 0x12; m[1] = 0x04; m[2] = 0x37; Out(h, m);       // rapports continus : boutons + accéléromètre + IR + extension (Nunchuk)
            var st = new byte[22]; st[0] = 0x15; Out(h, st);       // état : une extension est-elle branchée ?
        }
        catch { }
    }

    /// <summary>Boutons Wiimote au format XInput ; faux si aucune Wiimote n'est connectée (ou si Dolphin tourne : il la pilote alors lui-même).</summary>
    public static bool TryGet(out ushort b, out bool homePressed)
    {
        b = 0; homePressed = false;
        if (!connected) return false;
        b = (ushort)buttons; homePressed = home;
        return true;
    }

    public static void Start()
    {
        if (th != null) return;
        th = new Thread(Loop) { IsBackground = true, Name = "Wiimote" };
        th.Start();
    }

    // La DolphinBar (mode 4) montre jusqu'à 4 « Wiimotes » à Windows, même vides : on ouvre chaque appareil et celui qui répond le premier est la Wiimote en service.
    static readonly object gate = new(); static object owner; static long lastRx; static volatile bool dolphinUp; static long comboSince;
    /// <summary>+ et − maintenus 1,5 s pendant un jeu : quitter le jeu Wii.</summary>
    public static event Action QuitCombo;
    /// <summary>Renseigné par la fenêtre principale : vrai dès qu'un jeu est lancé depuis Sanctuary (la Wiimote est alors lâchée tout de suite).</summary>
    public static Func<bool> Busy; static readonly HashSet<string> opened = new();

    static void Loop()
    {
        while (!stop)
        {
            try
            {
                dolphinUp = Process.GetProcessesByName("Dolphin").Concat(Process.GetProcessesByName("Cemu")).Any(dp => { try { return dp.MainWindowHandle != IntPtr.Zero; } catch { return false; } }); try { if (!dolphinUp && Busy != null && Busy()) dolphinUp = true; } catch { }      // Dolphin pilote la Wiimote pendant le jeu : Sanctuary la lâche complètement
                foreach (var path in FindWiimotes())
                    {
                        lock (gate) { if (!opened.Add(path)) continue; }
                        var pp = path;
                        new Thread(() => Worker(pp)) { IsBackground = true, Name = "Wiimote HID" }.Start();
                    }
            }
            catch { }
            Thread.Sleep(1000);
        }
    }

    static void Release(object me)
    {
        lock (gate)
        {
            if (owner != me) return;
            owner = null; connected = false; buttons = 0; home = false; nunchuk = false; zHeld = false; wiiA = false;
        }
    }

    static void Worker(string path)
    {
        SafeFileHandle h = null; var me = new object(); bool alive = true;
        try
        {
            h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);        // lecture + écriture, partagé
            if (h.IsInvalid) { Diag = "Wiimote : ouverture impossible (erreur Windows " + Marshal.GetLastWin32Error() + "), chemin " + path; return; }
            using var fs = new FileStream(h, FileAccess.ReadWrite, 22, false);
            var hh = h;
            new Thread(() =>      // demande l'état toutes les secondes tant qu'aucune Wiimote ne répond, puis toutes les 3 s ; sans réponse pendant 6 s : Wiimote perdue
            {
                while (alive && !stop)
                {
                    if (dolphinUp)      // jeu en cours : aucun envoi à la Wiimote (Dolphin la pilote), on écoute seulement + et − pour quitter
                    {
                        Release(me);
                        long cs0 = Interlocked.Read(ref comboSince);
                        if (cs0 > 0 && Environment.TickCount64 - cs0 >= 1500) { Interlocked.Exchange(ref comboSince, -1); try { QuitCombo?.Invoke(); } catch { } }
                        Thread.Sleep(250); continue;
                    }
                    if (Interlocked.Read(ref comboSince) != 0) Interlocked.Exchange(ref comboSince, 0);
                    try { var st = new byte[22]; st[0] = 0x15; Out(hh, st); } catch { }
                    bool mine; lock (gate) mine = owner == me;
                    if (mine && Environment.TickCount64 - Interlocked.Read(ref lastRx) > 6000) Release(me);
                    Thread.Sleep(mine ? 3000 : 1000);
                }
            }) { IsBackground = true, Name = "Wiimote ping" }.Start();
            var buf = new byte[22];
            while (!stop)
            {
                int n = fs.Read(buf, 0, 22);               // bloquant : un rapport à chaque changement de bouton
                if (n < 3) break;
                if (dolphinUp)
                {
                    if (buf[0] >= 0x30 && buf[0] <= 0x3F)
                    {
                        OverlayTick(buf[1], buf[2]); OverlayPadFeed(buf, n);          // overlay Sanctuary : fonctionne aussi pendant un jeu Dolphin (ouverture et navigation)
                        bool hm = (buf[1] & 0x10) != 0 && (buf[2] & 0x10) != 0; long cs1 = Interlocked.Read(ref comboSince);      // + et − ensemble
                        if (hm) { if (cs1 == 0) Interlocked.Exchange(ref comboSince, Environment.TickCount64); } else if (cs1 != 0) Interlocked.Exchange(ref comboSince, 0);
                    }
                    continue;
                }
                bool mine, claimed = false;
                lock (gate)
                {
                    if (owner == null) { owner = me; claimed = true; }
                    mine = owner == me;
                    if (mine) Interlocked.Exchange(ref lastRx, Environment.TickCount64);
                }
                if (claimed)
                {
                    connected = true; ptrX = ptrY = -1; nunchuk = false;
                    Diag = "Wiimote : appareil actif " + path;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { var led = new byte[22]; led[0] = 0x11; led[1] = 0x10; Out(hh, led); } catch { }      // allume la LED 1
                        EnableIr(hh);
                    });
                }
                if (!mine) continue;
                if (buf[0] == 0x20 && n >= 4)          // état : extension branchée / retirée
                {
                    bool ext = (buf[3] & 0x02) != 0;
                    if (ext != nunchuk) { nunchuk = ext; if (ext) InitExtension(h); else { var mm = new byte[22]; mm[0] = 0x12; mm[1] = 0x04; mm[2] = 0x37; Out(h, mm); } }
                    else { var mm = new byte[22]; mm[0] = 0x12; mm[1] = 0x04; mm[2] = 0x37; Out(h, mm); }      // le mode de rapports peut avoir été remis à zéro
                    continue;
                }
                if (buf[0] >= 0x30 && buf[0] <= 0x3F)
                {
                    byte b1 = buf[1], b2 = buf[2]; int m = 0;
                    if ((b1 & 0x08) != 0) m |= Up; if ((b1 & 0x04) != 0) m |= Down; if ((b1 & 0x01) != 0) m |= Left; if ((b1 & 0x02) != 0) m |= Right;
                    if ((b1 & 0x10) != 0) m |= Menu; if ((b2 & 0x10) != 0) m |= View;
                    if ((b2 & 0x08) != 0) m |= BtnA; if ((b2 & 0x04) != 0) m |= BtnB; if ((b2 & 0x02) != 0) m |= BtnX; if ((b2 & 0x01) != 0) m |= BtnY;
                    wiiA = (b2 & 0x08) != 0; bool z = false;
                    if (buf[0] == 0x37 && n >= 22 && nunchuk)          // Nunchuk : stick = croix, Z = A, C = B
                    {
                        int sx = buf[16], sy = buf[17], nb = buf[21];
                        stickRx = sx; stickRy = sy;
                        if ((nb & 0x01) == 0) { m |= BtnA; z = true; }
                        if ((nb & 0x02) == 0) m |= BtnB;
                        deskBtns = m;
                        if (sx < 70) m |= Left; else if (sx > 186) m |= Right;
                        if (sy > 186) m |= Up; else if (sy < 70) m |= Down;
                    }
                    else { deskBtns = m; stickRx = stickRy = 128; }
                    zHeld = z; buttons = m; OverlayTick(b1, b2);
                    { bool hNow = (b2 & 0x80) != 0; if (hNow && !home) { try { HomeDown?.Invoke(); } catch { } } home = hNow; }
                    if (buf[0] == 0x37 && n >= 16)          // IR basic : 2 points par 5 octets (x, y sur 10 bits)
                    {
                        double px = 0, py = 0; int cnt = 0;
                        for (int g = 0; g < 2; g++)
                        {
                            int o = 6 + g * 5; int hi = buf[o + 2];
                            (int x, int y)[] pts = { (buf[o] | ((hi >> 4) & 3) << 8, buf[o + 1] | ((hi >> 6) & 3) << 8), (buf[o + 3] | (hi & 3) << 8, buf[o + 4] | ((hi >> 2) & 3) << 8) };
                            foreach (var (x, y) in pts) { if (x >= 1023 && y >= 1023) continue; if (cnt < 2) { px += x; py += y; cnt++; } }
                        }
                        if (cnt > 0)
                        {
                            double nxx = Math.Clamp(1 - px / cnt / 1023.0, 0, 1), nyy = Math.Clamp(py / cnt / 767.0, 0, 1);
                            ptrX = (int)(nxx * 1000); ptrY = (int)(nyy * 1000); Interlocked.Exchange(ref ptrTick, Environment.TickCount64);
                        }
                    }
                }
            }
        }
        catch { }
        finally
        {
            alive = false; Release(me);
            lock (gate) opened.Remove(path);
            try { h?.Dispose(); } catch { }
        }
    }

    /// <summary>Envoie un rapport à la Wiimote : d'abord par la voie « rapport de sortie », sinon par une écriture directe (certains adaptateurs, DolphinBar mode 4).</summary>
    static void Out(SafeFileHandle h, byte[] r)
    {
        if (!HidD_SetOutputReport(h, r, r.Length)) WriteFile(h, r, (uint)r.Length, out _, IntPtr.Zero);
    }

    static List<string> FindWiimotes()
    {
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12);       // présents + interfaces de périphérique
        var found = new List<string>();
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return found;
        var seen = new List<string>();
        try
        {
            for (uint i = 0; ; i++)
            {
                var ifc = new SpDeviceInterfaceData { cbSize = Marshal.SizeOf<SpDeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref ifc)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref ifc, IntPtr.Zero, 0, out uint need, IntPtr.Zero);
                var mem = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);       // cbSize de SP_DEVICE_INTERFACE_DETAIL_DATA
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref ifc, mem, need, out _, IntPtr.Zero)) continue;
                    var path = Marshal.PtrToStringUni(mem + 4);
                    var low = path?.ToLowerInvariant() ?? "";
                    if (low.Contains("vid_057e") && (low.Contains("pid_0306") || low.Contains("pid_0330"))) { found.Add(path); continue; }
                    if (low.Contains("vid_057e") || low.Contains("mayflash") || low.Contains("vid_0079")) seen.Add(low.Length > 70 ? low.Substring(0, 70) : low);
                }
                finally { Marshal.FreeHGlobal(mem); }
            }
        }
        catch { }
        finally { SetupDiDestroyDeviceInfoList(set); }
        if (found.Count > 0) return found;
        Diag = seen.Count == 0 ? "Wiimote : aucun appareil Nintendo vu par Windows (DolphinBar : mode 4 attendu, Wiimote allumée et synchronisée)" : "Wiimote : appareils vus mais non reconnus : " + string.Join(" | ", seen.Distinct().Take(4));
        return found;
    }

    [StructLayout(LayoutKind.Sequential)] struct SpDeviceInterfaceData { public int cbSize; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte[] buf, uint n, out uint written, IntPtr ov);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);
    [DllImport("hid.dll")] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, uint index, ref SpDeviceInterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail, uint size, out uint required, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
}
