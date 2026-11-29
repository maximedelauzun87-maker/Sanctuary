using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;

namespace RAWGame;

/// <summary>GOG via gogdl (outil libre de Heroic) : connexion, bibliothèque complète, installation sans GOG Galaxy.</summary>
public partial class MainWindow
{
    internal static string GogdlExe;
    const string GogLoginUrl = "https://login.gog.com/auth?client_id=46899977096215655&layout=client2&redirect_uri=https%3A%2F%2Fembed.gog.com%2Fon_login_success%3Forigin%3Dclient&response_type=code";

    internal static string GogAuthFile => Path.Combine(Paths.Data, "gog_auth.json");
    static string GogLibFile => Path.Combine(Paths.Data, "gog_library.json");
    internal static string GogInstalledFile => Path.Combine(Paths.Data, "gog_installed.json");

    /// <summary>Dossiers où sont installés les jeux GOG (D:\GOG Galaxy\Games, X:\GOG Games…), sur tous les disques fixes.</summary>
    internal static List<string> GogRoots()
    {
        var r = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d.DriveType != DriveType.Fixed) continue;
                foreach (var rel in new[] { @"GOG Galaxy\Games", "GOG Games", @"GOG\Games" })
                { var p = Path.Combine(d.Name, rel); if (Directory.Exists(p)) r.Add(p); }
            }
            catch { }
        return r;
    }

    internal string FindGogdl()
    {
        try   // gogdl fourni avec Sanctuary (dossier « outils » à côté de Sanctuary.exe) : utilisé en priorité
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "outils", "gogdl_windows_x86_64.exe");
            if (File.Exists(bundled)) { if (cfg.GogdlPath != bundled) { cfg.GogdlPath = bundled; cfg.Save(); } GogdlExe = bundled; return bundled; }
        }
        catch { }
        if (string.IsNullOrWhiteSpace(cfg.GogdlPath))
        {
            try { var f = Directory.Exists(@"C:\Outils") ? Directory.GetFiles(@"C:\Outils", "gogdl*.exe").OrderBy(x => x.Length).FirstOrDefault() : null; if (f != null) { cfg.GogdlPath = f; cfg.Save(); } } catch { }
        }
        if (!string.IsNullOrWhiteSpace(cfg.GogdlPath) && File.Exists(cfg.GogdlPath)) { GogdlExe = cfg.GogdlPath; return cfg.GogdlPath; }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new List<string> { @"C:\Outils", @"C:\Outils\gogdl", @"C:\gogdl", Path.Combine(home, "Downloads"), Path.Combine(home, "Téléchargements"), Path.Combine(home, "Desktop"), Path.Combine(home, "Bureau"), AppContext.BaseDirectory };
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)) dirs.Add(d);
        foreach (var d in dirs)
        {
            try
            {
                if (!Directory.Exists(d)) continue;
                var f = Directory.GetFiles(d, "gogdl*.exe").OrderBy(x => x.Length).FirstOrDefault();
                if (f != null) { cfg.GogdlPath = f; GogdlExe = f; cfg.Save(); return f; }
            }
            catch { }
        }
        return null;
    }

    async Task<(int Code, string Output)> RunGogdl(string args, int timeoutMs = 120000)
    {
        var exe = FindGogdl();
        if (exe == null) return (-1, "gogdl.exe introuvable");
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exe, $"--auth-config-path \"{GogAuthFile}\" {args}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe), StandardOutputEncoding = System.Text.Encoding.UTF8 };
                using var p = Process.Start(psi);
                ChildJob.Add(p);
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-2, "délai dépassé"); }
                return (p.ExitCode, o.Result + e.Result);
            }
            catch (Exception ex) { return (-3, ex.Message); }
        });
    }

    string GogToken()
    {
        try
        {
            if (!File.Exists(GogAuthFile)) return null;
            if (JsonNode.Parse(File.ReadAllText(GogAuthFile)) is JsonObject o)
                foreach (var kv in o) { var t = kv.Value?["access_token"]?.ToString(); if (!string.IsNullOrEmpty(t)) return t; }
        }
        catch { }
        return null;
    }

    static readonly HttpClient gogHttp = new();

    /// <summary>Bibliothèque GOG complète (jeux possédés, installés ou non) via l'API GOG.</summary>
    internal async Task SyncGogAsync(bool quiet)
    {
        try
        {
            if (FindGogdl() == null || !File.Exists(GogAuthFile)) { if (!quiet) SetStatus("GOG : gogdl.exe introuvable ou pas connecté — Paramètres > GOG."); return; }
            await RunGogdl("auth", 60000);                                   // rafraîchit le jeton si besoin
            var token = GogToken();
            if (token == null) { if (!quiet) SetStatus("GOG : pas connecté — utilise « Connexion GOG » dans Paramètres."); return; }
            string Get(string url)
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using var r = gogHttp.Send(req);
                return r.IsSuccessStatusCode ? new StreamReader(r.Content.ReadAsStream()).ReadToEnd() : null;
            }
            var ownedJson = await Task.Run(() => Get("https://embed.gog.com/user/data/games"));
            if (ownedJson == null) { LogAdd("GOG : bibliothèque illisible (jeton refusé ?)"); if (!quiet) SetStatus("GOG : connexion expirée — refais « Connexion GOG »."); return; }
            var owned = (JsonNode.Parse(ownedJson)?["owned"] as JsonArray)?.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)).ToList() ?? new();
            var cache = new Dictionary<string, string>(Json.Read<Dictionary<string, string>>(GogLibFile) ?? new());   // id -> titre ("" = pas un jeu)
            var missing = owned.Where(i => !cache.ContainsKey(i)).ToList();
            var sem = new SemaphoreSlim(8);
            await Task.WhenAll(missing.Select(async id =>
            {
                await sem.WaitAsync();
                try
                {
                    var js = await Task.Run(() => { try { return gogHttp.GetStringAsync("https://api.gog.com/products/" + id).Result; } catch { return null; } });
                    if (js == null) return;
                    var n = JsonNode.Parse(js);
                    var type = n?["game_type"]?.ToString();
                    lock (cache) cache[id] = type == "game" || type == null ? (n?["title"]?.ToString() ?? "") : "";
                }
                catch { }
                finally { sem.Release(); }
            }));
            try { Json.Write(GogLibFile, cache); } catch { }
            var games = owned.Where(cache.ContainsKey).Select(i => cache[i]).Where(t => !string.IsNullOrWhiteSpace(t) && !IsJunkName(t)).Distinct().ToList();
            var excl = ExcludedSet();
            int added = 0;
            lock (lib.Lock)
            {
                var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
                foreach (var t in games)
                {
                    var n = NormName(t);
                    if (n.Length == 0 || excl.Contains(n) || !have.Add(n)) continue;
                    var id = LocalId(t);
                    if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                    lib.Games[id.ToString()] = new Game { Id = id, Name = t, Slug = "loc-" + Math.Abs(id), Status = "owned", Added = Fr.Now + added, Platforms = new List<string> { "PC" } };
                    added++;
                }
            }
            if (added > 0) lib.Save();
            var c = NewCollection("GOG");
            if (c != null)
            {
                var names = ByName();
                BulkAddToCollection(c, games.Select(t => names.GetValueOrDefault(NormName(t))).Where(g => g != null));
            }
            if (added > 0) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
            if (!quiet || added > 0) SetStatus($"✔ GOG : {games.Count} jeux lus, {added} ajouté{(added > 1 ? "s" : "")}.");
        }
        catch (Exception ex) { LogAdd("GOG : " + ex.Message); }
    }

    void GogChoose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir gogdl.exe", Filter = "gogdl|gogdl*.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        cfg.GogdlPath = dlg.FileName; GogdlExe = dlg.FileName; cfg.Save();
        GogLabel.Text = dlg.FileName;
        SetStatus("gogdl : " + dlg.FileName);
    }

    void GogLogin_Click(object sender, RoutedEventArgs e) => _ = GogLoginAsync();

    async Task GogLoginAsync()
    {
        if (FindGogdl() == null) { MessageBox.Show(this, "gogdl.exe introuvable. Choisis-le d'abord avec « Choisir gogdl.exe ».", "GOG"); return; }
        try { Process.Start(new ProcessStartInfo(GogLoginUrl) { UseShellExecute = true }); } catch { }
        var win = new Window { Title = "Connexion GOG", Width = 640, Height = 250, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        var sp = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new System.Windows.Controls.TextBlock { TextWrapping = TextWrapping.Wrap, Text = "1) Connecte-toi à GOG dans la page qui vient de s'ouvrir.\n2) Une page blanche s'affiche : copie l'adresse complète de cette page (elle contient « code= »).\n3) Colle-la ici puis valide." });
        var box = new System.Windows.Controls.TextBox { Margin = new Thickness(0, 12, 0, 12), Padding = new Thickness(6) };
        var ok = new System.Windows.Controls.Button { Content = "Valider", Padding = new Thickness(18, 6, 18, 6), HorizontalAlignment = HorizontalAlignment.Left, IsDefault = true };
        ok.Click += (_, _) => win.DialogResult = true;
        sp.Children.Add(box); sp.Children.Add(ok); win.Content = sp;
        if (win.ShowDialog() != true) return;
        var m = Regex.Match(box.Text ?? "", @"code=([^&\s]+)");
        var code = m.Success ? m.Groups[1].Value : (box.Text ?? "").Trim();
        if (code.Length < 10) { MessageBox.Show(this, "Code introuvable dans ce texte.", "GOG"); return; }
        SetStatus("GOG : connexion…");
        var (rc, output) = await RunGogdl($"auth --code {code}", 60000);
        LogAdd("gogdl auth : " + output);
        if (GogToken() != null) { SetStatus("✔ GOG connecté."); _ = SyncGogAsync(false); }
        else MessageBox.Show(this, "Connexion refusée (code " + rc + ").\n" + output, "GOG");
    }

    void GogSync_Click(object sender, RoutedEventArgs e) => _ = SyncGogAsync(false);

    /// <summary>Installe un jeu GOG avec gogdl (fenêtre de progression) ; false si gogdl n'est pas là ou pas connecté.</summary>
    bool gogResynced;
    internal bool GogInstall(Game g)
    {
        if (FindGogdl() == null) { LogAdd("GOG (installer) : gogdl.exe introuvable."); SetStatus("GOG : gogdl.exe introuvable (dossier « outils »)."); return false; }
        if (!File.Exists(GogAuthFile)) { LogAdd("GOG (installer) : pas connecté à GOG."); SetStatus("GOG : pas connecté — Paramètres > GOG > Connexion GOG."); return false; }
        var cache = Json.Read<Dictionary<string, string>>(GogLibFile) ?? new();
        var n = LooseName(g.Name);
        var hit = cache.FirstOrDefault(x => !string.IsNullOrEmpty(x.Value) && LooseName(x.Value) == n);
        if (hit.Key == null) hit = cache.FirstOrDefault(x => !string.IsNullOrEmpty(x.Value) && (AchSources.ContainsSameGame(n, LooseName(x.Value)) || AchSources.ContainsSameGame(LooseName(x.Value), n)));
        if (hit.Key == null)
        {
            LogAdd("GOG (installer) : « " + g.Name + " » introuvable parmi les " + cache.Count + " jeux de ta bibliothèque GOG" + (gogResynced ? " (même après synchronisation)." : "."));
            if (!gogResynced)          // bibliothèque GOG peut-être pas à jour : on la relit puis on relance l'installation
            {
                gogResynced = true; SetStatus("GOG : synchronisation de ta bibliothèque…");
                _ = Task.Run(async () => { await SyncGogAsync(true); await Dispatcher.InvokeAsync(() => { if (!GogInstall(g)) SetStatus("GOG : « " + g.Name + " » n'est pas dans ta bibliothèque GOG (achat sur GOG ?)."); }); });
                return true;
            }
            return false;
        }
        if (!AskInstallRoot(g.Name)) return true;
        var root = InstallBase("GOG Games") ?? GogRoots().FirstOrDefault() ?? @"C:\GOG Games";
        var safe = string.Concat(hit.Value.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? ' ' : ch)).Trim();
        var dir = Path.Combine(root, safe);
        try
        {
            Directory.CreateDirectory(dir);
            var list = Json.Read<List<Dictionary<string, string>>>(GogInstalledFile) ?? new();
            list.RemoveAll(x => x["id"] == hit.Key);
            list.Add(new Dictionary<string, string> { ["id"] = hit.Key, ["title"] = hit.Value, ["dir"] = dir });
            Json.Write(GogInstalledFile, list);
        }
        catch { }
        LogAdd("GOG (installer) : « " + hit.Value + " » (id " + hit.Key + ") → " + dir);
        string baseArgs = $"--auth-config-path \"{GogAuthFile}\" download {hit.Key} --platform windows --path \"{dir}\"";
        bool HasFiles() { try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".info", StringComparison.OrdinalIgnoreCase) || new FileInfo(f).Length > 1048576); } catch { return false; } }
        ShowNileInstall(g, FindGogdl(), baseArgs + " --lang fr-FR --with-dlcs", "GOG", new[] { baseArgs + " --lang en-US --with-dlcs", baseArgs + " --with-dlcs", baseArgs }, HasFiles);
        return true;
    }
}
