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
        HidD_SetOutputReport(h, r, 22); Thread.Sleep(40);
    }

    /// <summary>Allume la caméra infrarouge de la Wiimote et demande les rapports « boutons + accéléromètre + IR étendu » (0x33).</summary>
    static void EnableIr(SafeFileHandle h)
    {
        try
        {
            var a = new byte[22]; a[0] = 0x13; a[1] = 0x04; HidD_SetOutputReport(h, a, 22); Thread.Sleep(40);
            var b = new byte[22]; b[0] = 0x1A; b[1] = 0x04; HidD_SetOutputReport(h, b, 22); Thread.Sleep(40);
            WriteMem(h, 0xB00030, 0x01);
            WriteMem(h, 0xB00000, 0x02, 0x00, 0x00, 0x71, 0x01, 0x00, 0xAA, 0x00, 0x64);
            WriteMem(h, 0xB0001A, 0x63, 0x03);
            WriteMem(h, 0xB00033, 0x03);
            WriteMem(h, 0xB00030, 0x08);
            var m = new byte[22]; m[0] = 0x12; m[1] = 0x04; m[2] = 0x33; HidD_SetOutputReport(h, m, 22);       // rapports continus, mode 0x33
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

    static void Loop()
    {
        while (!stop)
        {
            SafeFileHandle h = null;
            try
            {
                if (Process.GetProcessesByName("Dolphin").Length > 0) { Thread.Sleep(3000); continue; }      // Dolphin pilote la Wiimote pendant le jeu
                var path = FindWiimote();
                if (path == null) { Thread.Sleep(2500); continue; }
                h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);        // lecture + écriture, partagé
                if (h.IsInvalid) { Thread.Sleep(2500); continue; }
                try { var led = new byte[22]; led[0] = 0x11; led[1] = 0x10; HidD_SetOutputReport(h, led, 22); } catch { }      // allume la LED 1
                connected = true; ptrX = ptrY = -1;
                EnableIr(h);
                using var fs = new FileStream(h, FileAccess.ReadWrite, 22, false);
                var buf = new byte[22];
                while (!stop)
                {
                    int n = fs.Read(buf, 0, 22);               // bloquant : un rapport à chaque changement de bouton
                    if (n < 3) break;
                    if (buf[0] >= 0x30 && buf[0] <= 0x3F)
                    {
                        byte b1 = buf[1], b2 = buf[2]; int m = 0;
                        if ((b1 & 0x08) != 0) m |= Up; if ((b1 & 0x04) != 0) m |= Down; if ((b1 & 0x01) != 0) m |= Left; if ((b1 & 0x02) != 0) m |= Right;
                        if ((b1 & 0x10) != 0) m |= Menu; if ((b2 & 0x10) != 0) m |= View;
                        if ((b2 & 0x08) != 0) m |= BtnA; if ((b2 & 0x04) != 0) m |= BtnB; if ((b2 & 0x02) != 0) m |= BtnX; if ((b2 & 0x01) != 0) m |= BtnY;
                        buttons = m; home = (b2 & 0x80) != 0;
                        if (buf[0] == 0x33 && n >= 18)          // 4 points infrarouges de 3 octets : x (10 bits), y (10 bits), taille
                        {
                            double sx = 0, sy = 0; int cnt = 0;
                            for (int d = 0; d < 4 && cnt < 2; d++)
                            {
                                int o = 6 + d * 3; int x = buf[o] | ((buf[o + 2] >> 4) & 3) << 8, y = buf[o + 1] | ((buf[o + 2] >> 6) & 3) << 8;
                                if (x >= 1023 && y >= 1023) continue;
                                sx += x; sy += y; cnt++;
                            }
                            if (cnt > 0)
                            {
                                double nxx = Math.Clamp(1 - sx / cnt / 1023.0, 0, 1), nyy = Math.Clamp(sy / cnt / 767.0, 0, 1);
                                ptrX = (int)(nxx * 1000); ptrY = (int)(nyy * 1000); Interlocked.Exchange(ref ptrTick, Environment.TickCount64);
                            }
                        }
                    }
                }
            }
            catch { }
            finally { connected = false; buttons = 0; home = false; try { h?.Dispose(); } catch { } }
            Thread.Sleep(2000);
        }
    }

    static string FindWiimote()
    {
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12);       // présents + interfaces de périphérique
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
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
                    if (low.Contains("vid_057e") && (low.Contains("pid_0306") || low.Contains("pid_0330"))) return path;
                }
                finally { Marshal.FreeHGlobal(mem); }
            }
        }
        catch { }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)] struct SpDeviceInterfaceData { public int cbSize; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, uint index, ref SpDeviceInterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail, uint size, out uint required, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
}
