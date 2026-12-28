using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Avant de lancer DuckStation (ps1) ou PCSX2 (ps2) : les manettes Xbox / XInput branchées (dont une DualShock 4 vue par DS4Windows comme une Xbox 360) deviennent les manettes 1 et 2 de l'émulateur. Un port déjà réglé à la main (SDL, DInput, ou XInput que Sanctuary n'a pas écrit) n'est JAMAIS touché ; le fichier d'origine est sauvegardé une fois (.sanctuary.bak).</summary>
    /// <summary>Point d'entrée unique des manettes avant le lancement d'un jeu émulé. Toute nouvelle plateforme doit y avoir son réglage : les plateformes RetroArch sont déjà couvertes (RetroPads, 4 manettes) ; pour un autre émulateur, ajouter une ligne ici. Sinon le Journal le signale.</summary>
    void PreparePadsFor(EmuDef def, EmuEntry entry, string exe, Game g)
    {
        try
        {
            string title = g.Name + " " + Path.GetFileNameWithoutExtension(entry.Path);
            if (entry.Console == "ps1" || entry.Console == "ps2") PrepareGunFor(entry, exe, g);          // pistolet Sinden (si activé) ou retour aux manettes normales
            switch (entry.Console)
            {
                case "ps1": PrepareEmuPads(exe, "ps1", title); break;          // DuckStation
                case "ps2": PrepareEmuPads(exe, "ps2", title); break;          // PCSX2
                case "wii": PrepareDolphinPads(exe); break;          // Dolphin
                case "wiiu": PrepareCemuPads(exe); break;          // Cemu
                case "psp": break;          // PPSSPP : XInput reconnu d'office
                case "arcade": break;          // TeknoParrot : ses manettes se règlent dans son propre menu
                default:
                    if (def.Exes.Length > 0 && def.Exes[0] == "retroarch.exe") break;          // RetroArch : RetroPads (au lancement, plus haut)
                    LogAdd("Manettes : aucun réglage automatique prévu pour « " + def.Label + " » (à ajouter dans PreparePadsFor).");
                    break;
            }
        }
        catch { }
    }

    void PrepareEmuPads(string exe, string console, string title = "")
    {
        try
        {
            bool ps2 = console == "ps2";
            if (Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith(ps2 ? "pcsx2" : "duckstation", StringComparison.OrdinalIgnoreCase); } catch { return false; } })) return;          // émulateur déjà ouvert : il réécrirait son fichier à la fermeture
            var pads = new List<uint>();
            for (uint xi = 0; xi < 4; xi++) { var st = new byte[16]; if (XInputGetStateDp(xi, st) == 0) pads.Add(xi); }
            if (pads.Count == 0) return;
            var dir = Path.GetDirectoryName(exe);
            string cfgDir, ini;
            if (ps2)
            {
                bool portable = File.Exists(Path.Combine(dir, "portable.ini")) || File.Exists(Path.Combine(dir, "portable.txt"));
                cfgDir = portable ? Path.Combine(dir, "inis") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "inis");
                ini = Path.Combine(cfgDir, "PCSX2.ini");
            }
            else
            {
                bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "settings.ini"));
                cfgDir = portable ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation");
                ini = Path.Combine(cfgDir, "settings.ini");
            }
            var marker = Path.Combine(cfgDir, "sanctuary_pads.txt");
            bool ours = File.Exists(marker);
            var raw = File.Exists(ini) ? File.ReadAllText(ini) : "";
            bool crlf = raw.Contains("\r\n");
            var t = raw.Replace("\r\n", "\n");
            bool changed = false;
            bool tap = pads.Count > 2 && MultitapGame(title);          // 3 ou 4 manettes ET jeu connu pour gérer le multitap : multitap sur le port 1 (Pad1, Pad3, Pad4, Pad5) ; sinon une manette par port (Pad1, Pad2) et multitap coupé
            var slotNames = tap ? new[] { "Pad1", "Pad3", "Pad4", "Pad5" } : new[] { "Pad1", "Pad2" };
            for (uint xi = 0; pads.Count < slotNames.Length && xi < 4; xi++) if (!pads.Contains(xi)) pads.Add(xi);          // ports des manettes pas encore allumées : réglés aussi, elles marcheront dès qu'elles seront allumées en cours de jeu
            for (int i = 0; i < pads.Count && i < slotNames.Length; i++)
            {
                var secName = slotNames[i];
                var rx = new Regex(@"^\[" + secName + @"\][ \t]*\n(?:(?!\[).*\n?)*", RegexOptions.Multiline);
                var m = rx.Match(t);
                if (m.Success)
                {
                    bool foreign = Regex.IsMatch(m.Value, @"=\s*(SDL|DInput|Pointer)-", RegexOptions.IgnoreCase) || (Regex.IsMatch(m.Value, @"=\s*XInput-", RegexOptions.IgnoreCase) && !ours);
                    if (foreign) continue;          // réglé par l'utilisateur : on n'y touche pas
                }
                var block = PsPadBlock(secName, pads[i], ps2);
                t = m.Success ? t.Remove(m.Index, m.Length).Insert(m.Index, block) : t + (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + block;
                changed = true;
            }
            var tapMarker = Path.Combine(cfgDir, "sanctuary_tap.txt");
            if (!tap && File.Exists(tapMarker))          // multitap activé par Sanctuary pour un autre jeu : on le coupe pour celui-ci
            {
                t = ps2 ? DuckSetIni(t, "Pad", "MultitapPort1", "false") : DuckSetIni(t, "ControllerPorts", "MultitapMode", "Disabled");
                try { File.Delete(tapMarker); } catch { }
                changed = true;
            }
            if (!changed) return;
            t = DuckSetIni(t, "InputSources", "XInput", "true");
            if (tap)
            {
                try { File.WriteAllText(tapMarker, DateTime.Now.ToString("s")); } catch { }
                if (ps2) t = DuckSetIni(t, "Pad", "MultitapPort1", "true");
                else if (!Regex.IsMatch(t, @"^MultitapMode\s*=\s*(Port1Only|BothPorts)\s*$", RegexOptions.Multiline)) t = DuckSetIni(t, "ControllerPorts", "MultitapMode", "Port1Only");
            }
            Directory.CreateDirectory(cfgDir);
            if (raw.Length > 0 && !File.Exists(ini + ".sanctuary.bak")) File.Copy(ini, ini + ".sanctuary.bak", true);
            File.WriteAllText(ini, crlf ? t.Replace("\n", "\r\n") : t);
            File.WriteAllText(marker, DateTime.Now.ToString("s"));
            LogAdd((ps2 ? "PCSX2" : "DuckStation") + " : manette(s) XInput réglée(s) (port 1" + (tap ? " à 4, multitap" : " et 2") + ")");
        }
        catch (Exception ex) { LogAdd("Manettes émulateur : réglage automatique impossible (" + ex.Message + ")"); }
    }

    static readonly Regex MultitapRx = new(@"crash (team racing|bash)|\bctr\b|bomberman|micro machines|worms|rampage|poy poy|pro evolution|winning eleven|fifa|nba live|nhl|madden|smash court|everybody.s golf|hot shots golf|gauntlet|timesplitters|bust.a.move|monopoly|tony hawk|mario party", RegexOptions.IgnoreCase);

    /// <summary>Jeux connus pour gérer 3 ou 4 joueurs sur un multitap (liste intégrée) ; tu peux en ajouter dans multitap.txt du dossier de données de Sanctuary, un nom (ou un morceau de nom) par ligne.</summary>
    static bool MultitapGame(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        if (MultitapRx.IsMatch(title)) return true;
        try
        {
            var f = Path.Combine(Paths.Data, "multitap.txt");
            if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) { var s = l.Trim(); if (s.Length > 2 && !s.StartsWith("#") && title.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true; }
        }
        catch { }
        return false;
    }

    static string PsPadBlock(string sec, uint xi, bool ps2)
    {
        string d = "XInput-" + xi + "/";
        var sb = new System.Text.StringBuilder();
        sb.Append('[').Append(sec).Append("]\n");
        sb.Append("Type = ").Append(ps2 ? "DualShock2" : "AnalogController").Append('\n');
        void K(string k, string v) => sb.Append(k).Append(" = ").Append(d).Append(v).Append('\n');
        K("Up", "DPadUp"); K("Right", "DPadRight"); K("Down", "DPadDown"); K("Left", "DPadLeft");
        K("Triangle", "Y"); K("Circle", "B"); K("Cross", "A"); K("Square", "X");
        K("Select", "Back"); K("Start", "Start");
        K("L1", "LeftShoulder"); K("R1", "RightShoulder"); K("L2", "+LeftTrigger"); K("R2", "+RightTrigger");
        K("L3", "LeftStick"); K("R3", "RightStick");
        K("LUp", "-LeftY"); K("LRight", "+LeftX"); K("LDown", "+LeftY"); K("LLeft", "-LeftX");
        K("RUp", "-RightY"); K("RRight", "+RightX"); K("RDown", "+RightY"); K("RLeft", "-RightX");
        K("LargeMotor", "LargeMotor"); K("SmallMotor", "SmallMotor");
        return sb.ToString();
    }
}
