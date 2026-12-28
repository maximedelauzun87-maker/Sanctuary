using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>RetroArch : réglages graphiques adaptés à la carte graphique et à la mémoire du PC, appliqués une seule fois.</summary>
public partial class MainWindow
{
    const string RetroTuneVersion = "7";

    /// <summary>Une manette Xbox est-elle allumée en ce moment ?</summary>
    static bool AnyXPad() { for (uint u = 0; u < 4; u++) { try { if (XInputState14(u, out _) == 0) return true; } catch { } } return false; }

    static void SetCfgLine(string path, string key, string value)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        var line = key + " = \"" + value + "\"";
        var i = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(key) + @"\s*="));
        if (i >= 0) lines[i] = line; else lines.Add(line);
        File.WriteAllLines(path, lines);
    }

    /// <summary>Nom de la carte graphique et mémoire vive (Go), lus par PowerShell.</summary>
    static async Task<(string Gpu, double RamGb)> ReadPcSpecsAsync()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"(Get-CimInstance Win32_VideoController | ForEach-Object { $_.Name }) -join '|'; [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            var outp = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            var parts = outp.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var ram = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : 8;
            return (parts.Length > 0 ? parts[0] : "", ram);
        }
        catch { return ("", 8); }
    }

    /// <summary>RetroArch : jusqu'à 4 manettes XInput, la 1re sur le joueur 1, etc. (une fois par PC ; une manette allumée plus tard est prise en compte toute seule).</summary>
    void RetroPads(string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe);
            var marker = Path.Combine(dir, "sanctuary_pads4.txt");
            if (File.Exists(marker)) return;
            if (Process.GetProcessesByName("retroarch").Length > 0) return;          // RetroArch ouvert : il réécrirait son fichier
            var rcfg = Path.Combine(dir, "retroarch.cfg");
            if (!File.Exists(rcfg)) return;
            SetCfgLine(rcfg, "input_autodetect_enable", "true");
            SetCfgLine(rcfg, "input_max_users", "4");
            for (int p = 1; p <= 4; p++) SetCfgLine(rcfg, "input_player" + p + "_joypad_index", (p - 1).ToString());
            File.WriteAllText(marker, DateTime.Now.ToString("s"));
            LogAdd("RetroArch : 4 manettes réglées (joueurs 1 à 4).");
        }
        catch { }
    }

    async Task RetroTuneAsync(string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe);
            var marker = Path.Combine(dir, "sanctuary_tuned.txt");
            if (File.Exists(marker) && File.ReadAllText(marker).Trim() == RetroTuneVersion) return;
            var (gpu, ram) = await ReadPcSpecsAsync();
            var g = gpu.ToLowerInvariant();
            bool dedicated = Regex.IsMatch(g, @"nvidia|geforce|rtx|gtx|radeon rx|radeon pro|arc a");
            bool weak = !dedicated && Regex.IsMatch(g, @"intel|uhd|iris|vega|radeon\(tm\) graphics|radeon graphics|basic|microsoft");
            bool strong = Regex.IsMatch(g, @"rtx|rx 5\d\d\d|rx 6\d\d\d|rx 7\d\d\d|rx 9\d\d\d");
            int factor = weak || ram < 6 ? 1 : strong && ram >= 12 ? 4 : 2;
            var rcfg = Path.Combine(dir, "retroarch.cfg");
            SetCfgLine(rcfg, "video_driver", dedicated ? "vulkan" : "gl");
            SetCfgLine(rcfg, "video_vsync", "true");
            SetCfgLine(rcfg, "video_max_swapchain_images", "2");
            SetCfgLine(rcfg, "video_threaded", weak ? "true" : "false");
            SetCfgLine(rcfg, "video_smooth", "false");
            SetCfgLine(rcfg, "aspect_ratio_index", "1");          // 16:9
            SetCfgLine(rcfg, "video_scale_integer", "false");
            SetCfgLine(rcfg, "input_autodetect_enable", "true");          // une manette allumée après le lancement est configurée toute seule
            SetCfgLine(rcfg, "input_max_users", "2");
            SetCfgLine(rcfg, "input_player1_joypad_index", "0");
            SetCfgLine(rcfg, "input_joypad_driver", "xinput");          // manettes Xbox reconnues d'office ; la Wiimote et les appareils Bluetooth ne sont plus listés (fin des croix « non configuré »)
            foreach (var nk in new[] { "notification_show_autoconfig", "notification_show_autoconfig_fails", "notification_show_config_override_load", "notification_show_remap_load", "notification_show_set_initial_disk", "notification_show_refresh_rate" }) SetCfgLine(rcfg, nk, "false");          // plus de messages « manette non configurée » (croix rouges) à l'écran
            // le bouton Guide de la manette ouvre l'overlay de Sanctuary : RetroArch ne doit plus ouvrir son propre menu avec la manette (le clavier F1 reste)
            foreach (var mk in new[] { "input_menu_toggle_btn", "input_menu_toggle_axis", "input_menu_toggle_mbtn" }) SetCfgLine(rcfg, mk, "nul");
            SetCfgLine(rcfg, "input_menu_toggle_gamepad_combo", "0");
            try
            {
                var acDir = Path.Combine(dir, "autoconfig");          // les profils de manettes imposent leur propre bouton de menu : on le retire
                if (Directory.Exists(acDir))
                    foreach (var f in Directory.EnumerateFiles(acDir, "*.cfg", SearchOption.AllDirectories))
                    {
                        var txt = File.ReadAllText(f);
                        var fixedTxt = Regex.Replace(txt, @"^(\s*input_menu_toggle_(btn|axis|mbtn)\s*=\s*).*$", "$1\"nul\"", RegexOptions.Multiline);
                        if (fixedTxt != txt) File.WriteAllText(f, fixedTxt);
                    }
            }
            catch { }
            var optDir = Path.Combine(dir, "config", "Mupen64Plus-Next");
            Directory.CreateDirectory(optDir);
            var opt = Path.Combine(optDir, "Mupen64Plus-Next.opt");
            SetCfgLine(opt, "mupen64plus-EnableNativeResFactor", factor.ToString());
            SetCfgLine(opt, "mupen64plus-BilinearMode", "3point");
            SetCfgLine(opt, "mupen64plus-aspect", "16:9 adjusted");          // N64 : image large sans étirement
            File.WriteAllText(marker, RetroTuneVersion);
            LogAdd($"RetroArch : réglages adaptés au PC (carte : {(gpu.Length > 0 ? gpu : "inconnue")}, {ram:0} Go de RAM) → pilote {(dedicated ? "Vulkan" : "OpenGL")}, N64 en résolution x{factor}, image 16:9.");
        }
        catch (Exception ex) { LogAdd("RetroArch : réglages graphiques non appliqués : " + ex.Message); }
    }
}
