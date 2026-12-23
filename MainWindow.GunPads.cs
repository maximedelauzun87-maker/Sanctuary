using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Pistolet (Sinden ou souris) pour tous les émulateurs : pour un jeu au pistolet, le réglage du joueur 1 est remplacé par un pointeur souris ; au jeu suivant, l'ancien réglage est remis.</summary>
public partial class MainWindow
{
    void PrepareGunPads(EmuDef def, EmuEntry entry, string exe, Game g)
    {
        try
        {
            var title = (g?.Name ?? "") + " " + Path.GetFileNameWithoutExtension(entry.Path);
            bool gun = GunGames.IsMatch(title);
            var dir = Path.GetDirectoryName(exe);
            switch (entry.Console)
            {
                case "ps1":
                {
                    bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "settings.ini"));
                    var cfgDir = portable ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation");
                    GunSwapSection(Path.Combine(cfgDir, "settings.ini"), cfgDir, "Pad1", "[Pad1]\nType = GunCon\nTrigger = Pointer-0/LeftButton\nShootOffscreen = Pointer-0/RightButton\nA = Pointer-0/RightButton\nB = Pointer-0/MiddleButton\n", gun, title, "DuckStation");
                    break;
                }
                case "ps2":
                {
                    bool portable = File.Exists(Path.Combine(dir, "portable.ini")) || File.Exists(Path.Combine(dir, "portable.txt"));
                    var cfgDir = portable ? Path.Combine(dir, "inis") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "inis");
                    GunSwapSection(Path.Combine(cfgDir, "PCSX2.ini"), cfgDir, "Pad1", "[Pad1]\nType = GunCon2\nTrigger = Pointer-0/LeftButton\nShootOffscreen = Pointer-0/RightButton\nRecenter = Pointer-0/MiddleButton\n", gun, title, "PCSX2");
                    break;
                }
                case "wii":
                {
                    if (IsGameCubeFile(entry.Path)) { GunSwapSection(null, null, null, null, false, title, "Dolphin"); break; }
                    bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || Directory.Exists(Path.Combine(dir, "User"));
                    var cfgDir = portable ? Path.Combine(dir, "User", "Config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dolphin Emulator", "Config");
                    GunSwapSection(Path.Combine(cfgDir, "WiimoteNew.ini"), cfgDir, "Wiimote1", "[Wiimote1]\nDevice = DInput/0/Keyboard Mouse\nSource = 1\nButtons/A = `Click 0`\nButtons/B = `Click 1`\nIR/Up = `Cursor Y-`\nIR/Down = `Cursor Y+`\nIR/Left = `Cursor X-`\nIR/Right = `Cursor X+`\n", gun, title, "Dolphin");
                    break;
                }
                default:
                    if (def.Exes.Length > 0 && def.Exes[0] == "retroarch.exe" && gun) GunRetroRemap(exe, entry);
                    break;
            }
        }
        catch (Exception ex) { LogAdd("Pistolet : " + ex.Message); }
    }

    /// <summary>Remplace une section d'un fichier ini par le bloc pistolet (l'ancienne est gardée dans sanctuary_gun_NOM.txt), ou la remet si le jeu n'est plus un jeu au pistolet.</summary>
    void GunSwapSection(string ini, string cfgDir, string section, string block, bool gun, string title, string label)
    {
        if (ini == null) return;
        var marker = Path.Combine(cfgDir, "sanctuary_gun_" + section + ".txt");
        bool wasGun = File.Exists(marker);
        if (!gun && !wasGun) return;
        var raw = File.Exists(ini) ? File.ReadAllText(ini) : ""; bool crlf = raw.Contains("\r\n");
        var t = raw.Replace("\r\n", "\n");
        var m = new Regex(@"^\[" + Regex.Escape(section) + @"\][ \t]*\n(?:(?!\[).*\n?)*", RegexOptions.Multiline).Match(t);
        Directory.CreateDirectory(cfgDir);
        var lastF = Path.Combine(cfgDir, "sanctuary_gunblock_" + section + ".txt");
        var tplF = Path.Combine(Paths.Data, "pistolet_" + label.ToLowerInvariant().Replace(" ", "") + "_" + section + ".txt");
        if (wasGun && m.Success && File.Exists(lastF) && Regex.IsMatch(m.Value, @"^Type\s*=", RegexOptions.Multiline))
        {
            var cur = m.Value.Trim().Replace("\r", ""); var mine = File.ReadAllText(lastF).Trim().Replace("\r", "");
            if (cur != mine) { File.WriteAllText(tplF, m.Value.TrimEnd() + "\n"); LogAdd(label + " : tes boutons de pistolet réglés à la main sont enregistrés et seront réutilisés (" + Path.GetFileName(tplF) + ")"); }
        }
        if (gun && File.Exists(tplF)) { var tpl = File.ReadAllText(tplF).Replace("\r\n", "\n"); if (tpl.TrimStart().StartsWith("[" + section + "]")) block = tpl.TrimEnd() + "\n"; }
        if (gun)
        {
            File.WriteAllText(lastF, block);
            if (!wasGun) File.WriteAllText(marker, m.Success ? m.Value : "");          // ancien réglage gardé pour le remettre ensuite
            t = m.Success ? t.Remove(m.Index, m.Length).Insert(m.Index, block) : t + (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + block;
            LogAdd(label + " : joueur 1 réglé en pistolet (pointeur souris / Sinden) pour « " + title.Trim() + " »");
        }
        else
        {
            var old = File.ReadAllText(marker);
            if (m.Success) t = t.Remove(m.Index, m.Length).Insert(m.Index, old);
            else if (old.Length > 0) t += (t.EndsWith("\n") ? "" : "\n") + old;
            try { File.Delete(marker); File.Delete(lastF); } catch { }
            LogAdd(label + " : joueur 1 remis comme avant le jeu au pistolet");
        }
        if (raw.Length > 0 && !File.Exists(ini + ".sanctuary.bak")) File.Copy(ini, ini + ".sanctuary.bak", true);
        File.WriteAllText(ini, crlf ? t.Replace("\n", "\r\n") : t);
    }

    /// <summary>RetroArch : réglage propre au jeu (fichier .rmp dans config\remaps\cœur) qui met le joueur 1 en pistolet. Créé une fois ; jamais écrasé.</summary>
    void GunRetroRemap(string exe, EmuEntry entry)
    {
        var core = entry.Console switch { "md" or "sms" => "Genesis Plus GX", "nes" => "Nestopia", "saturn" => "Beetle Saturn", _ => null };
        if (core == null) return;
        var dir = Path.Combine(Path.GetDirectoryName(exe), "config", "remaps", core);
        var f = Path.Combine(dir, Path.GetFileNameWithoutExtension(entry.Path) + ".rmp");
        if (File.Exists(f)) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(f, "input_libretro_device_p1 = \"4\"\n");
        LogAdd("RetroArch : pistolet réglé pour « " + Path.GetFileNameWithoutExtension(entry.Path) + " » (" + core + ")");
    }
}
