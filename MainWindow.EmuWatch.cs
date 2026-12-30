using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RAWGame;

public partial class MainWindow
{
    readonly List<FileSystemWatcher> emuWatchers = new();
    readonly object emuWatchLock = new();
    string emuWatchSig = "";
    long emuWatchLastEvent;          // Environment.TickCount64 du dernier fichier détecté
    bool emuWatchPending, emuWatchLoop;

    /// <summary>Surveille les dossiers de ROM : dès qu'un jeu PS1 / PS2 / PSP… est déposé (ou retiré), il est relié à IGDB et classé dans sa collection (DuckStation, PCSX2…).</summary>
    void StartEmuWatch()
    {
        try
        {
            if (!OtherEmulators) return;
            RebuildEmuWatchers();
            if (emuCache.Entries.Count == 0 || StartupDue("emu", 6)) _ = Task.Run(async () => { try { await EmuScanAsync(); LogAdd("Surveillance ROM : scan au démarrage terminé"); } catch (Exception ex) { LogAdd("Surveillance ROM : " + ex.Message); } });          // scan complet au démarrage, au plus toutes les 6 h (le reste du temps : la liste déjà lue, et la surveillance des dossiers voit les ajouts)
            else LogAdd("Surveillance ROM : scan au démarrage évité (lu il y a moins de 6 h ; « Scanner les ROM » le refait).");
            _ = EmuWatchLoopAsync();
        }
        catch (Exception ex) { LogAdd("Surveillance ROM : " + ex.Message); }
    }

    List<string> EmuWatchDirs()
    {
        var dirs = new List<string>();
        var root = Emulators.RomRoot(cfg.RomRoot);
        if (root.Length > 0) dirs.Add(root);
        foreach (var kv in cfg.RomDirs) if (!string.IsNullOrWhiteSpace(kv.Value) && Directory.Exists(kv.Value)) dirs.Add(kv.Value);
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase)
                   .Where(d => !dirs.Any(o => !string.Equals(o, d, StringComparison.OrdinalIgnoreCase) && d.StartsWith(o.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                   .ToList();          // un dossier déjà couvert par un parent n'est pas surveillé deux fois
    }

    void RebuildEmuWatchers()
    {
        var dirs = EmuWatchDirs();
        var sig = string.Join("|", dirs.Select(d => d.ToLowerInvariant()));
        lock (emuWatchLock)
        {
            if (sig == emuWatchSig && emuWatchers.Count > 0) return;
            foreach (var w in emuWatchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
            emuWatchers.Clear(); emuWatchSig = sig;
            var exts = Emulators.All.SelectMany(d => d.Exts).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs)
            {
                try
                {
                    var w = new FileSystemWatcher(d) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                    void On(string path)
                    {
                        if (string.IsNullOrEmpty(path) || path.Contains("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)) return;
                        if (!exts.Contains(Path.GetExtension(path))) return;
                        emuWatchLastEvent = Environment.TickCount64; emuWatchPending = true;
                    }
                    w.Created += (_, e) => On(e.FullPath);
                    w.Renamed += (_, e) => On(e.FullPath);
                    w.Deleted += (_, e) => On(e.FullPath);
                    w.Error += (_, __) => { emuWatchLastEvent = Environment.TickCount64; emuWatchPending = true; };          // tampon saturé : on refait un passage complet
                    w.EnableRaisingEvents = true;
                    emuWatchers.Add(w);
                }
                catch (Exception ex) { LogAdd($"Surveillance ROM « {d} » : {ex.Message}"); }
            }
            LogAdd("Surveillance ROM : " + (emuWatchers.Count == 0 ? "aucun dossier" : string.Join(" ; ", dirs)));
        }
    }

    void EmuWatchKick() { emuWatchLastEvent = Environment.TickCount64; emuWatchPending = true; }

    /// <summary>Attend que la copie soit finie (quelques secondes sans nouveau fichier), puis lance le scan. Un passage de secours toutes les 5 minutes (disque réseau, dossier ajouté…).</summary>
    async Task EmuWatchLoopAsync()
    {
        if (emuWatchLoop) return; emuWatchLoop = true;
        long lastFull = Environment.TickCount64;
        while (true)
        {
            try
            {
                await Task.Delay(emuWatchPending ? 3000 : 20000);          // au repos : un réveil toutes les 20 s seulement
                if (Environment.TickCount64 - lastFull > 300000) { lastFull = Environment.TickCount64; EmuWatchKick(); }
                if (!emuWatchPending || Environment.TickCount64 - emuWatchLastEvent < 6000) continue;
                if (emuBusy) continue;
                emuWatchPending = false;
                await Dispatcher.InvokeAsync(RebuildEmuWatchers);
                var before = emuCache.Entries.Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                await EmuScanAsync();
                var added = emuCache.Entries.Where(e => !before.Contains(e.Path)).ToList();
                if (added.Count > 0)
                    LogAdd("Surveillance ROM : nouveau(x) jeu(x) classé(s) — " + string.Join(", ", added.Select(a => $"{a.Console.ToUpperInvariant()} « {a.Title} »")));
            }
            catch (Exception ex) { LogAdd("Surveillance ROM : " + ex.Message); }
        }
    }
}
