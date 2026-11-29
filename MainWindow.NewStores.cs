using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Bibliothèques Ubisoft Connect (cache du compte) (lecture de ton compte).</summary>
public partial class MainWindow
{
    // ------------------------------------------------------------------ Ubisoft Connect : lecture du cache du compte (jeux installés ou non)
    internal async Task SyncUbiAsync(bool quiet)
    {
        try
        {
            if (!quiet) SetStatus("Ubisoft : lecture de ta bibliothèque…");
            var r = await UbiLibrary.UbisoftLibrary.ScanAsync();
            if (r == null || !string.IsNullOrEmpty(r.Error) && !r.Owned.Any())
            {
                LogAdd("Ubisoft : " + (r?.Error ?? "aucun résultat"));
                if (!quiet) SetStatus("Ubisoft : " + (string.IsNullOrEmpty(r?.Error) ? "rien trouvé (lance Ubisoft Connect une fois)." : r.Error));
                return;
            }
            var names = r.Owned.Where(g => (g.Platform ?? "").IndexOf("Ubisoft", StringComparison.OrdinalIgnoreCase) >= 0 || string.IsNullOrEmpty(g.Platform))
                .Select(g => (g.Name ?? "").Trim()).Where(n => n.Length > 0 && !IsJunkName(n)).Distinct().ToList();
            LogAdd($"Ubisoft : {names.Count} jeu(x) lus ({(r.IsUserCache ? "cache du compte" : "catalogue local")}).");
            if (names.Count > 0) await Dispatcher.InvokeAsync(() => AddEaGames(names, quiet, "Ubisoft Connect"));
        }
        catch (Exception ex) { LogAdd("Ubisoft : " + ex.Message); }
    }

    void UbiScan_Click(object sender, RoutedEventArgs e) => _ = SyncUbiAsync(false);

    // ------------------------------------------------------------------ IndieGala
    IndieGalaLibrary.IndieGalaClient indieClient;
    bool indieBusy;

    async Task SyncIndieAsync(bool interactive)
    {
        if (indieBusy) return; indieBusy = true;
        try
        {
            indieClient ??= new IndieGalaLibrary.IndieGalaClient(Path.Combine(Paths.Data, "indiegala"));
            SetStatus("IndieGala : lecture de ta bibliothèque…");
            var r = await indieClient.ScanAsync(allowLoginPrompt: interactive, owner: new System.Windows.Interop.WindowInteropHelper(this).Handle == IntPtr.Zero ? null : new WinHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle), progress: new Progress<string>(s => SetStatus("IndieGala : " + s)));
            if (!r.Success) { LogAdd("IndieGala : " + r.Message); if (interactive) SetStatus("IndieGala : " + r.Message); return; }
            var names = r.Games.Select(g => g.Name?.Trim()).Where(n => !string.IsNullOrEmpty(n) && !IsJunkName(n)).Distinct().ToList();
            LogAdd($"IndieGala : {names.Count} jeu(x) lus.");
            AddEaGames(names, false, "IndieGala");
            try { IndieLabel.Text = $"✔ {names.Count} jeux lus sur ton compte IndieGala."; } catch { }
        }
        catch (Exception ex) { LogAdd("IndieGala : " + ex.Message); SetStatus("IndieGala : " + ex.Message); }
        finally { indieBusy = false; }
    }

    void IndieScan_Click(object sender, RoutedEventArgs e) => _ = SyncIndieAsync(true);

    /// <summary>Lecture automatique de la bibliothèque IndieGala : au démarrage puis toutes les 6 h, en arrière-plan, sans fenêtre (la session est conservée après une première connexion).</summary>
    async Task IndieAutoLoopAsync()
    {
        await Task.Delay(40000);
        while (true)
        {
            try
            {
                if (Directory.Exists(Path.Combine(Paths.Data, "indiegala", "webview")))          // seulement si tu t'es déjà connecté une fois
                    await await Dispatcher.InvokeAsync(() => SyncIndieAsync(false));
            }
            catch (Exception ex) { LogAdd("IndieGala (auto) : " + ex.Message); }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    const string IndieLibraryUrl = "https://www.indiegala.com/library/showcase/1";
    static void OpenInBrowser(string url) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    /// <summary>Ouvre la bibliothèque IndieGala dans le navigateur par défaut : chaque jeu y a son bouton de téléchargement.</summary>
    void IndieDownload_Click(object sender, RoutedEventArgs e) => OpenInBrowser(IndieLibraryUrl);

    /// <summary>Clic droit sur une jaquette > télécharger sur IndieGala (page du jeu si on la connaît, sinon la bibliothèque).</summary>
    void CardMenu_IndieDownload(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender); if (g == null) return;
        string url = IndieLibraryUrl;
        try
        {
            var known = indieClient?.LoadSavedGames() ?? new IndieGalaLibrary.IndieGalaClient(Path.Combine(Paths.Data, "indiegala")).LoadSavedGames();
            var hit = known.FirstOrDefault(k => !string.IsNullOrEmpty(k.Url) && NormName(k.Name) == NormName(g.Name));
            if (hit != null) url = hit.Url.StartsWith("http") ? hit.Url : "https://www.indiegala.com" + (hit.Url.StartsWith("/") ? "" : "/") + hit.Url;
        }
        catch { }
        SetStatus("IndieGala : ouverture dans ton navigateur…");
        OpenInBrowser(url);
    }

    /// <summary>INSTALLER un jeu IndieGala : va sur le jeu dans ta bibliothèque et clique sur le téléchargement.</summary>
    internal void IndieInstall(Game g)
    {
        // le client IndieGala (IGClient) est installé : INSTALLER l'ouvre ; le nom du jeu est copié pour le coller dans sa recherche, puis Sanctuary surveille l'arrivée du jeu
        // 1) installation directe par Sanctuary (sans client) quand le jeu est dans la bibliothèque enregistrée par le client IndieGala
        if (IgNativeInstall(g)) return;
        var igc = cfg.IndieClient ? IndieGalaLibrary.InstallForm.FindClient() : null;
        if (igc != null && IndieClientInstall(g, igc)) return;
        indieClient ??= new IndieGalaLibrary.IndieGalaClient(Path.Combine(Paths.Data, "indiegala"));
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        indieClient.OpenGameDownload(g.Name, h == IntPtr.Zero ? null : new WinHandle(h), () => Dispatcher.InvokeAsync(async () => { try { await ScanLaunchers(true); ApplyLaunch(g); RefreshLibrary(); SetStatusText("✔ " + g.Name + " est installé."); } catch { } }));
    }


    bool IndieClientInstall(Game g, string client)
    {
        try
        {
            try { Clipboard.SetText(g.Name); } catch { }
            // IGClient plante (« Cannot read properties of null (reading 'send') ») quand on le lance une 2e fois alors qu'il tourne déjà dans la zone de notification :
            // s'il tourne, on ne relance rien, on ramène sa fenêtre devant (ou on te dit de l'ouvrir depuis l'icône)
            var running = System.Diagnostics.Process.GetProcessesByName("IGClient");
            if (running.Length > 0)
            {
                bool shown = false;
                foreach (var p in running)
                {
                    try { var hw = p.MainWindowHandle; if (hw != IntPtr.Zero) { ShowWindow(hw, 9); SetForegroundWindow(hw); shown = true; break; } } catch { }
                }
                LogAdd("IndieGala : client déjà lancé (" + (shown ? "fenêtre ramenée devant" : "sans fenêtre visible") + ")");
                SetStatusText(shown
                    ? "Client IndieGala : Bibliothèque › « " + g.Name + " » › Install (le nom est copié, colle-le dans la recherche)."
                    : "Le client IndieGala tourne déjà (icône près de l'horloge) : ouvre-le depuis cette icône, puis Bibliothèque › « " + g.Name + " » › Install (le nom est copié).");
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(client) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(client) });
                LogAdd("IndieGala : client ouvert pour installer « " + g.Name + " »");
                SetStatusText("Client IndieGala ouvert : Bibliothèque › « " + g.Name + " » › Install (le nom est copié, colle-le dans la recherche). Sanctuary détecte le jeu dès qu'il est installé.");
            }
            _ = Task.Run(async () =>
            {
                for (int i = 0; i < 240; i++)            // 2 h maximum
                {
                    await Task.Delay(30000);
                    try
                    {
                        await ScanLaunchers(true);
                        var inst = Dispatcher.Invoke(() => { ApplyLaunch(g); return g.ExtraLaunch != null && g.ExtraLaunch.Any(o => o.Store == "IndieGala"); });
                        if (inst) { Dispatcher.Invoke(() => { RefreshLibrary(); SetStatusText("✔ IndieGala : « " + g.Name + " » est installé."); }); return; }
                    }
                    catch { }
                }
            });
            return true;
        }
        catch (Exception ex) { LogAdd("IndieGala client : " + ex.Message); return false; }
    }

    /// <summary>Choisir un autre compte IndieGala : on efface la session mémorisée, puis la fenêtre de connexion s'ouvre.</summary>
    void IndieSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (indieBusy) return;
        indieClient ??= new IndieGalaLibrary.IndieGalaClient(Path.Combine(Paths.Data, "indiegala"));
        indieClient.ResetAccount();
        try { IndieLabel.Text = "Compte oublié : connecte-toi avec le compte de ton choix."; } catch { }
        _ = SyncIndieAsync(true);
    }

    // ------------------------------------------------------------------ STOVE
    bool stoveBusy;
    static string StoveAccountFile => Path.Combine(Paths.Data, "stove_account.txt");

    static string StoveSessionFile => Path.Combine(Paths.Data, "stove_session.json");

    /// <summary>Lecture sans fenêtre : jeton mémorisé renouvelé par le jeton de rafraîchissement (comme Playnite). Faux si la session n'est plus valable.</summary>
    async Task<bool> StoveSilentAsync()
    {
        try
        {
            var ses = StoveGames.StoveApi.LoadSession(StoveSessionFile);
            if (ses == null) return false;
            var ren = await StoveGames.StoveApi.RenewAsync(ses, StoveSessionFile);
            if (ren == null) return false;
            var api = await StoveGames.StoveApi.FetchWithTokenAsync(ren.Access, ren.Member);
            if (api == null || api.Count == 0) return false;
            SaveStoveIds(api);
            var names = api.Select(a => a.Name).Where(n => !string.IsNullOrEmpty(n) && !IsJunkName(n)).Distinct().ToList();
            LogAdd($"STOVE : {names.Count} jeu(x) lus par l'API (session mémorisée).");
            AddEaGames(names, false, "STOVE");
            try { StoveLabel.Text = $"✔ {names.Count} jeux lus sur ton compte STOVE (session mémorisée)."; } catch { }
            return true;
        }
        catch (Exception ex) { LogAdd("STOVE (session) : " + ex.Message); return false; }
    }

    async Task SyncStoveAsync(bool interactive)
    {
        if (stoveBusy) return;
        if (await StoveSilentAsync()) return;
        var folder = Path.Combine(Paths.Data, "stove_web");
        if (!interactive && !Directory.Exists(folder)) return;           // jamais connecté : rien à faire en silence
        stoveBusy = true;
        Window win = null;
        try
        {
            SetStatus("STOVE : lecture de ta bibliothèque…");
            win = new Window { Title = "STOVE — connecte-toi, la lecture démarre toute seule", Width = interactive ? 1000 : 420, Height = interactive ? 760 : 320, Owner = interactive ? this : null,
                WindowStartupLocation = interactive ? WindowStartupLocation.CenterOwner : WindowStartupLocation.Manual, Left = interactive ? 0 : -10000, Top = interactive ? 0 : -10000,
                ShowInTaskbar = interactive, ShowActivated = interactive, WindowStyle = interactive ? WindowStyle.SingleBorderWindow : WindowStyle.None };
            var wv = new Microsoft.Web.WebView2.Wpf.WebView2();
            win.Content = wv; win.Show();
            var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, folder);
            await wv.EnsureCoreWebView2Async(env);
            var scanner = new StoveGames.StoveScanner(wv.CoreWebView2);
            string saved = null; try { if (File.Exists(StoveAccountFile)) saved = File.ReadAllText(StoveAccountFile).Trim(); } catch { }
            scanner.AccountDetected += id => { try { File.WriteAllText(StoveAccountFile, id); } catch { } };
            IReadOnlyList<StoveGames.OwnedGame> games = null;
            var until = DateTime.Now.AddMinutes(interactive ? 5 : 1);
            if (interactive) wv.CoreWebView2.Navigate("https://profile.onstove.com/");
            if (!interactive)
            {
                try { games = await scanner.ScanAsync(string.IsNullOrEmpty(saved) ? null : saved, new Progress<string>(s => SetStatus("STOVE : " + s))); }
                catch (StoveGames.AccountNotFoundException) { }
                catch (ArgumentException) { }
            }
            else
            {
                // on laisse l'utilisateur se connecter SANS jamais changer de page (sinon la connexion recommence) ;
                // dès que son numéro de profil apparaît (adresse ou lien « MY Home »), on lance la lecture
                string acc = null;
                while (acc == null && DateTime.Now < until && win.IsVisible)
                {
                    await Task.Delay(2500);
                    acc = scanner.CurrentAccount ?? StoveGames.StoveScanner.ParseAccount(wv.CoreWebView2.Source);
                    if (acc == null)
                    {
                        try
                        {
                            var raw = await wv.CoreWebView2.ExecuteScriptAsync("(()=>{const a=[...document.querySelectorAll('a[href]')].find(x=>/profile\\.onstove\\.com\\/[^\\/]+\\/\\d+/.test(x.href));return a?a.href.match(/profile\\.onstove\\.com\\/[^\\/]+\\/(\\d+)/)[1]:''})()");
                            var hit = System.Text.Json.JsonSerializer.Deserialize<string>(raw);
                            if (!string.IsNullOrEmpty(hit)) acc = hit;
                        }
                        catch { }
                    }
                }
                if (acc != null)
                {
                    try { File.WriteAllText(StoveAccountFile, acc); } catch { }
                    try { games = await scanner.ScanAsync(acc, new Progress<string>(s => SetStatus("STOVE : " + s))); } catch { }
                }
            }
            // comme le plugin Playnite : l'API STOVE donne aussi l'identifiant de lancement (sgup://run/ID) de chaque jeu
            try
            {
                var acc2 = scanner.CurrentAccount ?? saved;
                var api = await StoveGames.StoveApi.FetchOwnedAsync(wv.CoreWebView2, acc2, StoveSessionFile);
                if (api != null && api.Count > 0)
                {
                    SaveStoveIds(api);
                    LogAdd($"STOVE : API → {api.Count} jeu(x) avec identifiant de lancement.");
                    if (games == null || games.Count == 0) games = api.Select(a => new StoveGames.OwnedGame { Nom = a.Name, Id = a.ProductNo.ToString() }).ToList();
                }
            }
            catch (Exception ex) { LogAdd("STOVE API : " + ex.Message); }
            if (games == null || games.Count == 0) { SetStatus("STOVE : pas de jeux lus (connecte-toi avec « Connexion STOVE »)."); return; }
            var names = games.Select(g => g.Nom?.Trim()).Where(n => !string.IsNullOrEmpty(n) && !IsJunkName(n)).Distinct().ToList();
            SaveStoveUrls(games);
            LogAdd($"STOVE : {names.Count} jeu(x) lus.");
            AddEaGames(names, false, "STOVE");
            try { StoveLabel.Text = $"✔ {names.Count} jeux lus sur ton compte STOVE."; } catch { }
        }
        catch (Exception ex) { LogAdd("STOVE : " + ex.Message); SetStatus("STOVE : " + ex.Message); }
        finally { try { win?.Close(); } catch { } stoveBusy = false; }
    }

    void StoveScan_Click(object sender, RoutedEventArgs e) => _ = SyncStoveAsync(true);
}


/// <summary>Poignée de fenêtre Win32 pour donner Sanctuary comme parent aux fenêtres WinForms.</summary>
sealed class WinHandle : System.Windows.Forms.IWin32Window
{
    public IntPtr Handle { get; }
    public WinHandle(IntPtr h) => Handle = h;
}
