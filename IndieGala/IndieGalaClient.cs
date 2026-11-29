using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;

namespace IndieGalaLibrary;

/// <summary>Résultat d'un scan de la bibliothèque IndieGala.</summary>
public sealed class IndieGalaScanResult
{
    /// <summary>Vrai si les jeux ont été récupérés. Sinon, <see cref="Message"/> explique pourquoi.</summary>
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    /// <summary>Tous les jeux de la bibliothèque, triés par nom.</summary>
    public IReadOnlyList<IndieGalaGame> Games { get; init; } = Array.Empty<IndieGalaGame>();
    /// <summary>Jeux apparus depuis le scan précédent (vide au tout premier scan).</summary>
    public IReadOnlyList<IndieGalaGame> NewGames { get; init; } = Array.Empty<IndieGalaGame>();
    public bool IsFirstScan { get; init; }
    /// <summary>Vrai si le scan express (sans navigateur) a été utilisé.</summary>
    public bool UsedFastPath { get; init; }
    public TimeSpan Duration { get; init; }
}

/// <summary>
/// Point d'entrée de la DLL : récupère la liste des jeux de la bibliothèque IndieGala de l'utilisateur.
///
/// À utiliser depuis le thread d'interface (WinForms/WPF) : la connexion et le scan avec navigateur
/// ouvrent une fenêtre (WebView2). Le premier scan passe par un navigateur invisible ; les suivants,
/// tant que le programme reste ouvert, sont lus directement en HTTP (quelques secondes).
/// </summary>
public sealed class IndieGalaClient
{
    string cookie = "";
    bool scanning;
    bool fastValidated;

    /// <param name="dataDirectory">Dossier où garder la session et la liste des jeux déjà vus
    /// (par défaut : %AppData%\IndieGalaLibrary).</param>
    public IndieGalaClient(string? dataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(dataDirectory)) Store.Dir = dataDirectory;
    }

    /// <summary>Ouvre ta bibliothèque IndieGala sur le jeu demandé et clique sur son bouton de téléchargement.</summary>
    public void OpenGameDownload(string gameName, IWin32Window? owner = null, Action? onDone = null)
    {
        var f = new InstallForm(gameName, onDone);
        if (owner == null) f.Show(); else f.Show(owner);
        f.Activate();
    }

    /// <summary>Oublie le compte actuel (session du navigateur, liste des jeux déjà vus) : la prochaine connexion peut se faire avec un autre compte.</summary>
    public void ResetAccount()
    {
        cookie = ""; fastValidated = false;
        try { var w = Path.Combine(Store.Dir, "webview"); if (Directory.Exists(w)) Directory.Delete(w, true); } catch { }
        try { foreach (var f in new[] { "known.json", "settings.json" }) { var p = Path.Combine(Store.Dir, f); if (File.Exists(p)) File.Delete(p); } } catch { }
    }

    /// <summary>Jeux enregistrés lors des scans précédents (sans rien lancer).</summary>
    public IReadOnlyList<IndieGalaGame> LoadSavedGames() =>
        Store.LoadKnown().Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// Affiche la page de connexion IndieGala (fenêtre simple) ; elle se ferme toute seule une fois connecté.
    /// Renvoie false si la fenêtre est fermée sans connexion.
    /// </summary>
    public bool Login(IWin32Window? owner = null)
    {
        using var f = new LoginForm(loginOnly: true);
        if (ShowForm(f, owner) != DialogResult.OK) return false;
        cookie = f.CookieHeader;
        return true;
    }

    /// <summary>
    /// Scanne la bibliothèque. Si la session a expiré et <paramref name="allowLoginPrompt"/> est vrai,
    /// la fenêtre de connexion s'ouvre, puis le scan reprend tout seul.
    /// </summary>
    public async Task<IndieGalaScanResult> ScanAsync(
        bool allowLoginPrompt = true, IWin32Window? owner = null,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (scanning) return Fail("Un scan est déjà en cours.");
        scanning = true;
        var sw = Stopwatch.StartNew();
        try
        {
            var settings = Store.LoadSettings();

            // 1) Scan express : lecture HTTP directe (possible après un premier scan réussi avec navigateur).
            if (cookie.Length > 0 && settings.FastOk)
            {
                try
                {
                    var fast = await FastScanner.ScanAsync(cookie, settings.LastCount, progress, cancellationToken);
                    if (fast != null) return Done(fast, true, sw);
                }
                catch (OperationCanceledException) { throw; }
                catch { /* on retombe sur le navigateur */ }
            }

            // 2) Navigateur invisible (session conservée), avec connexion si nécessaire.
            progress?.Report("Scan IndieGala…");
            var games = await BrowserScan(owner, allowLoginPrompt, retry: true);
            if (games == null)
                return Fail(allowLoginPrompt
                    ? "Connexion à IndieGala annulée ou aucun jeu trouvé."
                    : "Non connecté à IndieGala : appelle Login() ou autorise la fenêtre de connexion.");
            return Done(games, false, sw);
        }
        finally
        {
            scanning = false;
        }
    }

    async Task<Dictionary<string, IndieGalaGame>?> BrowserScan(IWin32Window? owner, bool allowLogin, bool retry)
    {
        using (var f = new LoginForm(auto: true, hidden: true))
        {
            if (await ShowFormAsync(f, owner) == DialogResult.OK)
            {
                cookie = f.CookieHeader;
                if (f.FastValidated) fastValidated = true;
                return f.Collected;
            }
        }

        if (allowLogin && retry)
        {
            using var login = new LoginForm(loginOnly: true);
            if (await ShowFormAsync(login, owner) != DialogResult.OK) return null;
            return await BrowserScan(owner, false, retry: false);
        }
        return null;
    }

    static DialogResult ShowForm(Form f, IWin32Window? owner) => owner == null ? f.ShowDialog() : f.ShowDialog(owner);

    /// <summary>
    /// Affiche la fenêtre SANS la rendre modale : une fenêtre modale désactive toutes les fenêtres de
    /// l'application (Sanctuary semblait « planté » pendant le scan invisible ou si la connexion passait derrière).
    /// </summary>
    static async Task<DialogResult> ShowFormAsync(Form f, IWin32Window? owner)
    {
        var tcs = new TaskCompletionSource<DialogResult>();
        f.FormClosed += (_, _) => tcs.TrySetResult(f.DialogResult);
        if (f.Opacity > 0) f.TopMost = true;               // la connexion passe devant Sanctuary, jamais derrière
        if (owner == null) f.Show(); else f.Show(owner);
        if (f.Opacity > 0) { f.Activate(); f.BringToFront(); }
        return await tcs.Task;
    }

    static IndieGalaScanResult Fail(string message) => new() { Success = false, Message = message };

    IndieGalaScanResult Done(Dictionary<string, IndieGalaGame> games, bool fast, Stopwatch sw)
    {
        var known = Store.LoadKnown();
        bool first = known.Count == 0;
        var news = first
            ? new List<IndieGalaGame>()
            : games.Where(kv => !known.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();

        foreach (var kv in games) known[kv.Key] = kv.Value;
        Store.SaveKnown(known);

        var s = Store.LoadSettings();
        s.LastCount = games.Count;
        if (fastValidated) s.FastOk = true;      // les prochains scans pourront se faire sans navigateur
        Store.SaveSettings(s);

        return new IndieGalaScanResult
        {
            Success = true,
            Games = games.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            NewGames = news,
            IsFirstScan = first,
            UsedFastPath = fast,
            Duration = sw.Elapsed
        };
    }
}
