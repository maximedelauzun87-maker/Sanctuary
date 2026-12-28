using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Avant le premier lancement de DuckStation : règle le graphisme (plein écran, résolution x3, PGXP, messages à l'écran masqués). Une seule fois : ensuite DuckStation garde tes propres réglages. Le fichier d'origine est sauvegardé (settings.ini.sanctuary.bak).</summary>
    void PrepareDuckGfx(string exe)
    {
        try
        {
            if (Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith("duckstation", StringComparison.OrdinalIgnoreCase); } catch { return false; } })) return;
            var dir = Path.GetDirectoryName(exe);
            bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "settings.ini"));
            var cfgDir = portable ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation");
            var ini = Path.Combine(cfgDir, "settings.ini"); var marker = Path.Combine(cfgDir, "sanctuary_gfx.txt");
            if (File.Exists(marker)) return;
            Directory.CreateDirectory(cfgDir);
            var t = File.Exists(ini) ? File.ReadAllText(ini) : "";
            if (t.Length > 0) File.Copy(ini, ini + ".sanctuary.bak", true);
            t = DuckSetIni(t, "Main", "StartFullscreen", "true");
            t = DuckSetIni(t, "GPU", "ResolutionScale", "3");
            t = DuckSetIni(t, "GPU", "PGXPEnable", "true");
            t = DuckSetIni(t, "Display", "ShowOSDMessages", "false");
            File.WriteAllText(ini, t);
            File.WriteAllText(marker, DateTime.Now.ToString("s"));
            LogAdd("DuckStation : graphisme réglé (plein écran, x3, PGXP, messages masqués)");
        }
        catch (Exception ex) { LogAdd("DuckStation : réglage du graphisme impossible (" + ex.Message + ")"); }
    }

    /// <summary>Change (ou ajoute) une clé dans une section d'un fichier ini.</summary>
    static string DuckSetIni(string t, string section, string key, string value)
    {
        t = t.Replace("\r\n", "\n");
        var sec = Regex.Match(t, @"^\[" + Regex.Escape(section) + @"\][ \t]*\n(?<body>(?:(?!\[).*\n?)*)", RegexOptions.Multiline);
        var line = key + " = " + value;
        if (!sec.Success) return t + (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + "[" + section + "]\n" + line + "\n";
        var body = sec.Groups["body"];
        var rx = new Regex(@"^" + Regex.Escape(key) + @"[ \t]*=.*$", RegexOptions.Multiline);
        var m = rx.Match(body.Value);
        var nb = m.Success ? rx.Replace(body.Value, line, 1) : line + "\n" + body.Value;
        return t.Substring(0, body.Index) + nb + t.Substring(body.Index + body.Length);
    }
}
