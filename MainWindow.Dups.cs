namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Jeux de la bibliothèque qui ressemblent à un jeu donné (même nom, nom qui commence pareil, même jaquette) ou dont le nom contient le texte cherché.</summary>
    internal List<Game> DupCandidates(Game g, string search = null)
    {
        var k = NormName(g.Name); var q = NormName(search);
        lock (lib.Lock)
        {
            return lib.Games.Values.Where(x => x.Id != g.Id && (
                    q.Length > 0 ? NormName(x.Name).Contains(q) :
                    (k.Length >= 3 && (NormName(x.Name) == k || (k.Length >= 5 && (NormName(x.Name).StartsWith(k) || k.StartsWith(NormName(x.Name)) && NormName(x.Name).Length >= 5)))
                     || (!string.IsNullOrWhiteSpace(g.Image) && g.Image == x.Image))))
                .OrderBy(x => x.Name).Take(30).ToList();
        }
    }

    /// <summary>Fusionne le jeu « drop » dans « keep » : plateformes, statut, note, genres et temps de jeu sont repris, puis « drop » est retiré de la bibliothèque et des collections.</summary>
    internal string MergeDuplicate(Game keep, Game drop)
    {
        if (keep == null || drop == null || keep.Id == drop.Id) return "Rien à fusionner.";
        double km = 0, dm = 0;
        try { km = PlayMinutesTotal(keep); dm = PlayMinutesTotal(drop); } catch { }
        lock (lib.Lock)
        {
            var targets = new List<Game> { keep };
            if (lib.Games.TryGetValue(keep.Id.ToString(), out var keepLib) && !ReferenceEquals(keepLib, keep)) targets.Add(keepLib);          // la copie affichée et celle de la bibliothèque
            foreach (var kp in targets)
            {
                kp.Platforms ??= new List<string>();
                foreach (var p in drop.Platforms ?? new()) if (!kp.Platforms.Contains(p)) kp.Platforms.Add(p);
                if (kp.Status == "owned" && !string.IsNullOrEmpty(drop.Status) && drop.Status != "owned") kp.Status = drop.Status;
                if (drop.MyRating > kp.MyRating) kp.MyRating = drop.MyRating;
                kp.Genres ??= new List<string>();
                if (kp.Genres.Count == 0) foreach (var ge in drop.Genres ?? new()) kp.Genres.Add(ge);
            }
            lib.Games.Remove(drop.Id.ToString());
        }
        if (dm > km) { try { SetManualPlay(keep, dm); } catch { } }
        if (NormName(drop.Name) != NormName(keep.Name) && !cfg.Excluded.Any(x => NormName(x) == NormName(drop.Name))) { cfg.Excluded.Add(drop.Name); try { cfg.Save(); } catch { } }          // le doublon ne revient pas à la prochaine synchronisation
        lib.Save();
        foreach (var c in colStore.Collections)
        {
            if (c.Games.RemoveAll(x => x.Id == drop.Id) > 0 && !c.Games.Any(x => x.Id == keep.Id)) c.Games.Add(keep.CloneForLibrary());
        }
        colStore.Updated = Fr.Now; colStore.Save(); platKeyMap = null;
        LogAdd("Doublon : « " + drop.Name + " » fusionné dans « " + keep.Name + " ».");
        Dispatcher.BeginInvoke(new Action(() => { try { BuildColList(); RefreshLibrary(); } catch { } }));
        return "✔ « " + drop.Name + " » fusionné dans ce jeu et retiré de la bibliothèque.";
    }
}
