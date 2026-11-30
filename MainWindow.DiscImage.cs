using System.Diagnostics;
using System.IO;

namespace RAWGame;

/// <summary>Jeu PC qui demande son disque : l'image .iso du disque d'origine (Téléchargements, dossier Abandonware…) est montée comme un lecteur virtuel au lancement.</summary>
public partial class MainWindow
{
    readonly List<string> mountedDiscs = new();

    static readonly HashSet<string> DiscNoise = new() { "the", "a", "an", "of", "and", "le", "la", "les", "de", "du", "des", "et", "pc", "dvd", "cd", "iso", "disc", "game", "edition", "en", "fr", "de" };

    static List<string> DiscWords(string t) =>
        System.Text.RegularExpressions.Regex.Split((t ?? "").ToLowerInvariant().Replace("'", "").Replace("’", ""), @"[^\p{L}\p{N}]+")
            .Where(w => w.Length > 0 && !DiscNoise.Contains(w)).Distinct().ToList();

    /// <summary>Image disque (.iso) du jeu : choisie à la main (disc_images), sinon trouvée dans Téléchargements / dossier Abandonware d'après le nom du jeu.</summary>
    string FindDiscImage(Game g)
    {
        try
        {
            cfg.DiscImages ??= new();
            if (cfg.DiscImages.TryGetValue(NormName(g.Name), out var fixedPath) && File.Exists(fixedPath)) return fixedPath;
            var words = DiscWords(g.Name);
            if (words.Count == 0) return null;
            var roots = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") };
            if (!string.IsNullOrWhiteSpace(cfg.AbanGames)) roots.Add(cfg.AbanGames);
            foreach (var root in roots.Where(Directory.Exists))
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(root, "*.iso", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }); }
                catch { continue; }
                foreach (var f in files)
                {
                    var fw = DiscWords(Path.GetFileNameWithoutExtension(f));
                    if (fw.Contains("ps3") || fw.Contains("ps2") || fw.Contains("psp") || fw.Contains("xbox")) continue;          // pas une image de console
                    var key = words.Where(w => w.Length > 2 && !w.All(char.IsDigit)).ToList();
                    if (key.Count > 0 && key.All(w => fw.Contains(w))) return f;
                }
            }
        }
        catch (Exception ex) { LogAdd("Image disque : " + ex.Message); }
        return null;
    }

    /// <summary>Monte l'image .iso du jeu (Windows, sans logiciel en plus). Rien à faire si aucune image n'est trouvée.</summary>
    void MountDiscFor(Game g)
    {
        try
        {
            var iso = FindDiscImage(g);
            if (iso == null) return;
            if (mountedDiscs.Contains(iso, StringComparer.OrdinalIgnoreCase)) return;
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Mount-DiskImage -ImagePath '{iso.Replace("'", "''")}'\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
            using var p = Process.Start(psi);
            if (p == null) return;
            if (!p.WaitForExit(20000)) { LogAdd("Image disque : le montage prend trop de temps."); return; }
            if (p.ExitCode != 0) { LogAdd("Image disque : montage impossible (" + p.StandardError.ReadToEnd().Trim() + ")"); return; }
            mountedDiscs.Add(iso);
            LogAdd($"Image disque montée : « {Path.GetFileName(iso)} » pour « {g.Name} ».");
            SetStatus($"💿 Disque « {Path.GetFileName(iso)} » monté comme lecteur virtuel.");
            Thread.Sleep(1200);          // laisse à Windows le temps d'attribuer la lettre du lecteur
        }
        catch (Exception ex) { LogAdd("Image disque : " + ex.Message); }
    }

    /// <summary>Démonte les images montées par Sanctuary (à la fermeture).</summary>
    void DismountDiscs()
    {
        foreach (var iso in mountedDiscs.ToList())
        {
            try
            {
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Dismount-DiskImage -ImagePath '{iso.Replace("'", "''")}'\"") { CreateNoWindow = true, UseShellExecute = false };
                using var p = Process.Start(psi); p?.WaitForExit(8000);
            }
            catch { }
        }
        mountedDiscs.Clear();
    }
}
