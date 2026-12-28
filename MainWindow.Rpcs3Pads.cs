using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>RPCS3 : les joueurs 1 à 4 reçoivent les manettes XInput n° 1 à 4 (même si elles ne sont pas encore allumées). On ne touche qu'à un réglage déjà en XInput ; clavier, DualShock/SDL ou autre réglage de l'utilisateur ne sont jamais changés.</summary>
    void PrepareRpcs3Pads(string exe)
    {
        try
        {
            if (Process.GetProcessesByName("rpcs3").Length > 0) return;          // déjà ouvert : il réécrirait son fichier
            var file = Path.Combine(Path.GetDirectoryName(exe), "config", "input_configs", "global", "Default.yml");
            if (!File.Exists(file)) return;
            var raw = File.ReadAllText(file);
            bool crlf = raw.Contains("\r\n");
            var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
            if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
            var head = new Regex(@"^Player (\d) Input:\s*$");
            (int Start, int End)? Block(int n)
            {
                int s = lines.FindIndex(l => { var m = head.Match(l); return m.Success && m.Groups[1].Value == n.ToString(); });
                if (s < 0) return null;
                int e = lines.FindIndex(s + 1, l => head.IsMatch(l)); if (e < 0) e = lines.Count;
                return (s, e);
            }
            string HandlerOf((int Start, int End) b)
            {
                for (int i = b.Start + 1; i < b.End; i++) { var m = Regex.Match(lines[i], @"^  Handler:\s*(.*?)\s*$"); if (m.Success) return m.Groups[1].Value.Trim('"'); }
                return "";
            }
            var b1 = Block(1);
            if (b1 == null || HandlerOf(b1.Value) != "XInput") return;          // joueur 1 pas en XInput : réglage de l'utilisateur
            var tpl = lines.GetRange(b1.Value.Start, b1.Value.End - b1.Value.Start);
            bool changed = false;
            for (int n = 1; n <= 4; n++)
            {
                var dev = "  Device: \"XInput Pad #" + n + "\"";
                var b = Block(n);
                if (b == null || HandlerOf(b.Value) == "Null")
                {
                    var copy = tpl.Select(l => l).ToList();
                    copy[0] = "Player " + n + " Input:";
                    int di = copy.FindIndex(l => Regex.IsMatch(l, @"^  Device:")); if (di >= 0) copy[di] = dev;
                    int bi = copy.FindIndex(l => Regex.IsMatch(l, @"^  Buddy Device:")); if (bi >= 0) copy[bi] = "  Buddy Device: \"Null\"";
                    if (b == null) lines.AddRange(copy); else { lines.RemoveRange(b.Value.Start, b.Value.End - b.Value.Start); lines.InsertRange(b.Value.Start, copy); }
                    changed = true;
                }
                else if (HandlerOf(b.Value) == "XInput")
                {
                    for (int i = b.Value.Start + 1; i < b.Value.End; i++)
                        if (Regex.IsMatch(lines[i], @"^  Device:"))
                        {
                            if (lines[i] != dev) { lines[i] = dev; changed = true; }
                            break;
                        }
                }
            }
            if (!changed) return;
            if (!File.Exists(file + ".sanctuary.bak")) File.Copy(file, file + ".sanctuary.bak", true);
            var outText = string.Join(crlf ? "\r\n" : "\n", lines) + (crlf ? "\r\n" : "\n");
            File.WriteAllText(file, outText);
            LogAdd("RPCS3 : manettes XInput n° 1 à 4 attribuées aux joueurs 1 à 4.");
        }
        catch { }
    }
}
