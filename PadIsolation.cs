using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace RAWGame;

/// <summary>
/// Isolation de la manette pendant l'overlay : la vraie manette est cachée aux jeux (HidHide) ; Sanctuary (autorisé) la lit et la transmet
/// aux jeux par une manette Xbox 360 virtuelle (ViGEmBus). Quand l'overlay est ouvert, le jeu ne reçoit plus que du « neutre » : on navigue dans l'overlay
/// sans bouger le personnage.
/// </summary>
static class PadIsolation
{
    [StructLayout(LayoutKind.Sequential)] struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] struct XVib { public ushort Left, Right; }
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint GetStateEx(uint u, out XState s);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint GetState(uint u, out XState s);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")] static extern uint SetState(uint u, ref XVib v);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    public static string HidHideCli
    {
        get
        {
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), @"C:\Program Files" })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                var f = Path.Combine(pf, @"Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe");
                if (File.Exists(f)) return f;
            }
            return null;
        }
    }

    static string HiddenFile => Path.Combine(Paths.Data, "pad_hidden.txt");
    public static bool HiddenConfigured => File.Exists(HiddenFile);
    public static bool Active { get; private set; }
    public static uint PhysicalSlot { get; private set; }

    static ViGEmClient client; static IXbox360Controller pad; static Thread loop; static volatile bool stop;

    /// <summary>ViGEmBus et HidHide sont-ils installés ?</summary>
    public static string Missing()
    {
        bool bus = false;
        try { bus = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus") != null; } catch { }
        if (!bus) return "ViGEmBus n'est pas installé.";
        if (HidHideCli == null) return "HidHide n'est pas installé.";
        return null;
    }

    static bool RunElevatedScript(string script, out string error)
    {
        error = null;
        try
        {
            var ps1 = Path.Combine(Path.GetTempPath(), "sanctuary_pad_" + Guid.NewGuid().ToString("N") + ".ps1");
            File.WriteAllText(ps1, script, new UTF8Encoding(true));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            using var p = Process.Start(psi);
            p.WaitForExit(60000);
            try { File.Delete(ps1); } catch { }
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { error = "Autorisation administrateur refusée."; return false; }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    /// <summary>Active l'isolation : cache la vraie manette (administrateur demandé une seule fois) puis démarre la manette virtuelle.</summary>
    public static Task<(bool Ok, string Message)> EnableAsync(Func<bool> overlayOpen) => Task.Run(() =>
    {
        try
        {
            var miss = Missing(); if (miss != null) return (false, miss);
            Stop();
            if (!AnyPad(out var slot)) return (false, "Aucune manette Xbox détectée : branche-la puis réessaie.");
            if (!HiddenConfigured)
            {
                var cli = HidHideCli; var exe = Environment.ProcessPath ?? "";
                var script =
                    "$cli = '" + cli.Replace("'", "''") + "'\r\n" +
                    "& $cli --app-reg '" + exe.Replace("'", "''") + "' | Out-Null\r\n" +
                    "$j = & $cli --dev-gaming | Out-String | ConvertFrom-Json\r\n" +
                    "$paths = @()\r\n" +
                    "foreach ($g in $j) { foreach ($d in $g.devices) { if ($d.deviceInstancePath -and $d.present -ne $false) { $paths += $d.deviceInstancePath } } }\r\n" +
                    "if ($paths.Count -eq 0) { exit 2 }\r\n" +
                    "foreach ($p in $paths) { & $cli --dev-hide $p | Out-Null }\r\n" +
                    "& $cli --cloak-on | Out-Null\r\n" +
                    "$paths | Set-Content -Path '" + HiddenFile.Replace("'", "''") + "' -Encoding UTF8\r\n";
                if (!RunElevatedScript(script, out var err)) return (false, err ?? "La configuration de HidHide a échoué (manette introuvable ou droits refusés).");
                if (!HiddenConfigured) return (false, "HidHide n'a caché aucune manette.");
            }
            return StartForwarding(overlayOpen);
        }
        catch (Exception ex) { return (false, ex.Message); }
    });

    static bool AnyPad(out uint slot)
    {
        for (uint u = 0; u < 4; u++) { try { if (GetState(u, out _) == 0) { slot = u; return true; } } catch { } }
        slot = 0; return false;
    }

    /// <summary>Démarre la manette virtuelle et la transmission (sans droits administrateur : la vraie manette est déjà cachée).</summary>
    public static (bool Ok, string Message) StartForwarding(Func<bool> overlayOpen)
    {
        try
        {
            if (Active) return (true, "Isolation active.");
            var miss = Missing(); if (miss != null) return (false, miss);
            if (!AnyPad(out var slot)) return (false, "Aucune manette Xbox détectée.");
            PhysicalSlot = slot;
            client = new ViGEmClient();
            pad = client.CreateXbox360Controller();
            pad.AutoSubmitReport = false;
            pad.FeedbackReceived += (_, e) => { try { var v = new XVib { Left = (ushort)(e.LargeMotor * 257), Right = (ushort)(e.SmallMotor * 257) }; SetState(PhysicalSlot, ref v); } catch { } };
            pad.Connect();
            stop = false;
            loop = new Thread(() => Loop(overlayOpen)) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "PadIsolation" };
            loop.Start();
            Active = true;
            return (true, "Isolation active : la manette est transmise aux jeux par une manette virtuelle.");
        }
        catch (Exception ex) { try { Stop(); } catch { } return (false, "Manette virtuelle impossible : " + ex.Message); }
    }

    static readonly (ushort Bit, Xbox360Button Btn)[] Map =
    {
        (0x0001, Xbox360Button.Up), (0x0002, Xbox360Button.Down), (0x0004, Xbox360Button.Left), (0x0008, Xbox360Button.Right),
        (0x0010, Xbox360Button.Start), (0x0020, Xbox360Button.Back), (0x0040, Xbox360Button.LeftThumb), (0x0080, Xbox360Button.RightThumb),
        (0x0100, Xbox360Button.LeftShoulder), (0x0200, Xbox360Button.RightShoulder), (0x0400, Xbox360Button.Guide),
        (0x1000, Xbox360Button.A), (0x2000, Xbox360Button.B), (0x4000, Xbox360Button.X), (0x8000, Xbox360Button.Y),
    };

    static void Send(XState s)
    {
        foreach (var (bit, btn) in Map) pad.SetButtonState(btn, (s.Buttons & bit) != 0);
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, s.LX); pad.SetAxisValue(Xbox360Axis.LeftThumbY, s.LY);
        pad.SetAxisValue(Xbox360Axis.RightThumbX, s.RX); pad.SetAxisValue(Xbox360Axis.RightThumbY, s.RY);
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LT); pad.SetSliderValue(Xbox360Slider.RightTrigger, s.RT);
        pad.SubmitReport();
    }

    static void Loop(Func<bool> overlayOpen)
    {
        try { timeBeginPeriod(1); } catch { }
        XState last = default; bool lastOv = false, first = true;
        while (!stop)
        {
            try
            {
                XState s; bool ok;
                try { ok = GetStateEx(PhysicalSlot, out s) == 0; } catch { ok = GetState(PhysicalSlot, out s) == 0; }
                if (ok)
                {
                    bool ov = overlayOpen();
                    if (ov) s = default;                                   // overlay ouvert : le jeu ne reçoit rien
                    if (first || ov != lastOv || s.Buttons != last.Buttons || s.LT != last.LT || s.RT != last.RT || s.LX != last.LX || s.LY != last.LY || s.RX != last.RX || s.RY != last.RY)
                    { Send(s); last = s; lastOv = ov; first = false; }
                }
            }
            catch { }
            Thread.Sleep(2);
        }
        try { timeEndPeriod(1); } catch { }
    }

    /// <summary>Arrête la transmission (la manette reste cachée aux jeux tant que l'isolation n'est pas désactivée).</summary>
    public static void Stop()
    {
        stop = true; Active = false;
        try { loop?.Join(500); } catch { }
        try { pad?.Disconnect(); } catch { }
        try { (pad as IDisposable)?.Dispose(); } catch { }
        try { client?.Dispose(); } catch { }
        pad = null; client = null; loop = null;
    }

    /// <summary>Désactive l'isolation : la vraie manette est de nouveau visible par les jeux (administrateur demandé).</summary>
    public static Task<(bool Ok, string Message)> DisableAsync() => Task.Run(() =>
    {
        Stop();
        try
        {
            var cli = HidHideCli;
            if (cli == null || !HiddenConfigured) { try { File.Delete(HiddenFile); } catch { } return (true, "Isolation désactivée."); }
            var script =
                "$cli = '" + cli.Replace("'", "''") + "'\r\n" +
                "$f = '" + HiddenFile.Replace("'", "''") + "'\r\n" +
                "if (Test-Path $f) { foreach ($p in (Get-Content $f)) { if ($p.Trim()) { & $cli --dev-unhide $p.Trim() | Out-Null } } }\r\n" +
                "& $cli --cloak-off | Out-Null\r\n" +
                "Remove-Item $f -ErrorAction SilentlyContinue\r\n";
            if (!RunElevatedScript(script, out var err)) return (false, (err ?? "Échec") + " La manette reste cachée : utilise « Réafficher la manette » dans les Paramètres.");
            return (true, "Isolation désactivée : la manette est de nouveau visible par les jeux.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    });
}
