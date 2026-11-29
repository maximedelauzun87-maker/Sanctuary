using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RAWGame;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct SdPad { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint SdPadGet(uint user, out SdPad st);

    static string SteamRoot()
    {
        try { var p = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; return string.IsNullOrEmpty(p) ? null : p.Replace('/', '\\'); }
        catch { return null; }
    }

    static List<string> SteamLibraries()
    {
        var res = new List<string>();
        var root = SteamRoot(); if (root == null) return res;
        res.Add(root);
        try
        {
            var f = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(f))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (!res.Any(x => x.Equals(p, StringComparison.OrdinalIgnoreCase))) res.Add(p);
                }
        }
        catch { }
        return res;
    }


}
