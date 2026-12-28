namespace RAWGame;

/// <summary>Données des pastilles du Big Picture : avancement des succès et région du fichier d'émulation.</summary>
public partial class MainWindow
{
    /// <summary>Succès débloqués / total du jeu (d'après les succès déjà lus), ou null s'il n'y en a pas.</summary>
    internal (int Earned, int Total)? AchProgress(Game g)
    {
        try
        {
            var k = NormName(g.Name);
            var a = achStore.AllGames.Where(x => NormName(x.Name) == k && x.Total > 0).OrderByDescending(x => x.Total).FirstOrDefault();
            return a == null ? null : (a.Earned, a.Total);
        }
        catch { return null; }
    }

    /// <summary>Région du fichier d'un jeu d'émulation (Europe, USA, Japon…), ou null si on ne peut pas la lire.</summary>
    internal string EmuRegionOf(Game g)
    {
        try { var en = EmuEntryOf(g); return en == null ? null : RaFileRegion(en); }
        catch { return null; }
    }
}
