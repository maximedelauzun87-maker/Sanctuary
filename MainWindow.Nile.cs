using System.Diagnostics;
using System.IO;
using System.Windows;

namespace RAWGame;

/// <summary>Amazon Games via Nile (outil libre en ligne de commande) : connexion, synchronisation de la bibliothèque complète (noms des jeux, installés ou non) et installation.</summary>
public partial class MainWindow
{
    /// <summary>nile.exe : chemin choisi dans les paramètres, sinon recherche dans les dossiers habituels.</summary>
    internal string FindNile()
    {
        try   // nile.exe fourni avec Sanctuary (dossier « outils » à côté de Sanctuary.exe) : utilisé en priorité
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "outils", "nile.exe");
            if (File.Exists(bundled)) { if (cfg.NilePath != bundled) { cfg.NilePath = bundled; cfg.Save(); } LauncherLocal.NileExe = bundled; return bundled; }
        }
        catch { }
        if (string.IsNullOrWhiteSpace(cfg.NilePath) && File.Exists(@"C:\Outils\nile.exe")) { cfg.NilePath = @"C:\Outils\nile.exe"; cfg.Save(); }
        if (!string.IsNullOrWhiteSpace(cfg.NilePath) && File.Exists(cfg.NilePath)) { LauncherLocal.NileExe = cfg.NilePath; return cfg.NilePath; }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new List<string> { @"C:\Outils", @"C:\Outils\nile", @"C:\nile", @"C:\Tools\nile", Path.Combine(home, "Downloads"), Path.Combine(home, "Téléchargements"), Path.Combine(home, "Desktop"), Path.Combine(home, "Bureau"), Path.Combine(home, "nile"), AppContext.BaseDirectory };
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)) dirs.Add(d);
        foreach (var d in dirs)
        {
            try
            {
                if (!Directory.Exists(d)) continue;
                var f = Directory.GetFiles(d, "nile*.exe").OrderBy(x => x.Length).FirstOrDefault();
                if (f != null) { cfg.NilePath = f; LauncherLocal.NileExe = f; cfg.Save(); return f; }
            }
            catch { }
        }
        return null;
    }

    /// <summary>Lance nile.exe sans fenêtre et renvoie (code, sortie).</summary>
    async Task<(int Code, string Output)> RunNile(string args, int timeoutMs = 90000)
    {
        var exe = FindNile();
        if (exe == null) return (-1, "nile.exe introuvable");
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
                using var p = Process.Start(psi);
                ChildJob.Add(p);
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-2, "délai dépassé"); }
                return (p.ExitCode, (o.Result + "\n" + e.Result).Trim());
            }
            catch (Exception ex) { return (-3, ex.Message); }
        });
    }

    /// <summary>nile library sync, puis ajout de tous les jeux Amazon (installés ou non) à la bibliothèque et à la collection « Amazon Games ».</summary>
    internal async Task SyncAmazonAsync(bool quiet)
    {
        try
        {
            if (FindNile() == null) { if (!quiet) SetStatus("Amazon : nile.exe introuvable — choisis-le dans Paramètres."); return; }
            var (code, output) = await RunNile("library sync");
            if (code != 0 && !output.Contains("Successfully", StringComparison.OrdinalIgnoreCase))
            {
                LogAdd("Nile : " + output);
                if (!quiet) SetStatus(output.Contains("not logged", StringComparison.OrdinalIgnoreCase) ? "Amazon : pas connecté — utilise « Connexion Amazon (Nile) » dans Paramètres." : "Amazon Games (Nile) : " + output.Split('\n').FirstOrDefault());
                return;
            }
            var all = await Task.Run(() => LauncherLocal.AmazonAll());
            var excl = ExcludedSet();
            int added = 0;
            lock (lib.Lock)
            {
                var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
                foreach (var a in all)
                {
                    var title = System.Text.RegularExpressions.Regex.Replace(a.Label, @"\s*\([0-9a-fA-F\-]{6}\)\s*$", "").Trim();
                    var n = NormName(title);
                    if (n.Length == 0 || IsJunkName(title) || excl.Contains(n) || !have.Add(n)) continue;
                    var id = LocalId(title);
                    if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                    lib.Games[id.ToString()] = new Game { Id = id, Name = title, Slug = "loc-" + Math.Abs(id), Status = "owned", Added = Fr.Now + added, Platforms = new List<string> { "PC" } };
                    added++;
                }
            }
            if (added > 0) lib.Save();
            var c = NewCollection("Amazon Games (Nile)");
            if (c != null)
            {
                var names = ByName();
                BulkAddToCollection(c, all.Select(a => names.GetValueOrDefault(NormName(System.Text.RegularExpressions.Regex.Replace(a.Label, @"\s*\([0-9a-fA-F\-]{6}\)\s*$", "").Trim()))).Where(g => g != null));
            }
            if (added > 0) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
            if (!quiet || added > 0) SetStatus($"✔ Amazon Games : {all.Count} jeux lus via Nile, {added} ajouté{(added > 1 ? "s" : "")}.");
        }
        catch (Exception ex) { LogAdd("Amazon Games (Nile) : " + ex.Message); }
    }

    /// <summary>Boutons « Télécharger » des outils Legendary, Nile, Comet et gogdl : ouvrent leur page de téléchargement officielle dans le navigateur.</summary>
    void DlLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string url) OpenUrl(url);
    }

    void NileChoose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir nile.exe", Filter = "nile|nile*.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        cfg.NilePath = dlg.FileName; cfg.Save();
        NileLabel.Text = dlg.FileName;
        SetStatus("Nile : " + dlg.FileName);
    }

    /// <summary>Ouvre une fenêtre de commande qui lance « nile auth --login » (la connexion Amazon se fait dans le navigateur).</summary>
    void NileLogin_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindNile();
        if (exe == null) { MessageBox.Show(this, "nile.exe introuvable. Choisis-le d'abord avec « Choisir nile.exe ».", "Amazon Games"); return; }
        try
        {
            ChildJob.Add(Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\" auth --login\"") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }));
            SetStatus("Amazon : suis les instructions dans la fenêtre, puis clique sur « Synchroniser Amazon ».");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Amazon Games"); }
    }

    void NileSync_Click(object sender, RoutedEventArgs e) => _ = SyncAmazonAsync(false);

    /// <summary>Installe un jeu Amazon avec Nile (fenêtre de commande visible pour suivre le téléchargement) ; false si impossible.</summary>
    internal bool NileInstall(Game g)
    {
        if (FindNile() == null) return false;
        if (!AskInstallRoot(g.Name)) return true;
        _ = NileInstallAsync(g);
        return true;
    }

    async Task NileInstallAsync(Game g)
    {
        var exe = FindNile();
        string id = await Task.Run(() => FindAmazonId(g));
        if (id == null)
        {
            SetStatus("Amazon : synchronisation de ta bibliothèque…");
            await RunNile("library sync");                      // la bibliothèque n'était peut-être pas encore lue
            id = await Task.Run(() => FindAmazonId(g));
        }
        if (id == null)
        {
            var diag = await Task.Run(() => WriteNileDiag(g));
            MessageBox.Show(this, $"« {g.Name} » est introuvable dans ta bibliothèque Amazon.\nVérifie que Nile est connecté (Paramètres > Connexion Amazon) et que ce jeu est bien sur ton compte Amazon.\n\nUn rapport de diagnostic a été écrit ici :\n" + diag + "\n(envoie-moi son contenu pour que j'adapte la lecture)", "Amazon Games (Nile)");
            return;
        }
        // installation dans le dossier de la bibliothèque Amazon Games (là où l'application et Sanctuary cherchent les jeux)
        // dossier d'installation : celui de l'application Amazon Games s'il existe, sinon l'emplacement par défaut de Nile
        var amzLib = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed).Select(d => Path.Combine(d.RootDirectory.FullName, "Amazon Games", "Library")).FirstOrDefault(Directory.Exists)
            ?? "";
        amzLib = InstallBase(@"Amazon Games\Library") ?? amzLib;
        var baseArg = amzLib.Length > 0 ? $" --base-path \"{amzLib}\"" : "";
        ShowNileInstall(g, exe, $"install {id}{baseArg}");
    }

    /// <summary>Rapport sans données personnelles : dossiers Nile trouvés, fichiers JSON (nom, taille, structure) et début de « nile library list ».</summary>
    string WriteNileDiag(Game g)
    {
        var path = Path.Combine(Paths.Data, "nile_diag.txt");
        var sb = new System.Text.StringBuilder();
        try
        {
            sb.AppendLine("Jeu cherché : " + g.Name + "  (clé : " + LooseName(g.Name) + ")");
            sb.AppendLine("nile.exe : " + FindNile());
            var roots = LauncherLocal.NileRoots();
            sb.AppendLine("Dossiers lus : " + (roots.Count == 0 ? "(aucun)" : string.Join(" | ", roots)));
            foreach (var r in roots)
                foreach (var f in Directory.EnumerateFiles(r, "*.json", SearchOption.AllDirectories).Take(40))
                {
                    var fi = new FileInfo(f);
                    sb.AppendLine($"  {f}  ({fi.Length} octets)");
                    var n = fi.Name.ToLowerInvariant();
                    if (n.Contains("user") || n.Contains("token") || n.Contains("auth") || n.Contains("cred")) continue;     // jamais le contenu des fichiers de connexion
                    try
                    {
                        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f));
                        var first = node is System.Text.Json.Nodes.JsonArray arr ? arr.FirstOrDefault() : node;
                        if (first is System.Text.Json.Nodes.JsonObject o) sb.AppendLine("     clés : " + string.Join(", ", o.Select(kv => kv.Key)) + (node is System.Text.Json.Nodes.JsonArray aa ? $"  [{aa.Count} entrées]" : ""));
                        if (first is System.Text.Json.Nodes.JsonObject o2 && o2["product"] is System.Text.Json.Nodes.JsonObject pr) sb.AppendLine("     product : " + string.Join(", ", pr.Select(kv => kv.Key)));
                    }
                    catch { sb.AppendLine("     (illisible)"); }
                }
            var (code, output) = RunNile("library list").GetAwaiter().GetResult();
            sb.AppendLine("nile library list → code " + code);
            sb.AppendLine(output.Length > 1500 ? output.Substring(0, 1500) : output);
        }
        catch (Exception ex) { sb.AppendLine("Erreur : " + ex.Message); }
        try { File.WriteAllText(path, sb.ToString()); } catch { }
        return path;
    }

    /// <summary>Identifiant Amazon du jeu : lien choisi à la main, sinon correspondance de nom (exacte puis approchée) avec ma bibliothèque Nile.</summary>
    string FindAmazonId(Game g)
    {
        var manual = MetaOverrides.Get(g.Id)?.Target;
        if (manual != null && manual.Contains("amzn1.adg.product")) return manual.Substring(manual.LastIndexOf('/') + 1);
        string Clean(string label) => System.Text.RegularExpressions.Regex.Replace(label, @"\s*\([0-9a-fA-F\-]{6}\)\s*$", "").Trim();
        var lst = LauncherLocal.AmazonAll().Select(a => (Key: LooseName(Clean(a.Label)), a.Target)).ToList();
        var n = LooseName(g.Name);
        var hit = lst.FirstOrDefault(x => x.Key == n);
        if (hit.Target == null) hit = lst.FirstOrDefault(x => AchSources.ContainsSameGame(n, x.Key) || AchSources.ContainsSameGame(x.Key, n));
        if (hit.Target == null && n.Length >= 3) hit = lst.FirstOrDefault(x => x.Key.StartsWith(n) || n.StartsWith(x.Key));
        return hit.Target == null ? null : hit.Target.Substring(hit.Target.LastIndexOf('/') + 1);
    }


    // ---- progression partagée : lue par la fiche du jeu (barre sous le bloc JOUER / INSTALLER)
    internal sealed class InstState { public string Store = ""; public double Pct = -1; public string Info = ""; public bool Done, Ok; public DateTime End; public Action Cancel, Pause, Resume; public bool Paused; public Action Open; }
    internal static readonly Dictionary<int, InstState> InstallStates = new();
    internal static InstState BeginInstallState(Game g, string store, Action cancel) { var st = new InstState { Store = store, Cancel = cancel }; lock (InstallStates) InstallStates[g.Id] = st; return st; }
    internal bool DetailOpenFor(Game g) { try { return Application.Current.Windows.OfType<DetailWindow>().Any(w => w.IsVisible && w.GameId == g.Id); } catch { return false; } }

    /// <summary>Installation dans une fenêtre de Sanctuary : progression, journal de Nile et annulation (plus de fenêtre de commande).</summary>
    void ShowNileInstall(Game g, string exe, string args, string tool = "Nile", string[] altArgs = null, Func<bool> verify = null)
    {
        var accent = tool == "Nile" ? System.Windows.Media.Color.FromRgb(0xff, 0x99, 0x00) : tool == "GOG" ? System.Windows.Media.Color.FromRgb(0xb0, 0x6a, 0xe0) : System.Windows.Media.Color.FromRgb(0x2d, 0x8c, 0xff);
        var accent2 = System.Windows.Media.Color.FromRgb((byte)Math.Min(255, accent.R + 70), (byte)Math.Min(255, accent.G + 70), (byte)Math.Min(255, accent.B + 70));
        var storeName = tool == "Nile" ? "AMAZON GAMES (NILE)" : tool == "GOG" ? "GOG (GOGDL)" : "EPIC GAMES (LEGENDARY)";
        var win = new Window { Title = $"Installation — {g.Name}", Width = 680, Height = 300, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, ResizeMode = ResizeMode.NoResize, FontFamily = new System.Windows.Media.FontFamily("Segoe UI") };
        var card = new System.Windows.Controls.Border
        {
            Margin = new Thickness(14), CornerRadius = new CornerRadius(18), Padding = new Thickness(22),
            Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1c, 0x20, 0x2c), System.Windows.Media.Color.FromRgb(0x0e, 0x10, 0x16), 90),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.7, Color = accent },
        };
        card.MouseLeftButtonDown += (_, ev) => { try { win.DragMove(); } catch { } };
        var root = new System.Windows.Controls.Grid();
        root.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition());
        var cover = new System.Windows.Controls.Border { Width = 104, Height = 144, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x25, 0x2a, 0x38)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.6 } };
        if (g.Cover != null) cover.Background = new System.Windows.Media.ImageBrush(g.Cover) { Stretch = System.Windows.Media.Stretch.UniformToFill };
        else cover.Child = new System.Windows.Controls.TextBlock { Text = "⬇", FontSize = 36, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x99, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(cover);
        var right = new System.Windows.Controls.StackPanel(); System.Windows.Controls.Grid.SetColumn(right, 1); root.Children.Add(right);
        right.Children.Add(new System.Windows.Controls.TextBlock { Text = storeName, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(accent2) });
        right.Children.Add(new System.Windows.Controls.TextBlock { Text = g.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 8) });
        var bigPct = new System.Windows.Controls.TextBlock { Text = "0 %", FontSize = 40, FontWeight = FontWeights.Black, Foreground = System.Windows.Media.Brushes.White, FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Segoe UI") };
        right.Children.Add(bigPct);
        var bar = new NiceBar(accent, accent2) { Margin = new Thickness(0, 6, 0, 8) };
        right.Children.Add(bar);
        var pct = new System.Windows.Controls.TextBlock { Text = "Démarrage…", FontSize = 12, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xb0, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
        right.Children.Add(pct);
        var cancel = new System.Windows.Controls.Button { Content = "⏹  Arrêter", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 14, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var pauseB = new System.Windows.Controls.Button { Content = "⏸  Pause", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 14, 8, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var btnRow = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        btnRow.Children.Add(pauseB); btnRow.Children.Add(cancel); right.Children.Add(btnRow);
        card.Child = root; win.Content = card;

        Process proc = null; bool finished = false;
        var st = BeginInstallState(g, storeName, () => { try { if (!finished) proc?.Kill(true); } catch { } });
        st.Pause = () => { try { if (!finished) { ProcTree.Suspend(proc); st.Paused = true; } } catch { } };
        st.Resume = () => { try { ProcTree.Resume(proc); st.Paused = false; } catch { } };
        pauseB.Click += (_, _) => { if (st.Paused) { st.Resume(); pauseB.Content = "⏸  Pause"; } else { st.Pause(); pauseB.Content = "▶  Reprendre"; } };
        var lastOut = new List<string>();
        void Append(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            LogAdd(tool + " : " + line.Trim());
            if (!line.Contains("%")) lastOut.Add(line.Trim()); if (lastOut.Count > 4) lastOut.RemoveAt(0);          // dernières lignes (hors progression) : affichées si rien n'est installé
            var m = System.Text.RegularExpressions.Regex.Match(line, @"(\d{1,3}(?:[.,]\d+)?)\s*%");
            if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v <= 100)
            {
                bar.IsIndeterminate = false; bar.Value = v; bigPct.Text = $"{v:0} %";
                var sp = System.Text.RegularExpressions.Regex.Match(line, @"(\d+(?:[.,]\d+)?)\s*([KMG]i?B)/s", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var eta = System.Text.RegularExpressions.Regex.Match(line, @"ETA:?\s*([\d:]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var info = new List<string>();
                if (sp.Success) info.Add($"⚡ {sp.Groups[1].Value} {sp.Groups[2].Value}/s");
                if (eta.Success) info.Add($"⏱ reste {eta.Groups[1].Value}");
                pct.Text = info.Count > 0 ? string.Join("   ·   ", info) : "Téléchargement en cours…";
                st.Pct = v; st.Info = pct.Text;
                SetStatus($"⬇ {g.Name} : {v:0} %");
            }
            else { pct.Text = line.Trim(); st.Info = pct.Text; }
        }
        cancel.Click += (_, _) => { try { if (!finished) proc?.Kill(true); } catch { } win.Close(); };
        win.Closing += (_, _) => { try { if (!finished) proc?.Kill(true); } catch { } };
        if (!DetailOpenFor(g)) win.Show();          // fiche du jeu ouverte : la progression s'affiche dans la fiche, sous JOUER / INSTALLER

        _ = Task.Run(async () =>
        {
            try
            {
                async Task RunOnce(string a)
                {
                    var psi = new ProcessStartInfo(exe, a) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe), StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
                    proc = Process.Start(psi);
                    ChildJob.Add(proc);
                    async Task Pump(StreamReader r)
                    {
                        var sb = new System.Text.StringBuilder(); var buf = new char[256]; int n;
                        while ((n = await r.ReadAsync(buf, 0, buf.Length)) > 0)
                            for (int i = 0; i < n; i++)
                            {
                                var ch = buf[i];
                                if (ch == '\r' || ch == '\n') { if (sb.Length > 0) { var line = sb.ToString(); sb.Clear(); await Dispatcher.InvokeAsync(() => Append(line)); } }
                                else sb.Append(ch);
                            }
                    }
                    try { proc.StandardInput.WriteLine("y"); proc.StandardInput.Flush(); } catch { }       // confirmation éventuelle
                    await Task.WhenAll(Pump(proc.StandardOutput), Pump(proc.StandardError));
                    await proc.WaitForExitAsync();
                }
                await RunOnce(args);
                // l'outil a parfois fini « avec succès » sans rien télécharger (langue absente du jeu…) : on vérifie, puis on réessaie avec d'autres réglages
                foreach (var alt in altArgs ?? Array.Empty<string>())
                {
                    if (proc.ExitCode != 0 || verify == null || verify()) break;
                    await Dispatcher.InvokeAsync(() => { pct.Text = "Rien reçu : nouvel essai avec d'autres réglages…"; bar.IsIndeterminate = true; });
                    LogAdd(tool + " : rien téléchargé, nouvel essai : " + alt);
                    await RunOnce(alt);
                }
                finished = true;
                int code = proc.ExitCode;
                if (code == 0 && verify != null && !verify()) { code = 99; LogAdd(tool + " : terminé sans aucun fichier installé."); }
                await Dispatcher.InvokeAsync(async () =>
                {
                    bar.IsIndeterminate = false; bar.Value = code == 0 ? 100 : bar.Value;
                    pct.Text = code == 0 ? "✔ Installation terminée." : code == 99 ? "✖ Rien n'a été téléchargé. " + string.Join(" | ", lastOut) : "✖ L'installation s'est arrêtée (code " + code + ") — voir le journal de Sanctuary."; if (code == 0) bigPct.Text = "100 %";
                    st.Done = true; st.Ok = code == 0; st.End = DateTime.UtcNow; if (code == 0) st.Pct = 100; st.Info = pct.Text;
                    cancel.Content = "Fermer";
                    SetStatus(code == 0 ? $"✔ « {g.Name} » installé via {tool}." : $"✖ Installation de « {g.Name} » échouée.");
                    if (code == 0) { await ScanLaunchers(true); RefreshInstalled(); RefreshLibrary(); }
                });
            }
            catch (Exception ex) { finished = true; await Dispatcher.InvokeAsync(() => { pct.Text = "✖ " + ex.Message; cancel.Content = "Fermer"; st.Done = true; st.End = DateTime.UtcNow; st.Info = pct.Text; }); }
        });
    }
}

/// <summary>Barre de progression arrondie : dégradé de la couleur de la boutique, remplissage animé, mode « en attente » avec un reflet qui va et vient.</summary>
public class NiceBar : System.Windows.Controls.Grid
{
    readonly System.Windows.Controls.Border fill = new();
    double val; bool indet = true;

    public NiceBar(System.Windows.Media.Color a, System.Windows.Media.Color b)
    {
        Height = 16;
        Children.Add(new System.Windows.Controls.Border { CornerRadius = new CornerRadius(8), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x30, 255, 255, 255)) });
        fill.CornerRadius = new CornerRadius(8); fill.HorizontalAlignment = HorizontalAlignment.Left; fill.Width = 0;
        fill.Background = new System.Windows.Media.LinearGradientBrush(a, b, 0);
        fill.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = a, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 };
        Children.Add(fill);
        SizeChanged += (_, _) => Apply();
        Loaded += (_, _) => Apply();
    }

    public double Value { get => val; set { val = Math.Clamp(value, 0, 100); Apply(); } }
    public bool IsIndeterminate { get => indet; set { indet = value; Apply(); } }

    void Apply()
    {
        if (ActualWidth <= 0) return;
        fill.BeginAnimation(FrameworkElement.WidthProperty, null); fill.BeginAnimation(FrameworkElement.MarginProperty, null);
        if (indet)
        {
            double w = ActualWidth * 0.28; fill.Width = w;
            fill.BeginAnimation(FrameworkElement.MarginProperty, new System.Windows.Media.Animation.ThicknessAnimation(new Thickness(0), new Thickness(ActualWidth - w, 0, 0, 0), TimeSpan.FromSeconds(1.1))
            { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, EasingFunction = new System.Windows.Media.Animation.SineEase() });
        }
        else
        {
            fill.Margin = new Thickness(0);
            fill.BeginAnimation(FrameworkElement.WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(ActualWidth * val / 100, TimeSpan.FromMilliseconds(350)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase() });
        }
    }
}
