using System.IO;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Un jeu dont tous les succès sont débloqués passe en « 100 % complété ». Chaque jeu n'est traité qu'une fois (fichier autobeat.txt) : si tu changes son statut ensuite, Sanctuary n'y retouche plus.</summary>
    void AutoBeatFromAch()
    {
        var file = Path.Combine(Paths.Data, "autobeat.txt");
        var seen = new HashSet<string>();
        try { if (File.Exists(file)) foreach (var l in File.ReadAllLines(file)) if (l.Trim().Length > 0) seen.Add(l.Trim()); } catch { }
        var done = new HashSet<string>();
        foreach (var a in achStore.AllGames) if (a.Total > 0 && a.Earned >= a.Total) done.Add(NormName(a.Name));
        if (done.Count == 0) return;
        var changed = new List<Game>();
        lock (lib.Lock)
        {
            foreach (var e in lib.Games.Values)
            {
                if (e.Status == "beat" || !done.Contains(NormName(e.Name))) continue;
                var key = e.Id.ToString();
                if (!seen.Add(key)) continue;
                e.Status = "beat"; e.Dirty = true; changed.Add(e);
            }
        }
        try { File.WriteAllLines(file, seen); } catch { }
        if (changed.Count == 0) return;
        var ids = changed.Select(x => x.Id).ToHashSet();
        foreach (var o in decGames.Concat(colGames).Concat(calGames).Concat(bibGames).Where(x => ids.Contains(x.Id))) o.Status = "beat";
        lib.Save();
        LogAdd("Succès : " + changed.Count + " jeu(x) passé(s) en « 100 % complété » (tous les succès débloqués) : " + string.Join(", ", changed.Take(8).Select(x => x.Name)) + (changed.Count > 8 ? "…" : ""));
        SetStatus("🏆 " + changed.Count + " jeu(x) terminé(s) à 100 % d'après tes succès.");
        var push = changed.Take(40).Select(x => x.Id).ToList();
        _ = Task.Run(async () => { foreach (var id in push) { try { await PushAsync(id, "beat"); } catch { } await Task.Delay(400); } });
        Dispatcher.BeginInvoke(new Action(() => { try { if (page == "bib") RefreshLibrary(); } catch { } }));
    }
}
