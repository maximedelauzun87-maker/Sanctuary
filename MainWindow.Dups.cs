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
        }
        try          // les plateformes réunies sont gardées dans les modifications manuelles : IGDB ne les écrase plus à la prochaine lecture
        {
            var cur = MetaOverrides.Get(keep.Id); var dov = MetaOverrides.Get(drop.Id);
            var plats = (cur?.Platforms ?? new List<string>()).ToList();
            foreach (var p in keep.Platforms ?? new()) if (!plats.Contains(p)) plats.Add(p);
            foreach (var p in dov?.Platforms ?? new()) if (!plats.Contains(p)) plats.Add(p);
            var tgt = string.IsNullOrWhiteSpace(cur?.Target) ? dov?.Target : cur.Target;
            MetaOverrides.Set(keep.Id, new MetaEdit { Name = cur?.Name, Released = cur?.Released, Genres = cur?.Genres, Platforms = plats, Image = cur?.Image, Description = cur?.Description, Target = tgt });
            MetaOverrides.Set(drop.Id, null);
            MetaOverrides.Apply(keep);
            lock (lib.Lock) { if (lib.Games.TryGetValue(keep.Id.ToString(), out var kl)) MetaOverrides.Apply(kl); }
            foreach (var c in colStore.Collections) foreach (var cg in c.Games.Where(x => x.Id == keep.Id)) MetaOverrides.Apply(cg);
            ApplyLaunch(keep);
        }
        catch { }
        if (dm > km) { try { SetManualPlay(keep, dm); } catch { } }
        if (NormName(drop.Name) != NormName(keep.Name) && !cfg.Excluded.Any(x => NormName(x) == NormName(drop.Name))) { cfg.Excluded.Add(drop.Name); try { cfg.Save(); } catch { } }          // le doublon ne revient pas à la prochaine synchronisation
        lib.Save();
        foreach (var c in colStore.Collections)          // le jeu gardé prend la place de l'autre dans ses collections
            if (c.Games.Any(x => x.Id == drop.Id) && !c.Games.Any(x => x.Id == keep.Id)) c.Games.Add(keep.CloneForLibrary());
        colStore.Updated = Fr.Now; colStore.Save(); platKeyMap = null;
        RemoveGame(drop);          // comme « Retirer de ma bibliothèque » : jeu oublié (sinon la synchro IGDB le remet), retiré des collections et de IGDB
        LogAdd("Doublon : « " + drop.Name + " » fusionné dans « " + keep.Name + " ».");
        Dispatcher.BeginInvoke(new Action(() => { try { BuildColList(); } catch { } }));
        return "✔ « " + drop.Name + " » fusionné dans ce jeu et retiré de la bibliothèque.";
    }
}
