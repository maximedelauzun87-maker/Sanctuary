using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Application Xbox intégrée : fenêtre de l'app retrouvée même réduite, et lecture automatique de « Mes jeux » une fois par jour quand le PC est inactif.</summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct LastInputX { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputX p);

    static double IdleSeconds()
    {
        var i = new LastInputX { cbSize = (uint)Marshal.SizeOf<LastInputX>() };
        return GetLastInputInfo(ref i) ? (Environment.TickCount - (int)i.dwTime) / 1000.0 : 0;
    }

    /// <summary>Processus de l'application Xbox ayant une fenêtre (nom de processus variable selon la version de l'app).</summary>
    internal static Process XboxAppProc()
    {
        try
        {
            return Process.GetProcesses().FirstOrDefault(p =>
            {
                try
                {
                    var n = p.ProcessName;
                    bool xb = n.Equals("XboxPcApp", StringComparison.OrdinalIgnoreCase) || n.Equals("GamingApp", StringComparison.OrdinalIgnoreCase) || n.Equals("XboxApp", StringComparison.OrdinalIgnoreCase);
                    return xb && p.MainWindowHandle != IntPtr.Zero;
                }
                catch { return false; }
            });
        }
        catch { return null; }
    }

    static bool XboxAppInstalled()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            return k != null && k.GetSubKeyNames().Any(n => n.StartsWith("Microsoft.GamingApp_", StringComparison.OrdinalIgnoreCase));
        }
        catch { return true; }
    }

    static string XboxAppAutoMark => Path.Combine(Paths.Data, "xbox_app_scan.ok");
    DispatcherTimer xboxAutoTimer;

    internal void StartXboxAppAuto()
    {
        if (xboxAutoTimer != null) return;
        xboxAutoTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        xboxAutoTimer.Tick += (_, _) => { try { XboxAppAutoTick(); } catch { } };
        xboxAutoTimer.Start();
    }

    void XboxAppAutoTick()
    {
        if (xboxScanBusy || overlayWin != null || (bigWin != null && bigWin.IsVisible)) return;
        var mark = XboxAppAutoMark;
        if (File.Exists(mark) && (DateTime.Now - File.GetLastWriteTime(mark)).TotalHours < 24) return;
        if (IdleSeconds() < 120) return;          // la lecture déplace la souris : seulement quand tu n'es pas devant le PC
        try { File.WriteAllText(mark, DateTime.Now.ToString("s")); } catch { }          // une tentative par jour, même en cas d'échec
        if (!XboxAppInstalled()) return;
        LogAdd("Xbox (lecture app) : lecture automatique (PC inactif depuis " + (int)IdleSeconds() + " s).");
        XboxScan_Click(this, new RoutedEventArgs());
    }
}
