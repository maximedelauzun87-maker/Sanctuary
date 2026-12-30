using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Section « Xbox PC » de Paramètres > Launchers, construite comme celle de Rockstar : détection, choix des jeux, lecture de l'app, liste ●/○.</summary>
public partial class MainWindow
{
    static readonly string[] XboxCatalog = XboxOwnedSeed.Concat(new[]
    {
        "Forza Horizon 5","Forza Horizon 4","Forza Motorsport","Halo Infinite","Halo: The Master Chief Collection","Gears 5","Gears Tactics","Microsoft Flight Simulator","Age of Empires II: Definitive Edition","Age of Empires IV",
        "Starfield","Sea of Thieves","Minecraft","Grounded","Ori and the Blind Forest","Hellblade: Senua's Sacrifice","State of Decay 2","Pentiment","Hi-Fi Rush","Avowed","Fable","Redfall","Call of Duty: Black Ops 6",
        "Hades","Stardew Valley","Cities: Skylines","Football Manager 2024","A Plague Tale: Requiem","Hogwarts Legacy","Cyberpunk 2077","Fallout 4","The Elder Scrolls V: Skyrim","DOOM","Wolfenstein: The New Order","Quake",
    }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Jeu de ma collection « Xbox PC » (à lancer en streaming s'il n'est pas installé).</summary>
    internal bool InXboxPc(Game g) => colStore.Collections.Any(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase) && c.Games.Any(x => x.Id == g.Id));
    internal bool InXboxCloud(Game g) => InXboxPc(g) && XboxCloudOk(g);
    // ---- « installable sur Xbox PC » : le catalogue Microsoft indique si le jeu a une version Windows (Windows.Desktop) ; résultat gardé sur ce PC
    static string XboxPcOkFile => Path.Combine(Paths.Data, "xbox_pc_ok2.json");

    /// <summary>Lit le catalogue Microsoft : le jeu a-t-il un paquet Windows (Windows.Desktop / Windows.Universal) ? Les jeux Xbox 360 / One « console seulement » n'en ont pas. null = réponse inutilisable.</summary>
    static bool? XboxPcFromCatalog(string txt)
    {
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(txt);
            if (root?["Products"] is not System.Text.Json.Nodes.JsonArray prods || prods.Count == 0) return null;
            bool pc = false;
            foreach (var p in prods)
                foreach (var av in (p?["DisplaySkuAvailabilities"] as System.Text.Json.Nodes.JsonArray) ?? new System.Text.Json.Nodes.JsonArray())
                    foreach (var pk in (av?["Sku"]?["Properties"]?["Packages"] as System.Text.Json.Nodes.JsonArray) ?? new System.Text.Json.Nodes.JsonArray())
                        foreach (var pd in (pk?["PlatformDependencies"] as System.Text.Json.Nodes.JsonArray) ?? new System.Text.Json.Nodes.JsonArray())
                        {
                            var n = pd?["PlatformName"]?.ToString() ?? "";
                            if (n.StartsWith("Windows.Desktop", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Windows.Universal", StringComparison.OrdinalIgnoreCase)) pc = true;
                        }
            return pc;          // produit trouvé sans paquet Windows = installation impossible sur PC
        }
        catch { return null; }
    }
    Dictionary<string, bool> xboxPcOk; bool xboxPcChecking;

    /// <summary>true / false si on sait déjà, null si pas encore vérifié.</summary>
    internal bool? XboxPcPlayable(Game g)
    {
        try { xboxPcOk ??= Json.Read<Dictionary<string, bool>>(XboxPcOkFile) ?? new(); return xboxPcOk.TryGetValue(NormName(g.Name), out var b) ? b : null; }
        catch { return null; }
    }

    /// <summary>Le titre existe-t-il en version PC chez Microsoft ? true / false, ou null si Microsoft ne répond pas (le jeu est alors gardé).</summary>
    async Task<bool?> XboxPcTitleOkAsync(string title)
    {
        try
        {
            xboxPcOk ??= Json.Read<Dictionary<string, bool>>(XboxPcOkFile) ?? new();
            var key = NormName(title);
            if (xboxPcOk.TryGetValue(key, out var known)) return known;
            var id = await XboxIdOfAsync(new Game { Name = title });
            if (string.IsNullOrEmpty(id)) return null;
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(20);
            var txt = await http.GetStringAsync("https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=" + Uri.EscapeDataString(id) + "&market=FR&languages=fr-FR&MS-CV=DGU1mcuYo0WMMp+F.1");
            var ok = XboxPcFromCatalog(txt);
            if (ok == null) return null;
            xboxPcOk[key] = ok.Value;
            return ok;
        }
        catch { return null; }
    }

    /// <summary>Vérifie en arrière-plan, pour chaque jeu de « Xbox PC » pas encore connu, s'il existe en version PC.</summary>
    internal async Task XboxPcCheckAsync()
    {
        if (xboxPcChecking) return;
        xboxPcChecking = true;
        try
        {
            xboxPcOk ??= Json.Read<Dictionary<string, bool>>(XboxPcOkFile) ?? new();
            var col = colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase));
            if (col == null) return;
            int n = 0;
            foreach (var g in col.Games.ToList())
            {
                var key = NormName(g.Name);
                if (xboxPcOk.ContainsKey(key)) continue;
                try
                {
                    var id = await XboxIdOfAsync(g);
                    if (string.IsNullOrEmpty(id)) continue;
                    using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(20);
                    var txt = await http.GetStringAsync("https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=" + Uri.EscapeDataString(id) + "&market=FR&languages=fr-FR&MS-CV=DGU1mcuYo0WMMp+F.1");
                    var res = XboxPcFromCatalog(txt);
                    if (res == null) continue;          // réponse inutilisable : on ne conclut pas
                    xboxPcOk[key] = res.Value;
                    if (++n % 10 == 0) Json.Write(XboxPcOkFile, xboxPcOk);
                }
                catch (Exception ex) { LogAdd("Xbox PC (plateformes) " + g.Name + " : " + ex.Message); }
                await Task.Delay(400);
            }
            if (n > 0) { Json.Write(XboxPcOkFile, xboxPcOk); LogAdd("Xbox PC : " + n + " jeux vérifiés (version PC)"); }
            // la collection « Xbox PC » ne garde que les jeux installables sur PC (ou déjà installés)
            var fkeys = XboxForceKeys(); var bad = col.Games.Where(g => xboxPcOk.TryGetValue(NormName(g.Name), out var v) && !v && !fkeys.Contains(NormName(g.Name)) && !(bibGames.FirstOrDefault(x => x.Id == g.Id)?.LaunchVisibility == Visibility.Visible)).Select(g => g.Id).ToHashSet();
            if (bad.Count > 0)
            {
                col.Games.RemoveAll(g => bad.Contains(g.Id)); colStore.Updated = Fr.Now; colStore.Save();
                LogAdd("Xbox PC : " + bad.Count + " jeux console seulement retirés de la collection.");
                await Dispatcher.InvokeAsync(() => { BuildColList(); RefreshLibrary(); });
            }
        }
        catch (Exception ex) { LogAdd("Xbox PC (plateformes) : " + ex.Message); }
        finally { xboxPcChecking = false; }
    }

    /// <summary>Identifiant Microsoft du jeu, gardé sur ce PC après la première recherche.</summary>
    async Task<string> XboxIdOfAsync(Game g)
    {
        var ids = Json.Read<Dictionary<string, string>>(XboxIdsFile) ?? new();
        var key = NormName(g.Name);
        if (ids.TryGetValue(key, out var id) && !string.IsNullOrEmpty(id)) return id;
        id = await XboxProductIdAsync(g.Name);
        if (!string.IsNullOrEmpty(id)) { ids[key] = id; try { Json.Write(XboxIdsFile, ids); } catch { } }
        return id;
    }

    /// <summary>INSTALLER via Xbox : ouvre directement la page d'installation du jeu dans l'app Xbox (msxbox://game/?productId=…) ; sinon recherche dans le Microsoft Store.</summary>
    internal async void InstallXbox(Game g)
    {
        try
        {
            if (bigWin != null && bigWin.IsVisible) XboxDialogPad.Start();          // la manette pilote la fenêtre d'installation de l'app Xbox
            SetStatus("Xbox : ouverture de la page d'installation de « " + g.Name + " »…");
            var id = await XboxIdOfAsync(g);
            if (!string.IsNullOrEmpty(id)) { { var xs = BeginInstallState(g, "XBOX PC", null); xs.Info = "installation dans l'application Xbox"; xs.Open = () => OpenUrl("msxbox://"); } OpenUrl("msxbox://game/?productId=" + id); _ = Task.Run(() => XboxClickInstall(g.Name)); return; }          // page du jeu, puis « Installer » : s'ouvre alors la fenêtre « Choisir un disque » (on ne valide rien)
            LogAdd("Xbox : identifiant introuvable pour " + g.Name);
        }
        catch (Exception ex) { LogAdd("Xbox (installer) : " + ex.Message); }
        OpenUrl("ms-windows-store://search/?query=" + Uri.EscapeDataString(g.Name));
    }

    /// <summary>Page du jeu ouverte dans l'app Xbox : clique sur « Installer » pour ouvrir la fenêtre d'installation (« Choisir un disque »). Ne valide pas l'installation, ne clique jamais sur « Obtenir » / « Acheter ».</summary>
    void XboxClickInstall(string game)
    {
        try
        {
            var rx = new System.Text.RegularExpressions.Regex(@"^\s*(Installer|Install)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            for (int t = 0; t < 40; t++)
            {
                Thread.Sleep(500);
                var pr = XboxAppProc();
                if (pr == null) continue;
                var win = System.Windows.Automation.AutomationElement.FromHandle(pr.MainWindowHandle);
                foreach (System.Windows.Automation.AutomationElement el in win.FindAll(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button)))
                {
                    string n; try { n = el.Current.Name; } catch { continue; }
                    if (!rx.IsMatch(n ?? "")) continue;
                    if (el.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out var pat)) { ((System.Windows.Automation.InvokePattern)pat).Invoke(); return; }
                }
            }
            LogAdd("Xbox (installer) : bouton « Installer » introuvable pour " + game + " (déjà installé ou page non chargée).");
        }
        catch (Exception ex) { LogAdd("Xbox (installer, clic) : " + ex.Message); }
    }

    static string XboxIdsFile => Path.Combine(Paths.Data, "xbox_cloud_ids.json");

    /// <summary>Lance directement le jeu dans Xbox Cloud Gaming (xbox.com/play/launch/…). L'identifiant Microsoft du jeu est cherché une fois puis gardé ; sinon, recherche Cloud Gaming.</summary>
    internal async void PlayXboxCloud(Game g)
    {
        MarkPlayed(g);
        string search = "https://www.xbox.com/fr-FR/search/results/cloud-gaming?q=" + Uri.EscapeDataString(g.Name);
        try
        {
            SetStatus("Xbox Cloud : recherche de « " + g.Name + " »…");
            var id = await XboxIdOfAsync(g);
            if (string.IsNullOrEmpty(id)) { LogAdd("Xbox Cloud : identifiant introuvable pour " + g.Name); OpenUrl(search); return; }
            var slug = System.Text.RegularExpressions.Regex.Replace(NormName(g.Name), @"\s+", "-"); if (slug.Length == 0) slug = "jeu";
            OpenUrl($"https://www.xbox.com/fr-FR/play/launch/{slug}/{id}");
            SetStatus("☁ Xbox Cloud : lancement de " + g.Name);
        }
        catch (Exception ex) { LogAdd("Xbox Cloud : " + ex.Message); OpenUrl(search); }
    }

    /// <summary>Identifiant Microsoft Store (BigCatalogId) d'un jeu, par la recherche du Microsoft Store.</summary>
    async Task<string> XboxProductIdAsync(string name)
    {
        using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(20);
        var url = "https://www.microsoft.com/services/api/v3/suggest?market=fr-FR&clientId=7F27B536-CF6B-4C65-8638-A0F8CBDFCA65&sources=DCatAll-Products&filter=%2BClientType%3AStoreWeb&counts=8%2C0%2C0&query=" + Uri.EscapeDataString(name);
        var txt = await http.GetStringAsync(url);
        var root = System.Text.Json.Nodes.JsonNode.Parse(txt);
        var want = NormName(name); string best = null, first = null;
        void Walk(System.Text.Json.Nodes.JsonNode n)
        {
            if (n is System.Text.Json.Nodes.JsonObject o)
            {
                if (o["Metas"] is System.Text.Json.Nodes.JsonArray metas)
                {
                    string pid = null; string type = null;
                    foreach (var m in metas) { var k = m?["Key"]?.ToString(); if (k == "BigCatalogId") pid = m["Value"]?.ToString(); else if (k == "ProductType") type = m["Value"]?.ToString(); }
                    var title = o["Title"]?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(pid) && (type == null || type.Contains("Game", StringComparison.OrdinalIgnoreCase)))
                    {
                        first ??= pid;
                        var t = NormName(title);
                        if (best == null && (t == want || t.Contains(want) || want.Contains(t))) best = pid;
                    }
                }
                foreach (var kv in o) if (kv.Value != null) Walk(kv.Value);
            }
            else if (n is System.Text.Json.Nodes.JsonArray a) foreach (var x in a) if (x != null) Walk(x);
        }
        if (root != null) Walk(root);
        return best ?? first;
    }

    void XboxLabel_Loaded(object sender, RoutedEventArgs e) => _ = XboxRefreshAsync();
    /// <summary>Fenêtre « Choisir » : d'abord les jeux déjà dans « Xbox PC » (cochés), puis le catalogue Xbox PC.</summary>
    void XboxPick_Click(object sender, RoutedEventArgs e)
    {
        var mine = colStore.Collections.Where(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase)).SelectMany(c => c.Games)
            .Select(g => g.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
        var seen = new HashSet<string>(); var list = new List<string>();
        foreach (var n in mine.Concat(XboxCatalog)) if (seen.Add(NormName(n))) list.Add(n);
        PickStoreGames("Xbox", "Xbox PC", list.ToArray(), () => { _ = XboxRefreshAsync(); });
    }

    void XboxOpen_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("xbox:") { UseShellExecute = true }); }
        catch { SetStatus("Application Xbox : impossible de l'ouvrir."); }
    }

    async Task XboxRefreshAsync()
    {
        try
        {
            var sc = await ScanLaunchers();
            var inst = new HashSet<string>();
            foreach (var o in sc.Other.Where(o => o.Store == "Xbox"))
            {
                inst.Add(NormName(o.Name));
                foreach (var a in o.Aliases ?? new List<string>()) inst.Add(NormName(a));
            }
            var games = colStore.Collections.Where(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase))
                .SelectMany(c => c.Games).GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            int nIn = games.Count(g => inst.Contains(NormName(g.Name)));
            var txt = $"Xbox PC : {games.Count} jeu{(games.Count > 1 ? "x" : "")} dans ta bibliothèque, {nIn} installé{(nIn > 1 ? "s" : "")} sur ce PC";
            await Dispatcher.InvokeAsync(() => { XboxOwnedLabel.Text = txt; XboxList.Visibility = Visibility.Collapsed; });
        }
        catch { }
    }
}
