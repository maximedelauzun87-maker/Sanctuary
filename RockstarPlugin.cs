// Façade « plugin » à appeler depuis Sanctuary (ou tout autre programme .NET 8 Windows).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RockstarScan;

/// <summary>
/// Lire la bibliothèque Rockstar et installer des jeux.
/// - une seule opération à la fois (évite que deux automatisations se marchent dessus) ;
/// - annulation possible (CancellationToken) ;
/// - mémorise la dernière lecture : on peut installer par nom approximatif, sans accents ni majuscules ;
/// - saute les jeux déjà installés.
/// </summary>
public sealed class RockstarPlugin : IDisposable
{
    public const string Version = "1.1";

    private readonly SemaphoreSlim _verrou = new SemaphoreSlim(1, 1);
    private List<RockstarGame> _cache = new List<RockstarGame>();

    /// <summary>Messages d'avancement (affiche-les dans ton journal / ta barre d'état).</summary>
    public event Action<string> Message;

    /// <summary>true pendant une lecture ou une installation.</summary>
    public bool Occupe => _verrou.CurrentCount == 0;

    /// <summary>Résultat de la dernière lecture de la bibliothèque (vide tant qu'on n'a pas lu).</summary>
    public IReadOnlyList<RockstarGame> DerniereBibliotheque => _cache;

    /// <summary>true si la fenêtre du Rockstar Games Launcher existe (affichée, réduite ou dans la zone de notification).</summary>
    public bool LauncherEstLance() => Native.FindLauncher("Rockstar Games Launcher") != IntPtr.Zero;

    // ───────────────────────── Lecture ─────────────────────────

    /// <summary>Lit la bibliothèque du Rockstar Games Launcher.</summary>
    /// <exception cref="InvalidOperationException">Launcher non lancé.</exception>
    /// <exception cref="OperationCanceledException">Annulé via le token.</exception>
    public async Task<List<RockstarGame>> LireBibliothequeAsync(CancellationToken ct = default)
    {
        await _verrou.WaitAsync(ct);
        try
        {
            if (!LauncherEstLance())
                throw new InvalidOperationException("Le Rockstar Games Launcher n'est pas lancé. Lance-le, puis réessaie.");

            var jeux = await AttendreAsync(RockstarLibraryScanner.ScanAsync(NouveauProgress()), ct);
            _cache = jeux;
            return jeux.ToList();
        }
        finally { _verrou.Release(); }
    }

    // ───────────────────────── Installation ─────────────────────────

    /// <summary>
    /// Installe les jeux demandés, l'un après l'autre. Les noms peuvent être approximatifs si la bibliothèque
    /// a déjà été lue (« rdr2 » ne marche pas, mais « red dead » oui). Les jeux déjà installés sont sautés.
    /// Si on annule, les jeux restants reçoivent le message « Annulé ».
    /// </summary>
    public async Task<List<RockstarInstallResult>> InstallerAsync(IEnumerable<string> noms, CancellationToken ct = default)
    {
        var liste = (noms ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var resultats = new List<RockstarInstallResult>();

        await _verrou.WaitAsync(ct);
        try
        {
            if (!LauncherEstLance())
                throw new InvalidOperationException("Le Rockstar Games Launcher n'est pas lancé. Lance-le, puis réessaie.");

            var progress = NouveauProgress();
            for (int i = 0; i < liste.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    for (int j = i; j < liste.Count; j++)
                        resultats.Add(new RockstarInstallResult { Game = liste[j], Success = false, Message = "Annulé." });
                    break;
                }

                var connu = TrouverJeu(liste[i]);
                var nom = connu?.SidebarName ?? liste[i];

                if (connu != null && connu.EstInstalle)
                {
                    resultats.Add(new RockstarInstallResult { Game = nom, Success = true, Message = "Déjà installé." });
                    continue;
                }

                progress.Report($"── {nom} ──");
                RockstarInstallResult res;
                try { res = await AttendreAsync(RockstarLibraryScanner.InstallAsync(nom, progress), ct); }
                catch (OperationCanceledException) { res = new RockstarInstallResult { Game = nom, Success = false, Message = "Annulé." }; }
                resultats.Add(res);

                // La fenêtre « Installation du jeu » est entre les mains de l'utilisateur : on attend qu'il l'ait fermée.
                if (res.WaitingForUser)
                {
                    try { await AttendreAsync(Task.Run(() => Scanner.WaitDialogClosedAsync(m => progress.Report(m))), ct); }
                    catch (OperationCanceledException) { }
                }

                try { await Task.Delay(1500, ct); } catch (OperationCanceledException) { }
            }
            return resultats;
        }
        finally { _verrou.Release(); }
    }

    /// <summary>Installe un seul jeu.</summary>
    public async Task<RockstarInstallResult> InstallerAsync(string nom, CancellationToken ct = default)
        => (await InstallerAsync(new[] { nom }, ct)).FirstOrDefault()
           ?? new RockstarInstallResult { Game = nom, Success = false, Message = "Aucun nom donné." };

    /// <summary>Installe tous les jeux « Non installé » de la dernière lecture (lis d'abord la bibliothèque).</summary>
    public Task<List<RockstarInstallResult>> InstallerTousLesManquantsAsync(CancellationToken ct = default)
        => InstallerAsync(_cache.Where(g => !g.EstInstalle).Select(g => g.SidebarName).ToList(), ct);

    // ───────────────────────── Outils ─────────────────────────

    /// <summary>Retrouve un jeu de la dernière lecture par son nom (sans accents ni majuscules, nom partiel accepté).</summary>
    public RockstarGame TrouverJeu(string nom)
    {
        var n = Scanner.Norm(nom);
        if (n.Length == 0 || _cache.Count == 0) return null;
        return _cache.FirstOrDefault(g => Scanner.Norm(g.Title) == n)
            ?? _cache.FirstOrDefault(g => Scanner.Norm(g.Title).Contains(n))
            ?? _cache.FirstOrDefault(g => { var t = Scanner.Norm(g.Title); return t.Length > 3 && n.Contains(t); });
    }

    /// <summary>Dernière bibliothèque lue, en JSON (pratique pour la sauvegarder ou l'envoyer à une autre appli).</summary>
    public string ExporterJson()
        => JsonSerializer.Serialize(_cache, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    // Versions bloquantes, pour un code qui n'est pas async.
    public List<RockstarGame> LireBibliotheque() => Task.Run(() => LireBibliothequeAsync()).GetAwaiter().GetResult();
    public List<RockstarInstallResult> Installer(IEnumerable<string> noms) => Task.Run(() => InstallerAsync(noms)).GetAwaiter().GetResult();

    public void Dispose() => _verrou.Dispose();

    // ───────────────────────── Interne ─────────────────────────

    private IProgress<string> NouveauProgress() => new Progress<string>(m => Message?.Invoke(m));

    // Les routines du scanner ne prennent pas de token : on arrête d'attendre dès l'annulation.
    private static async Task<T> AttendreAsync<T>(Task<T> travail, CancellationToken ct)
    {
        if (!ct.CanBeCanceled) return await travail;

        var annule = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (ct.Register(() => annule.TrySetResult(true)))
        {
            if (await Task.WhenAny((Task)travail, annule.Task) != (Task)travail)
            {
                _ = travail.ContinueWith(t => { var _e = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new OperationCanceledException(ct);
            }
        }
        return await travail;
    }
}
