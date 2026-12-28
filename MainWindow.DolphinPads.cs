using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XInputGetStateDp(uint index, [Out] byte[] state);

    /// <summary>Avant de lancer Dolphin : chaque manette Xbox / XInput branchée (Xbox, DualShock 4 via DS4Windows, SHIELD…) devient la manette GameCube du même numéro, sans rien régler. Un réglage déjà fait dans Dolphin n'est jamais écrasé.</summary>
    void PrepareDolphinPads(string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe);
            bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || Directory.Exists(Path.Combine(dir, "User"));
            var cfgDir = portable ? Path.Combine(dir, "User", "Config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dolphin Emulator", "Config");
            var padFile = Path.Combine(cfgDir, "GCPadNew.ini");
            var text = File.Exists(padFile) ? File.ReadAllText(padFile) : "";
            var slots = new List<int>();
            for (uint xi = 0; xi < 4; xi++)
            {
                var st = new byte[16];
                if (XInputGetStateDp(xi, st) != 0) continue;          // pas de manette XInput à ce numéro
                int slot = (int)xi + 1;
                var rx = new Regex($@"^\[GCPad{slot}\]\r?\n.*?(?=^\[|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
                var m = rx.Match(text);
                if (m.Success && Regex.IsMatch(m.Value, @"^Device\s*=\s*\S+", RegexOptions.Multiline)) continue;          // déjà réglée par l'utilisateur
                var block = DolphinGcBlock(slot, xi);
                text = m.Success ? text.Remove(m.Index, m.Length).Insert(m.Index, block) : text + (text.Length > 0 && !text.EndsWith("\n") ? "\n" : "") + block;
                slots.Add(slot);
            }
            if (slots.Count == 0) return;
            Directory.CreateDirectory(cfgDir);
            File.WriteAllText(padFile, text);
            // les ports 1 à 4 passent en « manette standard » pour les manettes réglées
            var ini = Path.Combine(cfgDir, "Dolphin.ini");
            var t = File.Exists(ini) ? File.ReadAllText(ini) : "";
            foreach (int s in slots)
            {
                var line = $"SIDevice{s - 1} = 6";
                if (Regex.IsMatch(t, $@"^SIDevice{s - 1}\s*=", RegexOptions.Multiline)) t = Regex.Replace(t, $@"^SIDevice{s - 1}\s*=.*$", line, RegexOptions.Multiline);
                else if (Regex.IsMatch(t, @"^\[Core\]", RegexOptions.Multiline)) t = Regex.Replace(t, @"^\[Core\]\r?\n", "[Core]\n" + line + "\n", RegexOptions.Multiline);
                else t += (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + "[Core]\n" + line + "\n";
            }
            File.WriteAllText(ini, t);
            LogAdd("Dolphin : manette(s) XInput réglée(s) pour la GameCube (port " + string.Join(", ", slots) + ")");
        }
        catch (Exception ex) { LogAdd("Dolphin : réglage automatique des manettes impossible (" + ex.Message + ")"); }
    }

    /// <summary>Avant de lancer Dolphin : jeu GameCube = format 16:9 forcé dans GFX.ini (la valeur d'origine est gardée puis remise pour les jeux Wii). Marche même si la ligne de commande -C n'est pas prise en compte.</summary>
    void PrepareDolphinGfx(string exe, bool gc)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe);
            bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || Directory.Exists(Path.Combine(dir, "User"));
            var cfgDir = portable ? Path.Combine(dir, "User", "Config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dolphin Emulator", "Config");
            var gfx = Path.Combine(cfgDir, "GFX.ini"); var marker = Path.Combine(cfgDir, "sanctuary_aspect.txt");
            if (!gc && !File.Exists(marker)) return;
            Directory.CreateDirectory(cfgDir);
            var t = File.Exists(gfx) ? File.ReadAllText(gfx) : "";
            var rx = new Regex(@"^AspectRatio\s*=\s*(\d+)\s*$", RegexOptions.Multiline);
            var m = rx.Match(t);
            string want;
            if (gc) { if (!File.Exists(marker)) File.WriteAllText(marker, m.Success ? m.Groups[1].Value : "0"); want = "1"; }
            else { want = File.ReadAllText(marker).Trim(); if (want.Length == 0) want = "0"; File.Delete(marker); }
            var line = "AspectRatio = " + want;
            if (m.Success) t = rx.Replace(t, line, 1);
            else if (Regex.IsMatch(t, @"^\[Settings\]", RegexOptions.Multiline)) t = Regex.Replace(t, @"^\[Settings\]\r?\n", "[Settings]\n" + line + "\n", RegexOptions.Multiline);
            else t += (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + "[Settings]\n" + line + "\n";
            File.WriteAllText(gfx, t);
        }
        catch (Exception ex) { LogAdd("Dolphin : réglage du format d'image impossible (" + ex.Message + ")"); }
    }

    static string DolphinGcBlock(int slot, uint xi) =>
        $"[GCPad{slot}]\nDevice = XInput/{xi}/Gamepad\n" +
        "Buttons/A = `Button A`\nButtons/B = `Button X`\nButtons/X = `Button B`\nButtons/Y = `Button Y`\nButtons/Z = `Shoulder R`\nButtons/Start = Start\n" +
        "Main Stick/Up = `Left Y+`\nMain Stick/Down = `Left Y-`\nMain Stick/Left = `Left X-`\nMain Stick/Right = `Left X+`\nMain Stick/Modifier = `Thumb L`\n" +
        "Main Stick/Calibration = 100.00 141.42 100.00 141.42 100.00 141.42 100.00 141.42\n" +
        "C-Stick/Up = `Right Y+`\nC-Stick/Down = `Right Y-`\nC-Stick/Left = `Right X-`\nC-Stick/Right = `Right X+`\nC-Stick/Modifier = `Thumb R`\n" +
        "C-Stick/Calibration = 100.00 141.42 100.00 141.42 100.00 141.42 100.00 141.42\n" +
        "Triggers/L = `Trigger L`\nTriggers/R = `Trigger R`\nTriggers/L-Analog = `Trigger L`\nTriggers/R-Analog = `Trigger R`\n" +
        "D-Pad/Up = `Pad N`\nD-Pad/Down = `Pad S`\nD-Pad/Left = `Pad W`\nD-Pad/Right = `Pad E`\n" +
        "Rumble/Motor = `Motor L`|`Motor R`\n";
}
