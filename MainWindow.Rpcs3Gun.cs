using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>RPCS3 + pistolet : pour Time Crisis Razing Storm / Time Crisis 4 / Deadstorm Pirates, crée une fois un réglage propre au jeu (config\custom_configs\config_SERIE.yml) : « Write Color Buffers » (écran blanc de Time Crisis 4) et le PlayStation Move piloté par la souris (donc le Sinden). Jamais écrasé.</summary>
    void PrepareRpcs3Gun(string exe, Rpcs3Entry entry)
    {
        try
        {
            if (entry == null || !Regex.IsMatch((entry.Title ?? "") + " " + Path.GetFileName(entry.Path ?? ""), @"time crisis|razing storm|dead ?storm", RegexOptions.IgnoreCase)) return;
            var serial = (entry.Serial ?? "").Trim();
            if (!Regex.IsMatch(serial, @"^[A-Z]{4}\d{5}$")) { LogAdd("RPCS3 : numéro de série du jeu inconnu, réglage pistolet non créé"); return; }
            var dir = Path.Combine(Path.GetDirectoryName(exe), "config", "custom_configs");
            var f = Path.Combine(dir, "config_" + serial + ".yml");
            if (File.Exists(f)) return;          // déjà réglé (par toi ou par Sanctuary) : on n'y touche pas
            Directory.CreateDirectory(dir);
            File.WriteAllText(f, "Video:\n  Write Color Buffers: true\nInput/Output:\n  Move: Mouse\n");
            LogAdd("RPCS3 : réglage pistolet créé pour " + serial + " (Move = souris, Write Color Buffers). Joueur 1 : à mettre en Motion Controller dans RPCS3 si le tir ne répond pas.");
        }
        catch (Exception ex) { LogAdd("RPCS3 pistolet : " + ex.Message); }
    }
}
