using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IndieGalaLibrary;

/// <summary>
/// « INSTALLER » pour un jeu IndieGala : ouvre ta bibliothèque IndieGala (même session que la connexion),
/// retrouve le jeu demandé page après page, le met en évidence et clique sur son bouton de téléchargement.
/// La fenêtre reste ouverte pour que tu termines (choix de la version, téléchargement…).
/// </summary>
public sealed class InstallForm : Form
{
    readonly string gameName;
    readonly Action? onDone;
    bool installing;
    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly Label info = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(8, 7, 8, 0), Font = new Font("Segoe UI", 9.5f) };

    public InstallForm(string gameName, Action? onDone = null)
    {
        this.gameName = gameName;
        this.onDone = onDone;
        Text = "IndieGala : installation de " + gameName;
        Width = 1280; Height = 800;
        StartPosition = FormStartPosition.CenterParent;
        Controls.Add(web); Controls.Add(info);
        var client = FindClient();
        if (client != null)
        {
            var cb = new Button { Dock = DockStyle.Top, Height = 32, Text = "🖥  Installer avec le client IndieGala (IGClient) : l'ouvrir", FlatStyle = FlatStyle.System, Cursor = Cursors.Hand };
            cb.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(client) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(client) }); info.Text = $"Client IndieGala ouvert : Bibliothèque › « {gameName} » › Install. Le jeu est ensuite détecté tout seul (JOUER)."; }
                catch (Exception ex) { info.Text = "Client IndieGala : " + ex.Message; }
            };
            Controls.Add(cb);
        }
        Shown += async (_, _) => { try { await Run(); } catch (Exception ex) { if (!IsDisposed) info.Text = "Erreur : " + ex.Message; } };
    }

    async Task Run()
    {
        info.Text = "Ouverture de ta bibliothèque IndieGala…";
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Dir, "webview"));
        await web.EnsureCoreWebView2Async(env);
        // les fenêtres ouvertes par le site (téléchargement, clé…) s'ouvrent ici, pas dans le vide
        web.CoreWebView2.DownloadStarting += OnDownload;
        web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; try { web.CoreWebView2.Navigate(e.Uri); } catch { } };

        // 1) l'adresse de la page du jeu a peut-être été mémorisée lors du dernier scan de la bibliothèque : on y va tout de suite
        try
        {
            var nn = Norm(gameName);
            var hit = Store.LoadKnown().Values.FirstOrDefault(g => Norm(g.Name) == nn) ?? Store.LoadKnown().Values.FirstOrDefault(g => nn.Length > 3 && (Norm(g.Name).Contains(nn) || nn.Contains(Norm(g.Name))) && Norm(g.Name).Length > 3);
            var u = hit?.Url ?? "";
            if (u.Length > 0 && !u.Contains("/library/showcase", StringComparison.OrdinalIgnoreCase))
            {
                if (u.StartsWith("/")) u = "https://www.indiegala.com" + u;
                if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    info.Text = $"Ouverture de la page de « {gameName} »…";
                    if (await NavigateWait(u)) { info.Text = $"Page de « {gameName} » : clique sur Télécharger / Installer. Sanctuary récupère le fichier et installe le jeu tout seul."; return; }
                }
            }
        }
        catch { }
        string want = JsonSerializer.Serialize(gameName);
        int page = 1, pages = 1, waitLogin = 0;
        while (!IsDisposed && page <= Math.Min(pages, 40))
        {
            if (!await NavigateWait($"https://www.indiegala.com/library/showcase/{page}")) { info.Text = "Page non chargée. Vérifie ta connexion internet."; return; }
            await Task.Delay(1300);
            var r = await Eval(FindScript.Replace("__NAME__", want));
            if (r.Login)
            {
                info.Text = "Connecte-toi à IndieGala dans cette fenêtre : la recherche du jeu reprendra toute seule.";
                if (++waitLogin > 150) return;
                await Task.Delay(2000);
                continue;
            }
            if (r.Found)
            {
                // le jeu est trouvé, entouré en rouge et mis en vue : c'est toi qui cliques sur Télécharger / Installer sur la page IndieGala
                // on va sur la page du jeu elle-même (si IndieGala la donne) : c'est là que tu cliques sur Télécharger / Installer
                if (!string.IsNullOrEmpty(r.Href) && r.Href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    info.Text = $"Ouverture de la page de « {gameName} »…";
                    await NavigateWait(r.Href);
                    info.Text = $"Page de « {gameName} » : clique sur Télécharger / Installer. Sanctuary récupère le fichier et installe le jeu tout seul.";
                    return;
                }
                info.Text = $"« {gameName} » est entouré en rouge : clique sur Télécharger / Installer sur cette page. Sanctuary récupère le fichier et installe le jeu tout seul.";
                return;
            }
            pages = Math.Max(pages, r.Pages);
            page++;
            info.Text = $"Recherche de « {gameName} » dans ta bibliothèque… (page {page}/{pages})";
        }
        if (!IsDisposed)
        {
            info.Text = $"« {gameName} » est introuvable dans ta bibliothèque IndieGala (peut-être un autre compte : réglages › IndieGala › Choisir un autre compte). Cherche-le à la main sur cette page.";
            try { await NavigateWait("https://www.google.com/search?q=" + Uri.EscapeDataString(gameName + " site:indiegala.com")); } catch { }
        }
    }

    // ------------------------------------------------------------------ téléchargement + installation automatiques

    static string SafeName(string s) => Regex.Replace(s ?? "jeu", @"[\\/:*?""<>|]+", " ").Trim().TrimEnd('.');

    /// <summary>Dossier où Sanctuary installe les jeux IndieGala : tout jeu qui s'y trouve est détecté (JOUER).</summary>
    public static string GamesRoot => Path.Combine(RAWGame.Paths.Data, "IndieGalaGames");

    void OnDownload(object? s, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "SanctuaryIndieGala"); Directory.CreateDirectory(dir);
            string fn = SafeName(Path.GetFileName(e.ResultFilePath));
            if (string.IsNullOrWhiteSpace(fn)) fn = "jeu.bin";
            e.ResultFilePath = Path.Combine(dir, fn);
            e.Handled = true;                                  // pas de boîte « Enregistrer sous » : tout est automatique
            var op = e.DownloadOperation;
            info.Text = $"Téléchargement de {fn}…";
            op.BytesReceivedChanged += (_, _) =>
            {
                try { long t = (long)(op.TotalBytesToReceive ?? 0UL); if (t > 0) info.Text = $"Téléchargement de {fn} : {100.0 * (long)op.BytesReceived / t:0} %  ({(long)op.BytesReceived / 1048576} / {t / 1048576} Mo)"; } catch { }
            };
            op.StateChanged += async (_, _) =>
            {
                try
                {
                    if (op.State == CoreWebView2DownloadState.Completed) await AfterDownload(op.ResultFilePath);
                    else if (op.State == CoreWebView2DownloadState.Interrupted) info.Text = "Téléchargement interrompu : réessaie en cliquant sur le bouton de téléchargement.";
                }
                catch (Exception ex) { info.Text = "Installation : " + ex.Message; }
            };
        }
        catch (Exception ex) { info.Text = "Téléchargement : " + ex.Message; }
    }

    async Task AfterDownload(string path)
    {
        if (installing) return; installing = true;
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string dest = Path.Combine(GamesRoot, SafeName(gameName));
            Directory.CreateDirectory(dest);
            if (ext == ".zip")
            {
                info.Text = "Décompression de " + gameName + "…";
                await Task.Run(() => ZipFile.ExtractToDirectory(path, dest, true));
            }
            else if (ext == ".exe" || ext == ".msi")
            {
                info.Text = "Installation de " + gameName + "… (suis l'installateur s'il s'affiche)";
                await Task.Run(() =>
                {
                    var psi = ext == ".msi"
                        ? new ProcessStartInfo("msiexec.exe", $"/i \"{path}\" INSTALLDIR=\"{dest}\" /qb") { UseShellExecute = true }
                        : new ProcessStartInfo(path, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=\"{dest}\" /S /D={dest}") { UseShellExecute = true };
                    using var p = Process.Start(psi); p?.WaitForExit();
                });
                if (FindExe(dest) == null)                    // l'installateur a choisi un autre dossier : on le retrouve dans la liste des programmes
                {
                    string? loc = FindInstalledByRegistry(gameName);
                    if (loc != null) SaveLocation(gameName, loc);
                }
            }
            else
            {
                info.Text = $"Format « {ext} » non géré automatiquement : le fichier est dans le dossier ouvert.";
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
                return;
            }
            bool ok = FindExe(dest) != null || (SavedLocation(gameName) != null);
            info.Text = ok ? $"✔ {gameName} est installé : le bouton devient JOUER dans Sanctuary."
                           : $"{gameName} : installation terminée mais l'exécutable est introuvable (choisis-le à la main depuis la fiche du jeu).";
            try { File.Delete(path); } catch { }
            onDone?.Invoke();
        }
        finally { installing = false; }
    }

    /// <summary>IGClient.exe (client IndieGala officiel) s'il est installé : liste des programmes de Windows puis emplacements habituels.</summary>
    public static string? FindClient()
    {
        try
        {
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var root = hive.OpenSubKey(path); if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(sub);
                        var dn = k?.GetValue("DisplayName") as string ?? "";
                        if (!dn.Contains("IGClient", StringComparison.OrdinalIgnoreCase) && !dn.Contains("IndieGala Client", StringComparison.OrdinalIgnoreCase)) continue;
                        var loc = (k?.GetValue("InstallLocation") as string ?? "").Trim('"');
                        if (loc.Length > 0) { var e = Path.Combine(loc, "IGClient.exe"); if (File.Exists(e)) return e; }
                        var ico = (k?.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim('"');
                        if (ico.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(ico) && !ico.Contains("unins", StringComparison.OrdinalIgnoreCase)) return ico;
                    }
                }
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var d in new[] { Path.Combine(pf, "IGClient"), Path.Combine(pf86, "IGClient"), Path.Combine(la, "IGClient"), Path.Combine(la, "Programs", "IGClient"), @"C:\IGClient" })
            { var e = Path.Combine(d, "IGClient.exe"); if (File.Exists(e)) return e; }
        }
        catch { }
        return null;
    }

    static readonly string SkipExe = "unins|setup|crash|redist|installer|updater|dxsetup|vc_redist|vcredist|bugreport|dotnet|notification|launcher_helper";

    /// <summary>Exécutable principal d'un dossier de jeu (le plus gros .exe, jusqu'à 3 niveaux).</summary>
    public static string? FindExe(string dir)
    {
        try
        {
            var rx = new Regex(SkipExe, RegexOptions.IgnoreCase);
            return Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .Where(f => !rx.IsMatch(Path.GetFileName(f))).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    static string MapFile => Path.Combine(RAWGame.Paths.Data, "indiegala_installs.json");
    public static Dictionary<string, string> LoadLocations() => RAWGame.Json.Read<Dictionary<string, string>>(MapFile) ?? new();
    static string? SavedLocation(string name) => LoadLocations().TryGetValue(name, out var d) && Directory.Exists(d) ? d : null;
    public static void RemoveLocation(string dir) { var m = LoadLocations(); foreach (var k in m.Where(kv => string.Equals(kv.Value?.TrimEnd((char)92), dir?.TrimEnd((char)92), StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList()) m.Remove(k); RAWGame.Json.Write(MapFile, m); }
    public static void SaveLocation(string name, string dir) { var m = LoadLocations(); m[name] = dir; RAWGame.Json.Write(MapFile, m); }

    static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]+", "");

    static string? FindInstalledByRegistry(string name)
    {
        string want = Norm(name); if (want.Length < 3) return null;
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                try
                {
                    using var root = hive.OpenSubKey(path); if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(sub);
                        string dn = Norm(k?.GetValue("DisplayName") as string ?? "");
                        string? loc = k?.GetValue("InstallLocation") as string;
                        if (dn.Length > 2 && (dn == want || dn.Contains(want) || want.Contains(dn)) && !string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc)) return loc;
                    }
                }
                catch { }
            }
        return null;
    }

    sealed record Res(bool Found, bool Login, int Pages, string Clicked, string Href = "");

    async Task<Res> Eval(string js)
    {
        try
        {
            string json = await web.CoreWebView2.ExecuteScriptAsync(js);
            using var d = JsonDocument.Parse(json);
            var o = d.RootElement;
            bool B(string n) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            int pg = o.ValueKind == JsonValueKind.Object && o.TryGetProperty("pages", out var p) && p.TryGetInt32(out var i) ? i : 1;
            string c = o.ValueKind == JsonValueKind.Object && o.TryGetProperty("clicked", out var cc) ? cc.GetString() ?? "" : "";
            string hr = o.ValueKind == JsonValueKind.Object && o.TryGetProperty("href", out var hh) && hh.ValueKind == JsonValueKind.String ? hh.GetString() ?? "" : "";
            return new Res(B("found"), B("login"), pg, c, hr);
        }
        catch { return new Res(false, false, 1, ""); }
    }

    Task<bool> NavigateWait(string url)
    {
        var tcs = new TaskCompletionSource<bool>();
        EventHandler<CoreWebView2NavigationCompletedEventArgs>? h = null;
        h = (_, e) => { web.CoreWebView2.NavigationCompleted -= h; tcs.TrySetResult(e.IsSuccess); };
        web.CoreWebView2.NavigationCompleted += h;
        web.CoreWebView2.Navigate(url);
        return tcs.Task;
    }

    const string FindScript = @"(() => {
  const norm = s => (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/[^a-z0-9]+/g, ' ').trim();
  const want = norm(__NAME__);
  const items = [...document.querySelectorAll('li.profile-private-page-library-item')];
  let pages = 1;
  document.querySelectorAll('.profile-private-page-library-pagination a[href*=""/library/showcase/""]').forEach(a => { const x = a.href.match(/showcase\/(\d+)/); if (x) pages = Math.max(pages, +x[1]); });
  const login = !!document.querySelector('input[type=password]');
  const title = li => norm((li.querySelector('.profile-private-page-library-title') || {}).textContent);
  let hit = items.find(li => title(li) === want);
  if (!hit && want.length > 3) hit = items.find(li => { const t = title(li); return t && (t.includes(want) || want.includes(t)); });
  if (!hit) return { found: false, login, pages, count: items.length };
  hit.scrollIntoView({ block: 'center' });
  hit.style.outline = '3px solid #e5383b';
  let href = '';
  const link = hit.querySelector('.profile-private-page-library-title a[href]') || [...hit.querySelectorAll('a[href]')].find(e => !/download|t[eé]l[eé]charg|javascript:|^#/i.test((e.getAttribute('href') || '') + ' ' + (e.textContent || '')));
  if (link) href = link.href;
  return { found: true, login, pages, clicked: 'none', href };
})()";

    const string ModalScript = @"(() => {
  const vis = e => !!(e.offsetWidth || e.offsetHeight || e.getClientRects().length);
  const cand = [...document.querySelectorAll('a,button')].filter(vis).find(e => /download|t[eé]l[eé]charg/i.test((e.textContent || '') + ' ' + (e.getAttribute('href') || '') + ' ' + (e.className || '')));
  if (cand) { cand.scrollIntoView({ block: 'center' }); cand.click(); return { clicked: 'download' }; }
  return { clicked: 'none' };
})()";
}
