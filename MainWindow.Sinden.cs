using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Sinden Lightgun : le logiciel Sinden (Lightgun.exe) est démarré tout seul avant un jeu au pistolet lancé depuis Sanctuary.</summary>
public partial class MainWindow
{
    internal static readonly Regex GunGames = new(@"time crisis|house of the dead|virtua cop|point blank|gun survivor|lethal enforcers|operation wolf|silent scope|crisis zone|police 911|ghost squad|razing storm|vampire night|confidential mission|link'?s crossbow|duck hunt|resident evil (the )?(dark|umbrella)|dead ?storm|area 51|gunblade|death crimson|maximum force|virtua squad|cabela|big buck|ninja assault|let'?s go (jungle|island)|crypt killer|corpse killer|mad dog|who shot johnny|space gun|jurassic park arcade|lost world arcade|terminator 2 arcade|dino stalker|dead aim|ghoul panic|elemental gearbolt|project horned owl|policenauts|resident evil (the )?(umbrella|darkside) chronicles|dead space extraction|overkill|ghost squad|razing storm|gunvari|die hard trilogy|terminator salvation|aliens extermination|heavy fire|transformers.*human alliance|operation (wolf|thunderbolt)|beach head|hogan'?s alley|wild gunman|blue estate|nerf n-?strike|pirates.*dead storm|dead storm pirates|rambo|time crisis|gun(blade| survivor)|virtua cop|house of the dead|sinden", RegexOptions.IgnoreCase);

    /// <summary>Cherche Lightgun.exe : dossier indiqué à la main (1re ligne de sinden_dir.txt), puis emplacements habituels.</summary>
    internal static string SindenExe()
    {
        try
        {
            var roots = new List<string>();
            var f = Path.Combine(Paths.Data, "sinden_dir.txt");
            if (File.Exists(f)) { var l = File.ReadAllLines(f).FirstOrDefault(x => x.Trim().Length > 0)?.Trim().Trim('"'); if (!string.IsNullOrEmpty(l)) roots.Add(l); }
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            roots.AddRange(new[] { @"C:\Sinden", @"C:\Sinden Lightgun", @"D:\Sinden", @"F:\Sinden", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(docs, "Sinden"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") });
            foreach (var r in roots.Where(Directory.Exists))
            {
                var direct = Path.Combine(r, "Lightgun.exe"); if (File.Exists(direct)) return direct;
                var hit = Directory.EnumerateFiles(r, "Lightgun.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault();
                if (hit != null) return hit;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Démarre le logiciel Sinden si le jeu est un jeu au pistolet (liste de titres connus, ou toujours si le fichier sinden_toujours.txt existe). Sans effet si Sinden n'est pas installé.</summary>
    void StartSindenFor(Game g, EmuEntry entry)
    {
        try
        {
            bool always = File.Exists(Path.Combine(Paths.Data, "sinden_toujours.txt"));
            if (!always && !GunGames.IsMatch(entry.Title ?? "") && !GunGames.IsMatch(g?.Name ?? "")) return;
            if (Process.GetProcessesByName("Lightgun").Length > 0) return;          // déjà lancé
            var exe = SindenExe();
            if (exe == null) { LogAdd("Sinden : Lightgun.exe introuvable (indique son dossier sur la 1re ligne de " + Path.Combine(Paths.Data, "sinden_dir.txt") + ")"); return; }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            LogAdd("Sinden : logiciel démarré pour « " + entry.Title + " »");
            System.Threading.Thread.Sleep(2500);          // le temps que le pistolet et sa bordure s'affichent
        }
        catch (Exception ex) { LogAdd("Sinden : " + ex.Message); }
    }
}
