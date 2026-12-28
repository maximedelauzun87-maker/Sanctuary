using System.Diagnostics;
using System.IO;
using System.Text;

namespace RAWGame;

public partial class MainWindow
{
    static readonly int[][] CemuMap =
    {
        new[] { 1, 12 }, new[] { 2, 13 }, new[] { 3, 14 }, new[] { 5, 8 }, new[] { 6, 9 }, new[] { 7, 42 }, new[] { 8, 43 }, new[] { 9, 4 }, new[] { 10, 5 },
        new[] { 12, 0 }, new[] { 13, 1 }, new[] { 14, 2 }, new[] { 15, 3 }, new[] { 16, 6 }, new[] { 17, 7 }, new[] { 18, 39 }, new[] { 19, 45 }, new[] { 20, 44 },
        new[] { 21, 38 }, new[] { 22, 41 }, new[] { 23, 47 }, new[] { 24, 46 }, new[] { 25, 40 }, new[] { 4, 15 },
    };

    static string CemuProfile(int index)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<emulated_controller>\n\t<type>Wii U Pro Controller</type>\n\t<profile>Sanctuary XInput</profile>\n\t<controller>\n\t\t<api>XInput</api>\n");
        sb.Append("\t\t<uuid>" + index + "</uuid>\n\t\t<display_name>Controller " + (index + 1) + "</display_name>\n\t\t<rumble>0</rumble>\n");
        sb.Append("\t\t<axis>\n\t\t\t<deadzone>0.15</deadzone>\n\t\t\t<range>1</range>\n\t\t</axis>\n\t\t<rotation>\n\t\t\t<deadzone>0.15</deadzone>\n\t\t\t<range>1</range>\n\t\t</rotation>\n\t\t<trigger>\n\t\t\t<deadzone>0.15</deadzone>\n\t\t\t<range>1</range>\n\t\t</trigger>\n\t\t<mappings>\n");
        foreach (var m in CemuMap) sb.Append("\t\t\t<entry>\n\t\t\t\t<mapping>" + m[0] + "</mapping>\n\t\t\t\t<button>" + m[1] + "</button>\n\t\t\t</entry>\n");
        sb.Append("\t\t</mappings>\n\t</controller>\n</emulated_controller>\n");
        return sb.ToString();
    }

    /// <summary>Cemu : manettes XInput n° 1 à 4 = joueurs 1 à 4 (Wii U Pro Controller, même réglage de boutons que ton profil de boutons). Un fichier controllerN.xml déjà présent n'est jamais modifié.</summary>
    void PrepareCemuPads(string exe)
    {
        try
        {
            if (Process.GetProcessesByName("Cemu").Length > 0) return;          // déjà ouvert
            var dir = Path.GetDirectoryName(exe);
            var cands = new[]
            {
                Path.Combine(dir, "portable", "controllerProfiles"),
                Path.Combine(dir, "controllerProfiles"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cemu", "controllerProfiles"),
            };
            var prof = cands.FirstOrDefault(Directory.Exists);
            if (prof == null) return;          // Cemu n'a pas encore créé son dossier de réglages : on attend son premier lancement
            int n = 0;
            for (int i = 0; i < 4; i++)
            {
                var f = Path.Combine(prof, "controller" + i + ".xml");
                if (File.Exists(f)) continue;
                File.WriteAllText(f, CemuProfile(i), new UTF8Encoding(false));
                n++;
            }
            if (n > 0) LogAdd("Cemu : " + n + " manette(s) XInput ajoutée(s) (joueurs 1 à 4, manettes déjà réglées conservées).");
        }
        catch { }
    }
}
