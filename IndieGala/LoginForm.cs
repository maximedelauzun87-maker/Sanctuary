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
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IndieGalaLibrary;

/// <summary>
/// Navigateur intégré (WebView2) sur indiegala.com.
/// Tu te connectes toi-même (le programme ne voit jamais ton mot de passe).
///
/// Détection des jeux :
///   - CALIBRÉE (recommandé) : tu cliques sur UN jeu, le programme apprend à reconnaître les « cartes »
///     de jeux et ne prend que celles-là, sur toutes les pages. Pas de menus, pas de suggestions.
///   - AUTO : choisit le groupe de cartes le plus grand de la page (surface totale).
///   - Repli (si aucune carte) : réponses réseau JSON + heuristiques HTML.
/// La session est conservée dans %AppData%\IndieGalaScanner\webview.
/// </summary>
internal class LoginForm : Form
{
    record CardDto(string n, string u);
    record CardsResult(string sel, List<CardDto> items);
    record ShowState(List<CardDto> items, bool nores, bool login);
    record FastResult(List<IndieGalaGame> Games, int Pages);

    const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36";

    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var c = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(UA);
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr,en;q=0.8");
        return c;
    }

    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly TextBox txtAddress = new() { Dock = DockStyle.Fill, ReadOnly = true };
    readonly Button btnLibrary = new() { Text = "Ma bibliothèque", AutoSize = true };
    readonly Button btnCalib = new() { Text = "🎯 Calibrer : cliquer sur un jeu", AutoSize = true };
    readonly Button btnCollect = new() { Text = "⬇ Récupérer tous mes jeux IndieGala", AutoSize = true };
    readonly Button btnDebug = new() { Text = "Diagnostic", AutoSize = true };
    readonly Button btnDone = new() { Text = "✔ Terminer", AutoSize = true };
    readonly Label lblInfo = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Text = "1) Connecte-toi à ton compte IndieGala.  2) Clique « Récupérer tous mes jeux » (toutes les pages sont lues toutes seules).  " +
               "3) Clique « Terminer »."
    };

    bool busy, calibrating;
    int cntNet, cntCards, cntText, lastCount;
    string cardSel = "";                                     // sélecteur appris par calibrage
    string autoSel = "";                                     // sélecteur trouvé automatiquement pendant ce scan
    readonly Dictionary<string, IndieGalaGame> netGames = new();      // jeux vus dans les réponses réseau (page courante)
    readonly HashSet<string> jsonKeys = new();               // noms de champs JSON vus (diagnostic, sans valeurs)
    readonly List<string> netLog = new();                    // URLs (sans paramètres) analysées

    public string CookieHeader { get; private set; } = "";
    public string PageUrl { get; private set; } = "";
    /// <summary>Vrai si la lecture HTTP directe a donné exactement les mêmes jeux que le navigateur (page 1).</summary>
    public bool FastValidated { get; private set; }
    public Dictionary<string, IndieGalaGame> Collected { get; } = new();

    readonly bool auto, hidden, loginOnly;

    /// <param name="auto">Scan automatique : lit tous les jeux puis se ferme tout seul.</param>
    /// <param name="hidden">Avec auto : fenêtre invisible (scan en arrière-plan, sans demander de connexion).</param>
    /// <param name="loginOnly">Fenêtre de connexion seule : se ferme toute seule dès que tu es connecté.</param>
    public LoginForm(bool auto = false, bool hidden = false, bool loginOnly = false)
    {
        this.auto = auto;
        this.hidden = hidden;
        this.loginOnly = loginOnly;
        Text = loginOnly ? "Connecte-toi à IndieGala"
             : auto ? "IndieGala : scan en cours…"
             : "IndieGala : connexion et récupération des jeux";
        if (auto && hidden) { Opacity = 0; ShowInTaskbar = false; }
        Width = 1280;
        Height = 800;
        StartPosition = FormStartPosition.CenterParent;
        cardSel = Store.LoadSettings().CardSelector ?? "";

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoSize = true };
        flow.Controls.AddRange(new Control[] { btnLibrary, btnCollect, btnDebug, btnDone });

        var bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 2, Padding = new Padding(6, 6, 6, 0) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.Controls.Add(flow, 0, 0);
        bar.Controls.Add(txtAddress, 1, 0);

        var info = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 0, 8, 0) };
        info.Controls.Add(lblInfo);

        Controls.Add(web);
        if (!loginOnly)
        {
            Controls.Add(info);
            Controls.Add(bar);
        }
        else
        {
            // Fenêtre de connexion simple : uniquement la page d'identification, sans barre ni boutons.
            Width = 520;
            Height = 760;
            MinimizeBox = false;
            MaximizeBox = false;
        }

        btnLibrary.Click += (_, _) => web.CoreWebView2?.Navigate("https://www.indiegala.com/library/showcase/1");
        btnCalib.Click += async (_, _) => await Calibrate();
        btnCollect.Click += async (_, _) => await CollectShowcase();
        btnDebug.Click += (_, _) => SaveDebug();
        btnDone.Click += async (_, _) => await Finish();
        Load += async (_, _) =>
        {
            await InitBrowser();
            if (web.CoreWebView2 == null) return;
            if (loginOnly) await LoginOnlyRun();
            else if (auto) await AutoRun();
        };
        if (loginOnly) Shown += (_, _) => Activate();
    }

    async Task InitBrowser()
    {
        try
        {
            // Options : évite que le navigateur ralentisse quand la fenêtre est invisible (scan en arrière-plan)
            var options = new CoreWebView2EnvironmentOptions(
                "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows " +
                "--disable-renderer-backgrounding --disable-background-timer-throttling");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Dir, "webview"), options);
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.SourceChanged += (_, _) => txtAddress.Text = web.Source?.ToString() ?? "";
            web.CoreWebView2.NavigationStarting += (_, _) => netGames.Clear();
            if (auto)
            {
                // Scan : ni images, ni vidéos, ni polices → pages beaucoup plus rapides à charger.
                web.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image);
                web.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Media);
                web.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Font);
                web.CoreWebView2.WebResourceRequested += (_, e) =>
                    e.Response = web.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Blocked", "");
            }
            else if (!loginOnly)
            {
                web.CoreWebView2.WebResourceResponseReceived += OnResponse;   // mode manuel seulement
            }
            if (!auto) web.CoreWebView2.Navigate("https://www.indiegala.com/login");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Impossible de démarrer le navigateur intégré (WebView2).\n" +
                "Installe le « Microsoft Edge WebView2 Runtime » (gratuit, déjà présent sur Windows 11) :\n" +
                "https://developer.microsoft.com/microsoft-edge/webview2/\n\n" + ex.Message,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    Task<string> Exec(string js) => web.CoreWebView2.ExecuteScriptAsync(js);

    // ------------------------------------------------------------------ réseau (repli)

    async void OnResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            string uri = e.Request.Uri;
            if (!uri.Contains("indiegala.com", StringComparison.OrdinalIgnoreCase)) return;
            if (Regex.IsMatch(uri, @"\.(js|css|png|jpe?g|gif|svg|webp|woff2?|ttf|ico|map|mp4|webm)(\?|$)", RegexOptions.IgnoreCase)) return;

            string ct = e.Response.Headers.Contains("Content-Type") ? e.Response.Headers.GetHeader("Content-Type") : "";
            if (!ct.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                !ct.Contains("html", StringComparison.OrdinalIgnoreCase) &&
                !ct.Contains("text", StringComparison.OrdinalIgnoreCase)) return;

            using var stream = await e.Response.GetContentAsync();
            if (stream == null) return;
            using var sr = new StreamReader(stream, Encoding.UTF8);
            string body = await sr.ReadToEndAsync();
            if (body.Length < 20) return;

            var found = new Dictionary<string, IndieGalaGame>();
            string trimmed = body.TrimStart();
            if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    JsonGames.Walk(doc.RootElement, found, jsonKeys);
                }
                catch { /* pas du JSON valide */ }
            }
            else if (ct.Contains("html", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var kv in LibraryScanner.ParseGames(body)) found.TryAdd(kv.Key, kv.Value);
            }

            if (netLog.Count < 400)
                netLog.Add($"{uri.Split('?')[0]}  [{ct.Split(';')[0]}]  jeux détectés : {found.Count}");
            foreach (var kv in found) netGames.TryAdd(kv.Key, kv.Value);
        }
        catch { /* une réponse illisible ne doit jamais faire planter l'appli */ }
    }

    // ------------------------------------------------------------------ scripts page

    const string ScrollScript = @"
(async () => {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  let last = -1, same = 0;
  for (let i = 0; i < 80; i++) {
    window.scrollTo(0, document.body.scrollHeight);
    document.querySelectorAll('*').forEach(e => { if (e.scrollHeight > e.clientHeight + 50 && getComputedStyle(e).overflowY !== 'visible') e.scrollTop = e.scrollHeight; });
    [...document.querySelectorAll('button,a,div[role=button]')]
      .filter(b => b.offsetParent !== null && /load more|show more|see more|voir plus|afficher plus|charger|more games|more items/i.test((b.innerText || '').trim()))
      .forEach(b => { try { b.click(); } catch (e) {} });
    await sleep(900);
    const h = document.body.scrollHeight + document.querySelectorAll('img').length;
    if (h === last) { if (++same >= 3) break; } else { same = 0; last = h; }
  }
  window.scrollTo(0, 0);
  return true;
})()";

    // Passe à la page suivante : bouton « suivant » (texte, flèche, aria-label, classe « next »)
    // OU pagination numérotée (clique sur le numéro qui suit la page active).
    const string NextScript = @"
(() => {
  const vis = e => e.offsetParent !== null && !/disabled|inactive/i.test(e.className || '') &&
                   !e.hasAttribute('disabled') && e.getAttribute('aria-disabled') !== 'true';
  const clickIt = e => { const a = e.matches('a,button') ? e : (e.querySelector('a,button') || e); a.click(); return true; };
  const isAct = e => /(^|[\s_-])(active|current|selected)([\s_-]|$)/i.test(e.className || '');
  const all = [...document.querySelectorAll('a,button,li,span')];
  const c = all.find(e => vis(e) && (
      e.getAttribute('rel') === 'next' ||
      /^\s*(next|next page|suivant|page suivante|›|»|>|→|▶)\s*$/i.test((e.innerText || '').trim()) ||
      /next|suivant/i.test(e.getAttribute('aria-label') || '') ||
      /(^|[\s_-])next([\s_-]|$)/i.test(e.className || '')));
  if (c) return clickIt(c);
  const num = e => /^\d{1,4}$/.test((e.innerText || '').trim());
  const nums = all.filter(e => vis(e) && num(e) && e.children.length <= 1);
  const active = all.find(e => num(e) && (isAct(e) || e.getAttribute('aria-current') || (e.parentElement && isAct(e.parentElement))));
  if (active) {
    const n = parseInt(active.innerText.trim(), 10);
    const target = nums.find(e => parseInt(e.innerText.trim(), 10) === n + 1);
    if (target) return clickIt(target);
  }
  return false;
})()";

    // CALIBRAGE : au prochain clic dans la page (bloqué pour ne pas ouvrir le jeu), remonte depuis l'élément
    // cliqué et retient le plus grand ancêtre qui est répété >= 4 fois et reste « petit » (= une carte de jeu).
    const string InstallCalScript = @"
(() => {
  window.__cal = undefined;
  const clean = s => (s || '').replace(/\s+/g, ' ').trim();
  const selOf = el => { let s = el.tagName.toLowerCase();
    [...el.classList].filter(c => !/^(active|current|selected|hover|focus|open|show|hidden|ng-|js-)/i.test(c)).forEach(c => s += '.' + CSS.escape(c));
    return s; };
  const handler = ev => {
    ev.preventDefault(); ev.stopPropagation(); ev.stopImmediatePropagation();
    document.removeEventListener('click', handler, true);
    let el = ev.target, best = '';
    while (el && el !== document.body && el !== document.documentElement) {
      const t = clean(el.innerText);
      if (t.length >= 500) break;
      const s = selOf(el);
      if (s.includes('.') || /^(li|article|tr)$/.test(s)) {
        let n = 0; try { n = document.querySelectorAll(s).length; } catch (e) {}
        if (n >= 4 && n <= 100 && t.length > 0) best = s;
      }
      el = el.parentElement;
    }
    window.__cal = best;
  };
  document.addEventListener('click', handler, true);
  return true;
})()";

    // Lit les jeux. Avec un sélecteur (calibré ou appris) : uniquement les éléments correspondants.
    // Sans sélecteur : choisit le groupe d'éléments répétés (>= 4, avec image) qui a la plus grande surface totale.
    const string CardsScript = @"
((sel) => {
  const noise = /^(library|download|redeem|steam|key|show key|copy|gift|details|more|home|login|logout|view|open|play|install)$/i;
  const price = /^[\d.,\s]*[€$£%]?\s*$/;
  const clean = s => (s || '').replace(/\s+/g, ' ').trim();
  const selOf = el => { let s = el.tagName.toLowerCase();
    [...el.classList].filter(c => !/^(active|current|selected|hover|focus|open|show|hidden|ng-|js-)/i.test(c)).forEach(c => s += '.' + CSS.escape(c));
    return s; };
  let els = [], used = sel;
  if (sel) { try { els = [...document.querySelectorAll(sel)]; } catch (e) {} }
  else {
    const groups = new Map();
    document.querySelectorAll('div,li,article,section,tr,a').forEach(el => {
      if (!el.querySelector('img') || el.offsetParent === null) return;
      const t = clean(el.innerText); if (t.length > 400 || t.length < 2) return;
      const s = selOf(el);
      if (!s.includes('.') && !/^(li|article|tr)$/.test(s)) return;
      if (!groups.has(s)) groups.set(s, []);
      groups.get(s).push(el);
    });
    let best = null, bestArea = 0;
    groups.forEach((list, s) => {
      if (list.length < 4 || list.length > 60) return;
      const area = list.reduce((a, e) => { const r = e.getBoundingClientRect(); return a + r.width * r.height; }, 0);
      if (area > bestArea) { bestArea = area; best = { s, list }; }
    });
    if (best) { els = best.list; used = best.s; }
  }
  els = els.filter(e => e.offsetParent !== null);
  els = els.filter(e => !els.some(o => o !== e && o.contains(e)));   // pas d'éléments imbriqués
  const items = [];
  els.forEach(el => {
    const cand = [];
    el.querySelectorAll('[class*=title],[class*=name],h1,h2,h3,h4,h5,h6,a[title],[title]')
      .forEach(n => cand.push(clean(n.getAttribute('title') || n.innerText)));
    const img = el.querySelector('img[alt]');
    if (img) cand.push(clean(img.alt));
    (el.innerText || '').split('\n').forEach(l => cand.push(clean(l)));
    const name = cand.find(c => c.length >= 2 && c.length <= 100 && !noise.test(c) && !price.test(c));
    if (!name) return;
    const a = el.tagName === 'A' ? el : el.querySelector('a[href]');
    items.push({ n: name, u: a ? (a.getAttribute('href') || '') : '' });
  });
  return { sel: used || '', items };
})(__SEL__)";

    async Task<CardsResult?> ReadCards()
    {
        string sel = !string.IsNullOrEmpty(cardSel) ? cardSel : autoSel;
        string json = await Exec(CardsScript.Replace("__SEL__", JsonSerializer.Serialize(sel)));
        return JsonSerializer.Deserialize<CardsResult>(json);
    }

    async Task<string> GetRenderedHtml()
    {
        string json = await Exec("document.documentElement.outerHTML");
        return JsonSerializer.Deserialize<string>(json) ?? "";
    }

    // ------------------------------------------------------------------ calibrage

    async Task Calibrate()
    {
        if (web.CoreWebView2 == null || busy) return;
        if (calibrating) { calibrating = false; return; }   // re-clic = annuler

        calibrating = true;
        btnCalib.Text = "Clique sur un jeu… (re-clic ici : annuler)";
        lblInfo.Text = "Clique sur la vignette d'UN jeu de la liste : le programme apprend à reconnaître les jeux.";
        string sel = "";
        try
        {
            await Exec(InstallCalScript);
            for (int i = 0; i < 450 && calibrating; i++)        // ~3 minutes max
            {
                await Task.Delay(400);
                string r = await Exec("window.__cal===undefined?null:window.__cal");
                if (r != "null") { sel = JsonSerializer.Deserialize<string>(r) ?? ""; break; }
            }
        }
        catch (Exception ex) { lblInfo.Text = "Erreur : " + ex.Message; }

        bool cancelled = !calibrating;
        calibrating = false;
        btnCalib.Text = "🎯 Calibrer : cliquer sur un jeu";
        if (cancelled) { lblInfo.Text = "Calibrage annulé."; return; }

        if (string.IsNullOrEmpty(sel))
        {
            MessageBox.Show(this,
                "Je n'ai pas réussi à repérer une carte de jeu à cet endroit.\n" +
                "Clique plutôt sur l'image ou le titre d'un jeu de la liste (pas sur un menu).",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            lblInfo.Text = "Calibrage non réussi.";
            return;
        }

        cardSel = sel;
        var s = Store.LoadSettings();
        s.CardSelector = sel;
        Store.SaveSettings(s);

        var res = await ReadCards();
        int n = res?.items.Count ?? 0;
        lblInfo.Text = $"Calibré : {n} jeu(x) détecté(s) sur cette page. " +
                       "Ce n'est pas le bon nombre ? Recalibre en cliquant sur un autre jeu. Sinon clique « Récupérer ».";
    }

    // ------------------------------------------------------------------ lecture d'une page

    async Task<int> CollectCurrentPage()
    {
        await Exec(ScrollScript);
        await Task.Delay(800);   // laisse arriver les dernières réponses
        int added = 0;

        var res = await ReadCards();
        if (res != null && res.items.Count > 0)
        {
            if (string.IsNullOrEmpty(cardSel) && string.IsNullOrEmpty(autoSel)) autoSel = res.sel;  // même règle sur les pages suivantes
            lastCount = res.items.Count;
            foreach (var c in res.items)
            {
                string name = Regex.Replace(c.n ?? "", @"\s+", " ").Trim();
                if (name.Length < 2) continue;
                if (Collected.TryAdd(name.ToLowerInvariant(), new IndieGalaGame(name, c.u ?? ""))) { added++; cntCards++; }
            }
            return added;
        }

        lastCount = 0;
        if (!string.IsNullOrEmpty(cardSel)) return 0;   // calibré : pas de repli (il ramènerait du bruit)

        // Repli : réseau JSON + heuristiques HTML
        foreach (var kv in netGames.ToList())
            if (Collected.TryAdd(kv.Key, kv.Value)) { added++; cntNet++; }
        string html = await GetRenderedHtml();
        foreach (var kv in LibraryScanner.ParseGames(html))
            if (Collected.TryAdd(kv.Key, kv.Value)) { added++; cntText++; }
        return added;
    }

    // ------------------------------------------------------------------ pagination

    /// <summary>Empreinte du contenu de la page : sert à savoir si la page a vraiment changé.</summary>
    async Task<string> PageSig() => await Exec(
        "(()=>{const t=document.body.innerText;let h=0;for(let i=0;i<t.length;i+=7){h=(h*31+t.charCodeAt(i))|0}return t.length+':'+h})()");

    async Task<bool> WaitChange(string before, int timeoutMs = 15000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(500);
            if (await PageSig() != before)
            {
                await Task.Delay(1500);   // laisse finir le chargement de la nouvelle page
                return true;
            }
        }
        return false;
    }

    /// <summary>Numéro de page dans l'URL (?page=2, &p=2 ou /2 en fin de chemin) → même URL avec +1.</summary>
    string? NextUrl()
    {
        string? u = web.Source?.ToString();
        if (string.IsNullOrEmpty(u)) return null;
        var m = Regex.Match(u, @"([?&](?:page|p|pg)=)(\d+)", RegexOptions.IgnoreCase);
        if (!m.Success && u.Contains("library", StringComparison.OrdinalIgnoreCase))
            m = Regex.Match(u, @"/(\d{1,4})(?=/?(?:\?|#|$))");
        if (!m.Success) return null;
        var g = m.Groups[m.Groups.Count - 1];
        return u[..g.Index] + (int.Parse(g.Value) + 1) + u[(g.Index + g.Length)..];
    }

    async Task<bool> NavigateWait(string url)
    {
        var tcs = new TaskCompletionSource<bool>();
        EventHandler<CoreWebView2NavigationCompletedEventArgs>? h = null;
        h = (_, e) => { web.CoreWebView2.NavigationCompleted -= h; tcs.TrySetResult(e.IsSuccess); };
        web.CoreWebView2.NavigationCompleted += h;
        web.CoreWebView2.Navigate(url);
        if (await Task.WhenAny(tcs.Task, Task.Delay(20000)) != tcs.Task) return false;
        return tcs.Task.Result;
    }

    async Task<bool> GoNext(string before)
    {
        string r = await Exec(NextScript);
        if (r == "true") return await WaitChange(before);   // bouton ou numéro cliqué

        string? nu = NextUrl();                              // sinon : on incrémente le numéro dans l'URL
        return nu != null && await NavigateWait(nu);
    }

    // ------------------------------------------------------------------ bibliothèque IndieGala (structure exacte)

    // Onglet Showcase : <li class="profile-private-page-library-item"> … <div class="profile-private-page-library-title">Nom</div>
    // Pagination : https://www.indiegala.com/library/showcase/N
    // Un seul appel renvoie : les jeux de la page, « aucun résultat », et « page de connexion détectée ».
    const string ShowcaseStateScript = @"
(() => ({
  items: [...document.querySelectorAll('li.profile-private-page-library-item')]
    .map(li => ({ n: ((li.querySelector('.profile-private-page-library-title') || {}).textContent || '').replace(/\s+/g, ' ').trim(), u: '' }))
    .filter(x => x.n),
  nores: document.querySelector('.profile-private-page-library-tab-showcase .profile-private-page-library-no-results') !== null,
  login: document.querySelector('input[type=password]') !== null || /login|register|signin/i.test(location.pathname)
}))()";

    const string LastPageScript = @"
(() => { let m = 1;
  document.querySelectorAll('.profile-private-page-library-pagination a[href*=""/library/showcase/""]').forEach(a => {
    const x = a.href.match(/showcase\/(\d+)/); if (x) m = Math.max(m, +x[1]); });
  return m; })()";

    async Task<ShowState> ReadShowState() =>
        JsonSerializer.Deserialize<ShowState>(await Exec(ShowcaseStateScript)) ?? new ShowState(new(), false, false);

    async Task<string> GetCookieHeader()
    {
        var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.indiegala.com");
        return string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
    }

    /// <summary>
    /// Titres d'une page de la bibliothèque lus directement en HTTP (sans navigateur).
    /// 200 = liste (vide si fin) ; redirection / 404 / 410 = fin des pages (liste vide) ; autre erreur = null.
    /// </summary>
    async Task<List<string>?> FetchTitles(string cookie, int page)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.indiegala.com/library/showcase/{page}");
        req.Headers.TryAddWithoutValidation("Cookie", cookie);
        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.OK)
            return LibraryScanner.ParseShowcaseTitles(await resp.Content.ReadAsStringAsync());
        int code = (int)resp.StatusCode;
        if (code is >= 300 and < 400 or 404 or 410) return new List<string>();
        return null;
    }

    /// <summary>
    /// Lecture rapide des pages 2, 3, 4… : 12 pages à la fois, en HTTP, avec la session du navigateur.
    /// Elle n'est utilisée que si la page 1 lue en HTTP donne EXACTEMENT les mêmes jeux que le navigateur
    /// (sinon on renvoie null et on garde la lecture normale, plus lente mais sûre).
    /// </summary>
    async Task<FastResult?> TryFastHttp(int firstPageCount, HashSet<string> seen)
    {
        try
        {
            string cookie = await GetCookieHeader();
            if (cookie.Length == 0) return null;

            var p1 = await FetchTitles(cookie, 1);
            if (p1 == null || p1.Count == 0 || p1.Count != firstPageCount) return null;   // contrôle de cohérence

            var games = new List<IndieGalaGame>();
            var known = new HashSet<string>(seen);
            int pages = 0;
            const int batch = 12;
            for (int start = 2; start <= 200; start += batch)
            {
                lblInfo.Text = $"Lecture rapide : pages {start} à {Math.Min(start + batch - 1, 200)}… ({seen.Count + games.Count} jeux)";
                var tasks = Enumerable.Range(start, Math.Min(batch, 201 - start))
                    .Select(async pg => (Page: pg, Titles: await FetchTitles(cookie, pg))).ToList();
                var results = await Task.WhenAll(tasks);

                bool stop = false;
                foreach (var r in results.OrderBy(x => x.Page))
                {
                    if (r.Titles == null) return null;                 // erreur réseau : lecture normale
                    int fresh = 0;
                    foreach (var name in r.Titles)
                    {
                        if (name.Length < 2) continue;
                        if (known.Add(name.ToLowerInvariant()))
                        {
                            games.Add(new IndieGalaGame(name, $"https://www.indiegala.com/library/showcase/{r.Page}"));
                            fresh++;
                        }
                    }
                    if (r.Titles.Count == 0 || fresh == 0) { stop = true; break; }   // fin de la bibliothèque
                    pages++;
                }
                if (stop) break;
            }
            return new FastResult(games, pages);
        }
        catch { return null; }
    }

    /// <summary>
    /// Vrai si la session actuelle ouvre la bibliothèque (test HTTP discret, sans toucher à la page affichée).
    /// Sert à fermer la fenêtre de connexion même si le site se connecte sans changer d'adresse.
    /// </summary>
    async Task<bool> ProbeLoggedIn()
    {
        try
        {
            string cookie = await GetCookieHeader();
            if (cookie.Length == 0) return false;
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.indiegala.com/library/showcase/1");
            req.Headers.TryAddWithoutValidation("Cookie", cookie);
            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode != HttpStatusCode.OK) return false;
            string html = await resp.Content.ReadAsStringAsync();
            if (html.Contains("type=\"password\"", StringComparison.OrdinalIgnoreCase)) return false;
            return html.Contains("profile-private-page-library-item", StringComparison.Ordinal) ||
                   html.Contains("profile-private-page-library-no-results", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// Connexion seule : affiche tout de suite la page d'identification, puis se ferme toute seule
    /// dès que tu es connecté (adresse quittée la page de login, ou session reconnue par le test discret).
    /// </summary>
    async Task LoginOnlyRun()
    {
        lblInfo.Text = "Connecte-toi à ton compte IndieGala : cette fenêtre se fermera toute seule.";
        var sw = Stopwatch.StartNew();
        await Task.Delay(1500);   // laisse la page de connexion s'afficher
        int tick = 0;
        while (sw.Elapsed < TimeSpan.FromMinutes(10) && !IsDisposed)
        {
            await Task.Delay(500);
            tick++;
            // Seul le test HTTP fait foi : IndieGala pose des cookies anonymes dès l'arrivée sur le site,
            // donc « adresse hors page de login » ou « un cookie existe » ne prouve PAS qu'on est connecté
            // (c'était ce qui fermait la fenêtre au bout de quelques secondes).
            bool logged = false;
            if (tick % 3 == 0) logged = await ProbeLoggedIn();   // ~ toutes les 1,5 s
            if (logged && await Finish(quiet: true)) return;
        }
        if (!IsDisposed) { DialogResult = DialogResult.Cancel; Close(); }
    }

    /// <summary>Scan automatique : lit les pages, demande la connexion seulement si nécessaire, puis se ferme.</summary>
    async Task AutoRun()
    {
        bool ok = await CollectShowcase(false);

        if (!ok && !hidden)
        {
            // Pas connecté : on montre la fenêtre ; dès que tu es connecté, le scan reprend tout seul.
            Opacity = 1;
            ShowInTaskbar = true;
            Activate();
            lblInfo.Text = "Connecte-toi à IndieGala dans cette fenêtre : le scan reprendra tout seul.";
            web.CoreWebView2.Navigate("https://www.indiegala.com/login");

            var sw = Stopwatch.StartNew();
            while (!ok && sw.Elapsed < TimeSpan.FromMinutes(5) && !IsDisposed)
            {
                await Task.Delay(2000);
                string url = web.Source?.ToString() ?? "";
                bool onSite = url.Contains("indiegala.com", StringComparison.OrdinalIgnoreCase);
                bool onLoginPage = Regex.IsMatch(url, "login|register|signin|auth", RegexOptions.IgnoreCase);
                if (onSite && !onLoginPage && !busy) ok = await CollectShowcase(false);
            }
        }

        if (ok) await Finish();            // récupère la session et ferme avec « OK »
        else { DialogResult = DialogResult.Cancel; Close(); }
    }

    async Task<bool> CollectShowcase(bool interactive = true)
    {
        if (busy || web.CoreWebView2 == null) return false;
        busy = true;
        btnCollect.Enabled = btnDone.Enabled = btnCalib.Enabled = false;
        bool ok = false;
        try
        {
            int total = 1, pages = 0;
            for (int p = 1; p <= total && p <= 200; p++)
            {
                lblInfo.Text = $"Lecture de la page {p}" + (total > 1 && total < 200 ? $" / {total}" : "") +
                               $"… ({Collected.Count} jeux)";
                string url = $"https://www.indiegala.com/library/showcase/{p}";
                if (!await NavigateWait(url)) { lblInfo.Text = "Page non chargée (connexion ?). Réessaie."; break; }

                // Les jeux peuvent mettre un instant à apparaître : on sonde souvent (150 ms) et on sort dès qu'on sait.
                // Page de connexion détectée = pas connecté → on s'arrête tout de suite (pas d'attente inutile).
                ShowState st = new(new(), false, false);
                for (int t = 0; t < 60; t++)
                {
                    st = await ReadShowState();
                    if (st.items.Count > 0 || st.nores || st.login) break;
                    await Task.Delay(150);
                }
                if (st.items.Count == 0 && st.login)
                {
                    netLog.Add($"showcase page {p} : page de connexion détectée (non connecté)");
                    if (p == 1 && interactive)
                        MessageBox.Show(this,
                            "Tu n'es pas connecté à IndieGala.\nConnecte-toi dans cette fenêtre, puis réessaie.",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    break;
                }
                var items = st.items;

                if (p == 1)
                {
                    int.TryParse(await Exec(LastPageScript), out total);
                    if (total <= 1 && items.Count >= 8) total = 200;      // pagination non lue : on avance jusqu'à une page vide
                    if (total < 1) total = 1;
                }
                // Page vide après la 1re (sans « aucun résultat » affiché) : un seul nouvel essai, chargement lent possible
                if (items.Count == 0 && p > 1 && !st.nores)
                {
                    await Task.Delay(3000);
                    st = await ReadShowState();
                    items = st.items;
                }
                netLog.Add($"showcase page {p}/{total} : {items.Count} jeux, adresse finale = {(web.Source?.ToString() ?? "").Split('?')[0]}");

                if (items.Count == 0)
                {
                    if (p == 1 && interactive)
                        MessageBox.Show(this,
                            "Aucun jeu trouvé dans l'onglet Showcase.\n" +
                            "Es-tu bien connecté à ton compte IndieGala ? (connecte-toi dans cette fenêtre, puis réessaie)",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    break;
                }

                pages++;
                ok = true;
                foreach (var c in items)
                {
                    string name = Regex.Replace(c.n ?? "", @"\s+", " ").Trim();
                    if (name.Length < 2) continue;
                    if (Collected.TryAdd(name.ToLowerInvariant(), new IndieGalaGame(name, url))) cntCards++;
                }
                lastCount = items.Count;

                // Page 1 lue par le navigateur (ça valide la session) : les suivantes sont lues en HTTP, bien plus vite.
                if (p == 1)
                {
                    var fast = await TryFastHttp(items.Count, new HashSet<string>(Collected.Keys));
                    if (fast != null)
                    {
                        FastValidated = true;
                        foreach (var g in fast.Games)
                            if (Collected.TryAdd(g.Name.ToLowerInvariant(), g)) cntCards++;
                        pages += fast.Pages;
                        netLog.Add($"lecture rapide HTTP : {fast.Pages} page(s) supplémentaires, {fast.Games.Count} jeux");
                        break;
                    }
                    netLog.Add("lecture rapide HTTP indisponible : lecture page par page");
                }
            }
            if (Collected.Count > 0)
                lblInfo.Text = $"Terminé : {Collected.Count} jeux récupérés sur {pages} page(s). Clique « Terminer » pour les afficher.";
        }
        catch (Exception ex)
        {
            lblInfo.Text = "Erreur : " + ex.Message;
        }
        finally
        {
            busy = false;
            btnCollect.Enabled = btnDone.Enabled = btnCalib.Enabled = true;
        }
        return ok;
    }


    // ------------------------------------------------------------------ diagnostic

    /// <summary>Écrit un rapport SANS contenu personnel : URLs sans paramètres, noms de champs JSON, compteurs.</summary>
    void SaveDebug()
    {
        try
        {
            Directory.CreateDirectory(Store.Dir);
            string path = Path.Combine(Store.Dir, "diagnostic.txt");
            var sb = new StringBuilder();
            sb.AppendLine("IndieGala Scanner : diagnostic (aucun mot de passe, cookie, clé ni nom de jeu)");
            sb.AppendLine($"Page : {(web.Source?.ToString() ?? "").Split('?')[0]}");
            sb.AppendLine($"Jeux récupérés : {Collected.Count}  (cartes {cntCards}, réseau {cntNet}, texte {cntText})");
            sb.AppendLine($"Sélecteur de carte : calibré = '{cardSel}', auto = '{autoSel}'");
            sb.AppendLine($"Jeux sur la dernière page lue : {lastCount}");
            sb.AppendLine();
            sb.AppendLine("Réponses analysées :");
            foreach (var l in netLog) sb.AppendLine("  " + l);
            sb.AppendLine();
            sb.AppendLine("Noms de champs JSON rencontrés :");
            sb.AppendLine("  " + string.Join(", ", jsonKeys.OrderBy(k => k).Take(300)));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            lblInfo.Text = "Diagnostic sauvegardé : " + path;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            lblInfo.Text = "Erreur : " + ex.Message;
        }
    }

    // ------------------------------------------------------------------ fin

    async Task<bool> Finish(bool quiet = false)
    {
        if (web.CoreWebView2 == null) return false;
        try
        {
            var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.indiegala.com");
            // cookies « de session » (sans date d'expiration) : WebView2 les efface à la fermeture, d'où la reconnexion à chaque fois → on les rend durables (180 jours)
            try
            {
                var cm = web.CoreWebView2.CookieManager;
                foreach (var c in cookies)
                {
                    if (!c.IsSession) continue;
                    var c2 = cm.CreateCookie(c.Name, c.Value, c.Domain, c.Path);
                    c2.IsSecure = c.IsSecure; c2.IsHttpOnly = c.IsHttpOnly; c2.SameSite = c.SameSite;
                    c2.Expires = DateTime.UtcNow.AddDays(180);
                    cm.AddOrUpdateCookie(c2);
                }
                if (cookies.Any(c => c.IsSession)) cookies = await cm.GetCookiesAsync("https://www.indiegala.com");
            }
            catch { }
            if (cookies.Count == 0)
            {
                if (!quiet)
                    MessageBox.Show(this, "Aucune session trouvée : connecte-toi d'abord à ton compte IndieGala.",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            CookieHeader = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
            PageUrl = web.Source?.ToString() ?? "";
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
        catch (Exception ex)
        {
            if (!quiet) MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
