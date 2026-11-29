using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

/// <summary>Epic Games via Legendary (client libre en ligne de commande) : connexion, bibliothèque complète (installés ou non), installation et lancement, comme pour Amazon avec Nile.</summary>
public partial class MainWindow
{
    internal static string LegendaryExe;

    internal string FindLegendary()
    {
        // legendary_windows_x64.exe fourni avec Sanctuary (dossier « outils » à côté de Sanctuary.exe) : utilisé en priorité
        try
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "outils", "legendary_windows_x64.exe");
            if (File.Exists(bundled)) { if (cfg.LegendaryPath != bundled) { cfg.LegendaryPath = bundled; cfg.Save(); } LegendaryExe = bundled; return bundled; }
        }
        catch { }
        if (string.IsNullOrWhiteSpace(cfg.LegendaryPath) && File.Exists(@"C:\Outils\legendary.exe")) { cfg.LegendaryPath = @"C:\Outils\legendary.exe"; cfg.Save(); }
        if (!string.IsNullOrWhiteSpace(cfg.LegendaryPath) && File.Exists(cfg.LegendaryPath)) { LegendaryExe = cfg.LegendaryPath; return cfg.LegendaryPath; }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new List<string> { @"C:\Outils", @"C:\Outils\legendary", @"C:\legendary", @"C:\Tools\legendary", Path.Combine(home, "Downloads"), Path.Combine(home, "Téléchargements"), Path.Combine(home, "Desktop"), Path.Combine(home, "Bureau"), Path.Combine(home, "legendary"), AppContext.BaseDirectory };
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)) dirs.Add(d);
        foreach (var d in dirs)
        {
            try
            {
                if (!Directory.Exists(d)) continue;
                var f = Directory.GetFiles(d, "legendary*.exe").OrderBy(x => x.Length).FirstOrDefault();
                if (f != null) { cfg.LegendaryPath = f; LegendaryExe = f; cfg.Save(); return f; }
            }
            catch { }
        }
        return null;
    }

    async Task<(int Code, string Output)> RunLegendary(string args, int timeoutMs = 120000)
    {
        var exe = FindLegendary();
        if (exe == null) return (-1, "legendary.exe introuvable");
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe), StandardOutputEncoding = System.Text.Encoding.UTF8 };
                using var p = Process.Start(psi);
                ChildJob.Add(p);
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-2, "délai dépassé"); }
                return (p.ExitCode, o.Result);
            }
            catch (Exception ex) { return (-3, ex.Message); }
        });
    }

    static string EpicLibFile => Path.Combine(Paths.Data, "epic_library.json");

    /// <summary>legendary list : bibliothèque Epic complète ; ajoutée à la bibliothèque et à la collection « Epic Games ».</summary>
    internal async Task SyncEpicAsync(bool quiet)
    {
        try
        {
            if (FindLegendary() == null) { if (!quiet) SetStatus("Epic : legendary.exe introuvable — choisis-le dans Paramètres."); return; }
            var (code, output) = await RunLegendary("list --json");
            var start = output.IndexOf('[');
            if (code != 0 || start < 0)
            {
                LogAdd("Legendary : " + output);
                if (!quiet) SetStatus("Epic (Legendary) : pas connecté ou liste illisible — utilise « Connexion Epic (Legendary) » dans Paramètres.");
                return;
            }
            var games = new List<(string Title, string App)>();
            if (JsonNode.Parse(output.Substring(start)) is JsonArray arr)
                foreach (var e in arr)
                {
                    var t = (e?["app_title"] ?? e?["title"])?.ToString(); var a = (e?["app_name"] ?? e?["appName"])?.ToString();
                    if (!string.IsNullOrWhiteSpace(t) && !string.IsNullOrWhiteSpace(a) && !IsJunkName(t)) games.Add((t.Trim(), a));
                }
            try { Json.Write(EpicLibFile, games.Select(g => new Dictionary<string, string> { ["title"] = g.Title, ["app"] = g.App }).ToList()); } catch { }
            var excl = ExcludedSet();
            int added = 0;
            lock (lib.Lock)
            {
                var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
                foreach (var g in games)
                {
                    var n = NormName(g.Title);
                    if (n.Length == 0 || excl.Contains(n) || !have.Add(n)) continue;
                    var id = LocalId(g.Title);
                    if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                    lib.Games[id.ToString()] = new Game { Id = id, Name = g.Title, Slug = "loc-" + Math.Abs(id), Status = "owned", Added = Fr.Now + added, Platforms = new List<string> { "PC" } };
                    added++;
                }
            }
            if (added > 0) lib.Save();
            var c = NewCollection("Epic Games (Legendary)");
            if (c != null)
            {
                var names = ByName();
                BulkAddToCollection(c, games.Select(g => names.GetValueOrDefault(NormName(g.Title))).Where(g => g != null));
            }
            if (added > 0) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
            if (!quiet || added > 0) SetStatus($"✔ Epic Games : {games.Count} jeux lus via Legendary, {added} ajouté{(added > 1 ? "s" : "")}.");
        }
        catch (Exception ex) { LogAdd("Epic (Legendary) : " + ex.Message); }
    }

    void LegendaryChoose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir legendary.exe", Filter = "legendary|legendary*.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        cfg.LegendaryPath = dlg.FileName; LegendaryExe = dlg.FileName; cfg.Save();
        LegendaryLabel.Text = dlg.FileName;
        SetStatus("Legendary : " + dlg.FileName);
    }

    void LegendaryLogin_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindLegendary();
        if (exe == null) { MessageBox.Show(this, "legendary.exe introuvable. Choisis-le d'abord avec « Choisir legendary.exe ».", "Epic (Legendary)"); return; }
        try
        {
            ChildJob.Add(Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\" auth\"") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }));
            SetStatus("Epic : suis les instructions dans la fenêtre, puis clique sur « Synchroniser Epic ».");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Epic (Legendary)"); }
    }

    void LegendarySync_Click(object sender, RoutedEventArgs e) => _ = SyncEpicAsync(false);

    /// <summary>Installe un jeu Epic avec Legendary (fenêtre de progression) ; false si Legendary n'est pas là.</summary>
    internal bool LegendaryInstall(Game g)
    {
        if (FindLegendary() == null) return false;
        if (!AskInstallRoot(g.Name)) return true;
        _ = LegendaryInstallAsync(g);
        return true;
    }

    async Task LegendaryInstallAsync(Game g)
    {
        SetStatus($"Epic : préparation de l'installation de « {g.Name} »…");
        var exe = FindLegendary();
        string App() 
        {
            try
            {
                var list = Json.Read<List<Dictionary<string, string>>>(EpicLibFile) ?? new();
                var n = LooseName(g.Name);
                var hit = list.FirstOrDefault(x => LooseName(x["title"]) == n)
                    ?? list.FirstOrDefault(x => AchSources.ContainsSameGame(n, LooseName(x["title"])) || AchSources.ContainsSameGame(LooseName(x["title"]), n));
                return hit?["app"];
            }
            catch { return null; }
        }
        var app = await Task.Run(App);
        if (app == null) { await SyncEpicAsync(true); app = await Task.Run(App); }
        if (app == null)
        {
            MessageBox.Show(this, $"« {g.Name} » est introuvable dans ta bibliothèque Epic.\nVérifie que Legendary est connecté (Paramètres > Connexion Epic) et que ce jeu est bien sur ton compte Epic.", "Epic (Legendary)");
            return;
        }
        _ = EnsureEosOverlayAsync();          // en arrière-plan : ne retarde jamais la fenêtre d'installation
        var epicBase = InstallBase("Epic Games");
        ShowNileInstall(g, exe, $"install {app} -y" + (epicBase != null ? $" --base-path \"{epicBase}\"" : ""), "Legendary");
    }

    /// <summary>Installe une seule fois l'overlay Epic Online Services via Legendary (remplace le lanceur Epic).</summary>
    async Task EnsureEosOverlayAsync()
    {
        try
        {
            var mark = System.IO.Path.Combine(Paths.Data, "eos_overlay.ok");
            if (System.IO.File.Exists(mark)) return;
            var (code, _) = await RunLegendary("eos-overlay install", 240000);
            if (code == 0) System.IO.File.WriteAllText(mark, DateTime.Now.ToString("o"));
        }
        catch { }
    }
}
