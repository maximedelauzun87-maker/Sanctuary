using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace StoveGames;

/// <summary>
/// Lit la liste des jeux d'un compte STOVE à partir de la page de profil
/// (STOVE ne propose pas d'API publique pour la bibliothèque d'un joueur).
///
/// À utiliser sur le thread de l'interface : un CoreWebView2 est lié à ce thread.
/// L'utilisateur doit être connecté à STOVE dans le navigateur WebView2 fourni.
/// </summary>
public sealed class StoveScanner
{
    // Lit les cartes de jeux affichées sur la page (nom, genre, temps de jeu, lien de la fiche)
    const string ExtractScript = @"
(() => {
  const out = [];
  const seen = new Set();
  document.querySelectorAll('a[href*=""/games/""]').forEach(a => {
    const href = a.href;
    const m = href.match(/store\.onstove\.com\/.*\/games\/(\d+)/);
    if (!m || seen.has(m[1])) return;
    const card = a.parentElement;
    if (!card) return;
    const name = ((card.querySelector('strong') || {}).textContent || a.textContent || '').trim();
    if (!name) return;
    const spans = [...card.querySelectorAll('span')].map(s => s.textContent.trim()).filter(Boolean);
    const playIcon = card.querySelector('[class*=""play-round""]');
    let play = playIcon && playIcon.parentElement ? playIcon.parentElement.textContent.trim() : '';
    if (!play) play = spans.find(s => /played/i.test(s)) || '';
    const genre = spans.find(s => s !== name && s !== play) || '';
    seen.add(m[1]);
    out.push({ Nom: name, Genre: genre, TempsDeJeu: play.replace(/\s*played/i, ''), Id: m[1], Url: href });
  });
  return JSON.stringify(out);
})()";

    // Cherche, dans la page, le lien « MY Home » du compte connecté
    const string FindAccountScript = @"
(() => {
  const a = [...document.querySelectorAll('a[href]')].find(x =>
    /my\s*home|my\s*page|my\s*profile/i.test(x.textContent) &&
    /profile\.onstove\.com\/[^\/]+\/\d+/.test(x.href));
  if (!a) return '';
  return a.href.match(/profile\.onstove\.com\/[^\/]+\/(\d+)/)[1];
})()";

    readonly CoreWebView2 _core;
    readonly SemaphoreSlim _gate = new(1, 1);
    string? _lastAccount;

    /// <summary>Déclenché quand un numéro de compte est repéré (page de profil ouverte, scan…).</summary>
    public event Action<string>? AccountDetected;

    /// <summary>Dernier compte repéré, ou null.</summary>
    public string? CurrentAccount => _lastAccount;

    public StoveScanner(CoreWebView2 core)
    {
        _core = core ?? throw new ArgumentNullException(nameof(core));
        _core.SourceChanged += (_, _) =>
        {
            var id = ParseAccount(_core.Source);
            if (id != null) Remember(id);
        };
    }

    void Remember(string id)
    {
        if (_lastAccount == id) return;
        _lastAccount = id;
        AccountDetected?.Invoke(id);
    }

    /// <summary>Accepte le numéro de profil seul, ou une adresse de profil STOVE contenant ce numéro.</summary>
    public static string? ParseAccount(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        input = input.Trim();
        var m = Regex.Match(input, @"profile\.onstove\.com/[^/]+/(\d+)");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(input, @"^\d{3,}$");
        return m.Success ? m.Value : null;
    }

    /// <summary>Détecte le compte connecté (adresse actuelle, redirection du profil, ou lien « MY Home »).</summary>
    public async Task<string?> DetectAccountAsync(CancellationToken ct = default)
    {
        var known = ParseAccount(_core.Source);
        if (known != null) { Remember(known); return known; }

        await NavigateAsync("https://profile.onstove.com/", ct);

        for (int i = 0; i < 6; i++)
        {
            ct.ThrowIfCancellationRequested();

            var fromUrl = ParseAccount(_core.Source);
            if (fromUrl != null) { Remember(fromUrl); return fromUrl; }

            var raw = await _core.ExecuteScriptAsync(FindAccountScript);
            var hit = JsonSerializer.Deserialize<string>(raw) ?? "";
            if (hit.Length > 0) { Remember(hit); return hit; }

            await Task.Delay(1000, ct);
        }
        return null;
    }

    /// <summary>
    /// Scanne les jeux du compte.
    /// <paramref name="accountOrUrl"/> : numéro de profil ou adresse de profil ; si null, le compte est détecté automatiquement.
    /// </summary>
    /// <exception cref="ArgumentException">Compte fourni invalide.</exception>
    /// <exception cref="AccountNotFoundException">Aucun compte détecté.</exception>
    public async Task<IReadOnlyList<OwnedGame>> ScanAsync(
        string? accountOrUrl = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            string? id = null;
            if (!string.IsNullOrWhiteSpace(accountOrUrl))
            {
                id = ParseAccount(accountOrUrl)
                     ?? throw new ArgumentException(
                         "Compte invalide : donne le numéro du profil ou l'adresse de la page de profil STOVE.",
                         nameof(accountOrUrl));
            }

            id ??= _lastAccount;
            if (id == null)
            {
                progress?.Report("Détection du compte…");
                id = await DetectAccountAsync(ct);
            }
            if (id == null) throw new AccountNotFoundException();
            Remember(id);

            progress?.Report("Ouverture de la page de profil…");
            await NavigateAsync($"https://profile.onstove.com/en/{id}/products", ct);

            // Attend que les jeux s'affichent (et défile pour charger les suivants)
            var found = new List<OwnedGame>();
            int previous = -1, stable = 0;
            for (int i = 0; i < 15; i++)
            {
                ct.ThrowIfCancellationRequested();
                await _core.ExecuteScriptAsync("window.scrollTo(0, document.body.scrollHeight)");
                await Task.Delay(800, ct);

                found = await ReadGamesAsync();
                progress?.Report($"Lecture de la liste… {found.Count} jeu(x) trouvé(s)");

                stable = (found.Count > 0 && found.Count == previous) ? stable + 1 : 0;
                previous = found.Count;
                if (stable >= 2) break;
            }
            await _core.ExecuteScriptAsync("window.scrollTo(0, 0)");
            return found;
        }
        finally
        {
            _gate.Release();
        }
    }

    async Task<List<OwnedGame>> ReadGamesAsync()
    {
        var raw = await _core.ExecuteScriptAsync(ExtractScript);
        var json = JsonSerializer.Deserialize<string>(raw) ?? "[]";
        return JsonSerializer.Deserialize<List<OwnedGame>>(json) ?? new();
    }

    async Task NavigateAsync(string url, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource();
        void Handler(object? s, CoreWebView2NavigationCompletedEventArgs e) => tcs.TrySetResult();

        _core.NavigationCompleted += Handler;
        try
        {
            _core.Navigate(url);
            await Task.WhenAny(tcs.Task, Task.Delay(20000, ct));
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            _core.NavigationCompleted -= Handler;
        }
    }
}
