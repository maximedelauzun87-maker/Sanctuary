using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Dossier des sauvegardes : la 1re ligne de %APPDATA%\Sanctuary\backup_dir.txt si elle existe, sinon Documents\Sanctuary Sauvegardes.</summary>
    static string BackupRoot()
    {
        try
        {
            var f = Path.Combine(Paths.Data, "backup_dir.txt");
            if (File.Exists(f)) { var l = File.ReadAllLines(f).FirstOrDefault(x => x.Trim().Length > 0)?.Trim(); if (!string.IsNullOrEmpty(l)) return l; }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Sanctuary Sauvegardes");
    }

    /// <summary>Dossiers de parties de l'émulateur (cartes mémoire, sauvegardes, états) qui existent sur ce PC.</summary>
    static List<string> EmuSaveDirs(string label, string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var c = new List<string>();
        switch (label)
        {
            case "DuckStation":
                {
                    bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "settings.ini"));
                    var root = portable ? dir : Path.Combine(docs, "DuckStation");
                    c.Add(Path.Combine(root, "memcards")); c.Add(Path.Combine(root, "savestates"));
                    break;
                }
            case "PCSX2":
                {
                    bool portable = File.Exists(Path.Combine(dir, "portable.ini")) || File.Exists(Path.Combine(dir, "portable.txt"));
                    var root = portable ? dir : Path.Combine(docs, "PCSX2");
                    c.Add(Path.Combine(root, "memcards")); c.Add(Path.Combine(root, "sstates"));
                    break;
                }
            case "Dolphin":
                if (File.Exists(Path.Combine(dir, "portable.txt"))) { c.Add(Path.Combine(dir, "User", "GC")); c.Add(Path.Combine(dir, "User", "Wii")); c.Add(Path.Combine(dir, "User", "StateSaves")); }
                else foreach (var r in new[] { Path.Combine(docs, "Dolphin Emulator"), Path.Combine(app, "Dolphin Emulator") }) { c.Add(Path.Combine(r, "GC")); c.Add(Path.Combine(r, "Wii")); c.Add(Path.Combine(r, "StateSaves")); }
                break;
            case "Cemu":
                foreach (var r in new[] { Path.Combine(dir, "mlc01"), Path.Combine(app, "Cemu", "mlc01") }) c.Add(Path.Combine(r, "usr", "save"));
                break;
            case "RPCS3":
                c.Add(Path.Combine(dir, "dev_hdd0", "home"));
                break;
            case "RetroArch":
                c.Add(Path.Combine(dir, "saves")); c.Add(Path.Combine(dir, "states"));
                break;
            case "PPSSPP":
                foreach (var r in new[] { Path.Combine(dir, "memstick"), Path.Combine(docs, "PPSSPP") }) { c.Add(Path.Combine(r, "PSP", "SAVEDATA")); c.Add(Path.Combine(r, "PSP", "PPSSPP_STATE")); }
                break;
        }
        return c.Where(Directory.Exists).Distinct().ToList();
    }

    /// <summary>Avant le lancement d'un jeu : copie zippée des parties de l'émulateur (au plus une fois toutes les 12 h par émulateur, 5 copies gardées). Travail en arrière-plan, le jeu n'attend pas.</summary>
    void BackupEmuSaves(string label, string exe)
    {
        try
        {
            var dirs = EmuSaveDirs(label, exe);
            if (dirs.Count == 0) return;
            Task.Run(() =>
            {
                try
                {
                    var target = Path.Combine(BackupRoot(), label);
                    Directory.CreateDirectory(target);
                    var old = Directory.GetFiles(target, "*.zip").OrderByDescending(f => f).ToList();
                    if (old.Count > 0 && (DateTime.Now - File.GetLastWriteTime(old[0])).TotalHours < 12) return;
                    long total = 0;
                    foreach (var d in dirs) foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) { try { total += new FileInfo(f).Length; } catch { } }
                    if (total == 0) return;
                    if (total > 3L * 1024 * 1024 * 1024) { LogAdd("Sauvegardes : " + label + " ignoré (plus de 3 Go de parties)."); return; }
                    var zip = Path.Combine(target, DateTime.Now.ToString("yyyy-MM-dd_HH-mm") + ".zip");
                    int n = 0;
                    using (var za = ZipFile.Open(zip, ZipArchiveMode.Create))
                        for (int i = 0; i < dirs.Count; i++)
                            foreach (var f in Directory.EnumerateFiles(dirs[i], "*", SearchOption.AllDirectories))
                            {
                                try
                                {
                                    var entry = za.CreateEntry(i + "_" + Path.GetFileName(dirs[i]) + "/" + Path.GetRelativePath(dirs[i], f).Replace('\\', '/'), CompressionLevel.Fastest);
                                    using var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                                    using var dst = entry.Open();
                                    src.CopyTo(dst); n++;
                                }
                                catch { }
                            }
                    foreach (var f in Directory.GetFiles(target, "*.zip").OrderByDescending(x => x).Skip(5)) { try { File.Delete(f); } catch { } }
                    LogAdd("Sauvegardes : " + label + " → " + n + " fichier(s) copiés dans " + target);
                }
                catch (Exception ex) { LogAdd("Sauvegardes : " + label + " : " + ex.Message); }
            });
        }
        catch { }
    }
}
