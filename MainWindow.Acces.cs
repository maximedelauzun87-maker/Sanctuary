using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Paramètres : toutes les sauvegardes de jeux PC trouvées sur ce PC, rassemblées dans une liste (ouvre le dossier dans l'Explorateur, ne copie ni ne supprime rien) + accès rapide aux captures d'écran.</summary>
public partial class MainWindow
{
    StackPanel accesCard;
    record SaveFolder(string Name, string Dir, string Kind, DateTime Last, int Count = -1);

    void OpenFolderSafe(string dir)
    {
        try
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); return; }
            SetStatus("Dossier introuvable sur ce PC : " + dir);
        }
        catch (Exception ex) { SetStatus("Impossible d'ouvrir le dossier : " + ex.Message); }
    }

    /// <summary>Cherche (lecture seule) les dossiers de sauvegardes de jeux : My Games, Saved Games, LocalLow, dossiers de Documents qui contiennent des sauvegardes, Steam (userdata) et émulateurs.</summary>
    List<SaveFolder> FindGameSaveFolders()
    {
        var res = new List<SaveFolder>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string dir, string kind)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || !seen.Add(dir.TrimEnd('\\'))) return;
                res.Add(new SaveFolder(name, dir, kind, Directory.GetLastWriteTime(dir)));
            }
            catch { }
        }
        bool LooksLikeSaves(string dir, bool strict = false)
        {
            try
            {
                int seenN = 0;
                var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".sav", ".save", ".sl2", ".fos", ".ess", ".profile", ".dat", ".sgd", ".slot", ".gsv", ".savedgame", ".popsavedgame", ".sii", ".lsv", ".bsv" };
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                {
                    if (++seenN > 400) break;
                    if (e is DirectoryInfo di) { if (strict ? (di.Name.Equals("SaveGames", StringComparison.OrdinalIgnoreCase) || di.Name.Equals("Saved", StringComparison.OrdinalIgnoreCase) || di.Name.StartsWith("save", StringComparison.OrdinalIgnoreCase) && di.Name.Length <= 12) : di.Name.StartsWith("save", StringComparison.OrdinalIgnoreCase) || di.Name.IndexOf("savegame", StringComparison.OrdinalIgnoreCase) >= 0 || di.Name.IndexOf("sauvegarde", StringComparison.OrdinalIgnoreCase) >= 0) return true; }
                    else if (strict ? (exts.Contains(e.Extension) && e.Extension != ".dat") : (exts.Contains(e.Extension) || e.Name.IndexOf("save", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                }
            }
            catch { }
            return false;
        }
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void Sub(string root, string kind, bool check)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root))
                {
                    var n = Path.GetFileName(d);
                    if (n.Equals("My Games", StringComparison.OrdinalIgnoreCase) || n.Equals("PowerShell", StringComparison.OrdinalIgnoreCase) || n.StartsWith(".")) continue;
                    if (check && !LooksLikeSaves(d)) continue;
                    Add(n, d, kind);
                }
            }
            catch { }
        }
        Sub(Path.Combine(docs, "My Games"), "Documents\\My Games", false);
        Sub(Path.Combine(home, "Saved Games"), "Saved Games", false);
        Sub(docs, "Documents", true);
        try
        {
            var ll = Path.Combine(Path.GetDirectoryName(local) ?? "", "LocalLow");
            if (Directory.Exists(ll))
                foreach (var pub in Directory.GetDirectories(ll))
                {
                    var pn = Path.GetFileName(pub);
                    if (pn.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) || pn.Equals("Temp", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var g in Directory.GetDirectories(pub)) Add(pn + " / " + Path.GetFileName(g), g, "AppData\\LocalLow");
                }
        }
        catch { }
        try
        {
            var steam = SteamLocal.SteamPath(); var ud = string.IsNullOrEmpty(steam) ? "" : Path.Combine(steam, "userdata");
            if (Directory.Exists(ud))
            {
                Dictionary<int, string> names; lock (lib.Lock) names = lib.Games.Values.Where(g => g.SteamApp > 0).GroupBy(g => g.SteamApp).ToDictionary(x => x.Key, x => x.First().Name);
                foreach (var user in Directory.GetDirectories(ud))
                    foreach (var app in Directory.GetDirectories(user))
                    {
                        var an = Path.GetFileName(app);
                        if (an == "760" || an == "7" || an == "config" || !int.TryParse(an, out var appId)) continue;
                        var rem = Path.Combine(app, "remote");
                        if (!Directory.Exists(rem)) continue;
                        Add(names.TryGetValue(appId, out var nm) ? nm : "Steam " + an, rem, "Steam (cloud)");
                    }
            }
        }
        catch { }
        try
        {
            string roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Google", "Mozilla", "Packages", "Temp", "Programs", "Adobe", "Discord", "Steam", "Epic", "EpicGamesLauncher", "NVIDIA", "NVIDIA Corporation", "Intel", "AMD", "Packages", "D3DSCache", "CrashDumps", "Comms", "ConnectedDevices", "Publishers", "VirtualStore", "Sanctuary", "OneDrive", "Spotify", "Opera Software", "BraveSoftware", "Slack", "Zoom", "WhatsApp", "Teams", "SquirrelTemp", "pip", "npm", "NuGet", "JetBrains", "Code", "Claude", "Anthropic", "Unity", "UnrealEngine", "Overwolf", "Razer", "Logitech", "Corsair" };
            foreach (var root in new[] { local, roam })
            {
                if (!Directory.Exists(root)) continue;
                string kind = root == local ? "AppData\\Local" : "AppData\\Roaming";
                foreach (var d in Directory.GetDirectories(root))
                {
                    var n = Path.GetFileName(d);
                    if (skip.Contains(n) || n.StartsWith(".")) continue;
                    if (LooksLikeSaves(d, true)) Add(n, d, kind);
                }
            }
        }
        catch { }
        try { foreach (var (name, dir) in EmuSaveSources()) Add(name, dir, "Émulateur"); } catch { }
        return res.OrderByDescending(r => r.Last).ToList();
    }

    void AddFinder(StackPanel box, string btnText, Func<List<SaveFolder>> scanner, string label)
    {
            var filter = new TextBox { MinWidth = 260, Margin = new Thickness(0, 0, 8, 6), ToolTip = "Filtrer par nom de jeu" };
            var scan = new Button { Content = btnText, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
            var top = new WrapPanel(); top.Children.Add(scan); top.Children.Add(filter); box.Children.Add(top);
            var count = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; box.Children.Add(count);
            var listPanel = new StackPanel();
            var sv = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel, Visibility = Visibility.Collapsed };
            box.Children.Add(sv);
            List<SaveFolder> found = new();

            void Draw()
            {
                listPanel.Children.Clear();
                var q = (filter.Text ?? "").Trim();
                var shown = found.Where(f => q.Length == 0 || f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || f.Dir.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
                count.Text = found.Count == 0 ? "" : shown.Count + " " + label + (shown.Count > 400 ? " (400 premiers affichés, affine avec le filtre)" : "");
                foreach (var f in shown.Take(400))
                {
                    var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var info = new StackPanel();
                    info.Children.Add(new TextBlock { Text = f.Name, Foreground = Res("TextBrush"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                    info.Children.Add(new TextBlock { Text = f.Kind + (f.Count >= 0 ? " · " + f.Count + " fichier(s)" : "") + " · modifié le " + f.Last.ToString("dd/MM/yyyy") + " · " + f.Dir, Foreground = Res("MutedBrush"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = f.Dir });
                    var open = new Button { Content = "Ouvrir", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
                    var dir = f.Dir; open.Click += (s1, e1) => OpenFolderSafe(dir);
                    Grid.SetColumn(open, 1); g.Children.Add(info); g.Children.Add(open);
                    listPanel.Children.Add(g);
                }
            }
            filter.TextChanged += (s1, e1) => Draw();
            scan.Click += async (s1, e1) =>
            {
                scan.IsEnabled = false; count.Text = "Recherche en cours…";
                try { found = await Task.Run(scanner); sv.Visibility = Visibility.Visible; Draw(); if (found.Count == 0) count.Text = "Rien trouvé."; LogAdd("Recherche « " + btnText + " » : " + found.Count + " résultat(s)."); }
                catch (Exception ex) { count.Text = "Recherche impossible : " + ex.Message; }
                finally { scan.IsEnabled = true; }
            };

    }

    /// <summary>Captures d'écran de jeux, regroupées par jeu : Sanctuary, barre de jeu Windows, Steam, Images\\Captures d'écran.</summary>
    List<SaveFolder> FindGameScreenshots()
    {
        var map = new Dictionary<string, (string Dir, string Kind, DateTime Last, int N)>(StringComparer.OrdinalIgnoreCase);
        void Put(string game, string dir, string kind, DateTime when)
        {
            var key = kind + "|" + game;
            if (map.TryGetValue(key, out var o)) map[key] = (o.Dir, kind, when > o.Last ? when : o.Last, o.N + 1); else map[key] = (dir, kind, when, 1);
        }
        void Scan(string dir, string kind, string pattern, Func<string, string> gameOf)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var f in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;
                    Put(gameOf(f), Path.GetDirectoryName(f), kind, File.GetLastWriteTime(f));
                }
            }
            catch { }
        }
        Scan(Path.Combine(Paths.Data, "Captures"), "Captures Sanctuary", "*.*", f => { var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(f), @"^(.*)_\d{8}_\d{6}$"); return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Autres"; });
        Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures"), "Barre de jeu Windows", "*.*", f => { var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(f), @"^(.*?)\s+\d{4}_\d{2}_\d{2}_\d{2}_\d{2}_\d{2}"); return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Autres"; });
        try
        {
            var steam = SteamLocal.SteamPath(); var ud = string.IsNullOrEmpty(steam) ? "" : Path.Combine(steam, "userdata");
            if (Directory.Exists(ud))
            {
                Dictionary<int, string> names; lock (lib.Lock) names = lib.Games.Values.Where(g => g.SteamApp > 0).GroupBy(g => g.SteamApp).ToDictionary(x => x.Key, x => x.First().Name);
                foreach (var user in Directory.GetDirectories(ud))
                {
                    var rem = Path.Combine(user, "760", "remote");
                    if (!Directory.Exists(rem)) continue;
                    foreach (var app in Directory.GetDirectories(rem))
                    {
                        var sh = Path.Combine(app, "screenshots");
                        int.TryParse(Path.GetFileName(app), out var appId);
                        var gname = names.TryGetValue(appId, out var nm) ? nm : "Steam " + Path.GetFileName(app);
                        Scan(sh, "Steam", "*.*", f2 => gname);
                    }
                }
            }
        }
        catch { }
        return map.Select(kv => new SaveFolder(kv.Key.Substring(kv.Key.IndexOf('|') + 1), kv.Value.Dir, kv.Value.Kind, kv.Value.Last, kv.Value.N)).OrderByDescending(r => r.Last).ToList();
    }

    StackPanel priceKeysCard;

    /// <summary>Paramètres : clés gratuites IsThereAnyDeal et GG.deals pour les prix bas et les notifications (la clé reste sur ce PC, dans la configuration de Sanctuary).</summary>
    void EnsurePriceKeysCard()
    {
        try
        {
            if (priceKeysCard != null || BackupPanel == null) return;
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(new TextBlock { Text = "Prix bas : IsThereAnyDeal et GG.deals", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 4) });
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text = "Colle ici tes clés API gratuites. IsThereAnyDeal et GG.deals donnent les prix et le plus bas historique (boutiques officielles et de clés), DLCompare complète sans clé. Sanctuary te prévient quand un jeu de ta liste de souhaits est sous ton prix maximum (réglable sur sa fiche), à son plus bas historique ou à −50 % ou plus. Les clés restent sur ce PC." }; try { hint.Style = (Style)FindResource("Hint"); } catch { }
            box.Children.Add(hint);
            void KeyRow(string label, string url, Func<string> get, Action<string> set)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(new TextBlock { Text = label, Foreground = Res("TextBrush"), Width = 130, VerticalAlignment = VerticalAlignment.Center });
                var tb = new PasswordBox { Width = 260, Margin = new Thickness(0, 0, 8, 0), Password = get() ?? "" };
                var save = new Button { Content = "Enregistrer", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
                var info = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Text = string.IsNullOrWhiteSpace(get()) ? "pas de clé" : "clé enregistrée" };
                save.Click += (s1, e1) => { set(tb.Password.Trim()); try { cfg.Save(); } catch { } info.Text = tb.Password.Trim().Length == 0 ? "pas de clé" : "clé enregistrée"; };
                var get2 = new Button { Content = "Obtenir une clé", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
                get2.Click += (s1, e1) => OpenUrl(url);
                row.Children.Add(tb); row.Children.Add(save); row.Children.Add(get2); row.Children.Add(info);
                box.Children.Add(row);
            }
            KeyRow("IsThereAnyDeal", "https://isthereanydeal.com/apps/", () => cfg.ItadKey, v => cfg.ItadKey = v);
            KeyRow("GG.deals", "https://gg.deals/api/", () => cfg.GgKey, v => cfg.GgKey = v);
            var chk = new Button { Content = "↻ Vérifier les prix maintenant", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            chk.Click += (s1, e1) => { var t = CheckPriceAlertsAsync(true); };
            box.Children.Add(chk);
            priceKeysCard = box; BackupPanel.Children.Add(box);
        }
        catch { }
    }

    void EnsureAccesCard()
    {
        try
        {
            if (accesCard != null || BackupPanel == null) return;
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(new TextBlock { Text = "Mes sauvegardes de jeux PC et captures d'écran", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 4) });
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text = "Rassemble ici les dossiers de sauvegardes de tes jeux PC (Documents, My Games, Saved Games, AppData Local, Roaming et LocalLow, Steam, émulateurs). Rien n'est copié ni supprimé : chaque ligne ouvre le dossier dans l'Explorateur." }; try { hint.Style = (Style)FindResource("Hint"); } catch { }
            box.Children.Add(hint);

            AddFinder(box, "🔎 Rechercher mes sauvegardes", FindGameSaveFolders, "dossier(s) de sauvegardes");
            string vids = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), steam2 = ""; try { steam2 = SteamLocal.SteamPath(); } catch { }
            box.Children.Add(new TextBlock { Text = "Captures d'écran", Foreground = Res("TextBrush"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });
            AddFinder(box, "🔎 Rechercher mes captures d'écran", FindGameScreenshots, "jeu(x) avec des captures");
            var row = new WrapPanel();
            void Btn(string text, string dir) { var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) }; b.Click += (s1, e1) => OpenFolderSafe(dir); row.Children.Add(b); }
            Btn("🖼 Captures Sanctuary", Path.Combine(Paths.Data, "Captures"));
            Btn("🖼 Captures Windows (barre de jeu)", Path.Combine(vids, "Captures"));
            if (steam2.Length > 0) Btn("🖼 Captures Steam (userdata)", Path.Combine(steam2, "userdata"));
            box.Children.Add(row);
            accesCard = box; BackupPanel.Children.Add(box);
        }
        catch { }
    }
}
