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
                connected = true;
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
