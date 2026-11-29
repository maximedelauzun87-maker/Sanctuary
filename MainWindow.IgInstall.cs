using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace RAWGame;

/// <summary>
/// INSTALLER un jeu IndieGala SANS le client : Sanctuary télécharge lui-même les fichiers du jeu sur le serveur de contenu d'IndieGala
/// (même méthode que le client et que l'outil libre FreeCarnival : liste des fichiers, liste des morceaux de 1 Mo, vérification SHA-256).
/// Les informations du jeu (dossier du serveur, version) viennent du fichier de bibliothèque que le client IndieGala a déjà enregistré sur ce PC.
/// </summary>
public partial class MainWindow
{
    static readonly HashSet<string> igInstalling = new();
    const string IgCdn = "https://content.indiegalacdn.com";

    sealed class IgProd { public string Name = "", Slug = "", Ns = "", Key = ""; public List<(string Os, string Ver, string Date, int Enabled)> Vers = new(); }

    static string IgDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IGClient");

    static string IgInstallRoot()
    {
        try
        {
            var f = Path.Combine(IgDataDir, "storage", "install-path.json");
            if (File.Exists(f)) { var s = JsonSerializer.Deserialize<string>(File.ReadAllText(f)); if (!string.IsNullOrWhiteSpace(s)) return s.Replace('/', '\\'); }
        }
        catch { }
        return @"C:\IGClientGames";
    }

    static List<IgProd> IgProducts()
    {
        var res = new List<IgProd>();
        var f = Path.Combine(IgDataDir, "config.json");
        if (!File.Exists(f)) return res;
        using var doc = JsonDocument.Parse(File.ReadAllText(f));
        string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : (e.TryGetProperty(n, out var w) && w.ValueKind == JsonValueKind.Number ? w.GetRawText() : "");
        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object)
            {
                if (e.TryGetProperty("prod_slugged_name", out _) && e.TryGetProperty("prod_id_key_name", out _) && e.TryGetProperty("prod_dev_namespace", out _))
                {
                    var p = new IgProd { Name = S(e, "prod_name"), Slug = S(e, "prod_slugged_name"), Ns = S(e, "prod_dev_namespace"), Key = S(e, "prod_id_key_name") };
                    if (e.TryGetProperty("version", out var vs) && vs.ValueKind == JsonValueKind.Array)
                        foreach (var v in vs.EnumerateArray())
                        {
                            int en = v.TryGetProperty("enabled", out var ev) && ev.ValueKind == JsonValueKind.Number ? ev.GetInt32() : 0;
                            p.Vers.Add((S(v, "os"), S(v, "version"), S(v, "date"), en));
                        }
                    if (p.Slug != "" && p.Key != "" && !res.Any(x => x.Slug == p.Slug)) res.Add(p);
                    return;
                }
                foreach (var pr in e.EnumerateObject()) Walk(pr.Value);
            }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x);
        }
        Walk(doc.RootElement);
        return res;
    }

    static IgProd IgFindProduct(string name)
    {
        var all = IgProducts(); var n = NormName(name);
        return all.FirstOrDefault(p => NormName(p.Name) == n) ?? all.FirstOrDefault(p => NormName(p.Slug.Replace('-', ' ')) == n);
    }

    /// <summary>Lance l'installation directe. Renvoie false si le jeu n'est pas dans la bibliothèque du client (on retombe alors sur l'ouverture du client).</summary>
    internal bool IgNativeInstall(Game g)
    {
        IgProd p = null;
        try { p = IgFindProduct(g.Name); } catch (Exception ex) { LogAdd("IndieGala (installation directe) : " + ex.Message); }
        if (p == null) { LogAdd("IndieGala : « " + g.Name + " » absent de la bibliothèque du client, installation directe impossible."); return false; }
        var ver = p.Vers.Where(v => v.Os == "win").OrderByDescending(v => v.Enabled).ThenByDescending(v => v.Date, StringComparer.Ordinal).Select(v => ((string, string)?)(v.Os, v.Ver)).FirstOrDefault();
        if (ver == null) { LogAdd("IndieGala : pas de version Windows pour " + g.Name); return false; }
        var dir = Path.Combine(IgInstallRoot(), p.Slug);
        IgRun(g, p, ver.Value.Item1, ver.Value.Item2, dir, "installation");
        return true;
    }

    /// <summary>Télécharge (ou vérifie / répare / met à jour) un jeu dans son dossier, en arrière-plan.</summary>
    void IgRun(Game g, IgProd p, string os, string ver, string dir, string verb)
    {
        lock (igInstalling) { if (!igInstalling.Add(p.Slug)) { SetStatusText("IndieGala : « " + g.Name + " » est déjà en cours de traitement."); return; } }
        SetStatusText("IndieGala : " + verb + " de « " + g.Name + " » (" + dir + ")…");
        LogAdd("IndieGala : " + verb + " de " + g.Name + " (" + p.Slug + " v" + ver + ") dans " + dir);
        var cts = new CancellationTokenSource();
        var ui = IgProgressWindow(g, verb, cts);
        _ = Task.Run(async () =>
        {
            try
            {
                await IgDownload(p, os, ver, dir, msg => Dispatcher.BeginInvoke(new Action(() => SetStatusText(msg))), cts.Token, (pc, info) => Dispatcher.BeginInvoke(new Action(() => ui.Progress(pc, info))));
                try { File.WriteAllText(Path.Combine(dir, ".sanctuary_igversion"), ver); } catch { }
                try { IndieGalaLibrary.InstallForm.SaveLocation(g.Name, dir); } catch { }
                await ScanLaunchers(true);
                await Dispatcher.InvokeAsync(() => { ApplyLaunch(g); RefreshLibrary(); SetStatusText("✔ IndieGala : " + verb + " de « " + g.Name + " » terminée."); ui.Done(true, "✔ Terminé."); });
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(new Action(() => { SetStatusText("IndieGala : " + verb + " de « " + g.Name + " » annulée (relance pour reprendre)."); ui.Done(false, "Annulé — relance INSTALLER pour reprendre là où ça s'est arrêté."); }));
            }
            catch (Exception ex)
            {
                LogAdd("IndieGala " + verb + " : " + ex);
                Dispatcher.BeginInvoke(new Action(() => { SetStatusText("IndieGala : échec (" + verb + " de « " + g.Name + " ») — " + ex.Message); ui.Done(false, "✖ " + ex.Message + " (relance pour reprendre)"); }));
            }
            finally { lock (igInstalling) igInstalling.Remove(p.Slug); cts.Dispose(); }
        });
    }

    sealed class IgUi { public Action<double, string> Progress = (_, _) => { }; public Action<bool, string> Done = (_, _) => { }; }

    /// <summary>Fenêtre de progression, même présentation que GOG / Epic / Amazon : jaquette, gros pourcentage, barre, vitesse, temps restant, Annuler.</summary>
    IgUi IgProgressWindow(Game g, string verb, CancellationTokenSource cts, string store = "INDIEGALA")
    {
        var ui = new IgUi();
        var st = BeginInstallState(g, store + " · " + verb.ToUpperInvariant(), () => { try { cts.Cancel(); igPaused = false; } catch { } });
        st.Pause = () => { igPaused = true; st.Paused = true; };
        st.Resume = () => { igPaused = false; st.Paused = false; };
        try
        {
            var accent = System.Windows.Media.Color.FromRgb(0xe5, 0x3a, 0x4b);
            var accent2 = System.Windows.Media.Color.FromRgb(0xff, 0x8a, 0x6a);
            var win = new Window { Title = $"{verb} — {g.Name}", Width = 680, Height = 300, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, ResizeMode = ResizeMode.NoResize, FontFamily = new System.Windows.Media.FontFamily("Segoe UI") };
            var card = new System.Windows.Controls.Border
            {
                Margin = new Thickness(14), CornerRadius = new CornerRadius(18), Padding = new Thickness(22),
                Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1c, 0x20, 0x2c), System.Windows.Media.Color.FromRgb(0x0e, 0x10, 0x16), 90),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.7, Color = accent },
            };
            card.MouseLeftButtonDown += (_, _) => { try { win.DragMove(); } catch { } };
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
            right.Children.Add(new System.Windows.Controls.TextBlock { Text = store + " · " + verb.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(accent2) });
            right.Children.Add(new System.Windows.Controls.TextBlock { Text = g.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 8) });
            var bigPct = new System.Windows.Controls.TextBlock { Text = "0 %", FontSize = 40, FontWeight = FontWeights.Black, Foreground = System.Windows.Media.Brushes.White, FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Segoe UI") };
            right.Children.Add(bigPct);
            var bar = new NiceBar(accent, accent2) { Margin = new Thickness(0, 6, 0, 8) };
            right.Children.Add(bar);
            var info = new System.Windows.Controls.TextBlock { Text = "Démarrage…", FontSize = 12, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xb0, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
            right.Children.Add(info);
            var cancel = new System.Windows.Controls.Button { Content = "Annuler", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Cursor = System.Windows.Input.Cursors.Hand };
            right.Children.Add(cancel);
            card.Child = root; win.Content = card;
            bool finished = false;
            cancel.Click += (_, _) => { if (!finished) { try { cts.Cancel(); } catch { } } win.Close(); };
            win.Closing += (_, _) => { if (!finished) { try { cts.Cancel(); } catch { } } };
            ui.Progress = (pc, text) =>
            {
                if (finished) return;
                st.Pct = pc; st.Info = text;
                if (pc < 0) { bar.IsIndeterminate = true; info.Text = text; return; }
                bar.IsIndeterminate = false; bar.Value = pc; bigPct.Text = $"{pc:0} %"; info.Text = text;
                SetStatus($"⬇ {g.Name} : {pc:0} %");
            };
            ui.Done = (ok, text) =>
            {
                finished = true; st.Done = true; st.Ok = ok; st.End = DateTime.UtcNow; st.Info = text; if (ok) st.Pct = 100; bar.IsIndeterminate = false; if (ok) { bar.Value = 100; bigPct.Text = "100 %"; }
                info.Text = text; cancel.Content = "Fermer";
            };
            if (!DetailOpenFor(g)) win.Show();          // fiche ouverte : progression dans la fiche
        }
        catch (Exception ex) { LogAdd("IndieGala (fenêtre de progression) : " + ex.Message); }
        return ui;
    }

    static (string Os, string Ver)? IgLatest(IgProd p) =>
        p.Vers.Where(v => v.Os == "win").OrderByDescending(v => v.Enabled).ThenByDescending(v => v.Date, StringComparer.Ordinal).Select(v => ((string, string)?)(v.Os, v.Ver)).FirstOrDefault();

    /// <summary>Clic droit > vérifier / mettre à jour : contrôle tous les fichiers du jeu, retélécharge ceux qui manquent ou sont abîmés, installe la dernière version.</summary>
    void CardMenu_IgVerify(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender); if (g == null) return;
        IgProd p = null;
        try { p = IgFindProduct(g.Name); } catch { }
        if (p == null) { SetStatusText("IndieGala : « " + g.Name + " » n'est pas dans la bibliothèque du client IndieGala."); return; }
        var dir = Path.Combine(IgInstallRoot(), p.Slug);
        if (!Directory.Exists(dir)) { try { var loc = IndieGalaLibrary.InstallForm.LoadLocations(); if (loc.TryGetValue(g.Name, out var d) && Directory.Exists(d)) dir = d; } catch { } }
        if (!Directory.Exists(dir)) { SetStatusText("IndieGala : « " + g.Name + " » n'est pas installé par Sanctuary."); return; }
        var latest = IgLatest(p); if (latest == null) { SetStatusText("IndieGala : pas de version Windows pour « " + g.Name + " »."); return; }
        string cur = null; try { cur = File.ReadAllText(Path.Combine(dir, ".sanctuary_igversion")).Trim(); } catch { }
        IgRun(g, p, latest.Value.Os, latest.Value.Ver, dir, cur != null && cur != latest.Value.Ver ? "mise à jour" : "vérification");
    }

    static List<string[]> IgCsv(string t)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var sb = new StringBuilder(); bool q = false, any = false;
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (q) { if (c == '"') { if (i + 1 < t.Length && t[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') { q = true; any = true; }
            else if (c == ',') { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < t.Length && t[i + 1] == '\n') i++;
                if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
                row.Clear(); sb.Clear(); any = false;
            }
            else { sb.Append(c); any = true; }
        }
        if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    static string IgPath(string s) => s.Replace('\\', '/').TrimStart('/');

    volatile bool igPaused;
    async Task IgDownload(IgProd p, string os, string version, string dir, Action<string> say, CancellationToken tok = default, Action<double, string> prog = null)
    {
        igPaused = false;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("galaClient");
        var baseUrl = $"{IgCdn}/DevShowCaseSourceVolume/dev_fold_{p.Ns}/{p.Key}/{os}/";
        say("IndieGala : lecture de la liste des fichiers…"); prog?.Invoke(-1, "Lecture de la liste des fichiers…");
        // les noms de fichiers sont en Latin-1 dans les listes
        var man = IgCsv(Encoding.Latin1.GetString(await http.GetByteArrayAsync(baseUrl + version + "_manifest.csv", tok)));
        var chk = IgCsv(Encoding.Latin1.GetString(await http.GetByteArrayAsync(baseUrl + version + "_manifest_chunks.csv", tok)));
        if (man.Count < 2) throw new Exception("liste des fichiers vide");
        int Col(string[] h, string n) => Array.FindIndex(h, x => x.Trim('\uFEFF', ' ') == n);
        var mh = man[0]; int cSize = Col(mh, "Size in Bytes"), cFlags = Col(mh, "Flags"), cName = Col(mh, "File Name"), cTag = Col(mh, "Change Tag");
        if (cSize < 0 || cName < 0) throw new Exception("format de liste inattendu");
        var rootFull = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        var files = new List<(string Key, string Path, long Size)>();
        long total = 0;
        foreach (var r in man.Skip(1))
        {
            if (r.Length <= cName) continue;
            bool removed = cTag >= 0 && r.Length > cTag && r[cTag].Trim() == "removed";
            var rel = IgPath(r[cName]); if (rel == "") continue;
            var full = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', '\\')));
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) continue;       // jamais en dehors du dossier du jeu
            if (removed) { try { if (File.Exists(full)) File.Delete(full); } catch { } continue; }
            long size = long.TryParse(r[cSize], out var sz) ? sz : 0;
            int flags = cFlags >= 0 && r.Length > cFlags && int.TryParse(r[cFlags], out var fl) ? fl : 0;
            if (flags == 40) { Directory.CreateDirectory(full); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            if (size == 0) { if (!File.Exists(full)) File.Create(full).Dispose(); continue; }
            files.Add((rel, full, size)); total += size;
        }
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(rootFull)!);
            if (drive.IsReady && drive.AvailableFreeSpace < total + (200L << 20)) throw new Exception($"pas assez de place sur {drive.Name} ({total / 1048576} Mo nécessaires)");
        }
        catch (ArgumentException) { }
        var ch = chk[0]; int kPath = Col(ch, "Filepath"), kSha = Col(ch, "Chunk SHA");
        if (kPath < 0 || kSha < 0) throw new Exception("format de liste de morceaux inattendu");
        var chunks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var r in chk.Skip(1))
        {
            if (r.Length <= Math.Max(kPath, kSha)) continue;
            var k = IgPath(r[kPath]);
            if (!chunks.TryGetValue(k, out var l)) chunks[k] = l = new List<string>();
            l.Add(r[kSha]);
        }
        long done = 0; var sw = System.Diagnostics.Stopwatch.StartNew(); long lastSay = 0;
        void Report()
        {
            long now = sw.ElapsedMilliseconds; if (now - lastSay < 700) return; lastSay = now;
            long d = Interlocked.Read(ref done);
            double mbs = d / 1048576.0 / Math.Max(1, now / 1000.0), pc = d * 100.0 / Math.Max(1, total);
            var left = mbs > 0.05 ? TimeSpan.FromSeconds((total - d) / 1048576.0 / mbs) : TimeSpan.Zero;
            say($"IndieGala : « {p.Name} » {pc:0} %  ({d / 1048576} / {total / 1048576} Mo, {mbs:0.0} Mo/s)");
            prog?.Invoke(pc, $"⚡ {mbs:0.0} Mo/s   ·   ⏱ reste {(left.TotalHours >= 1 ? (int)left.TotalHours + " h " + left.Minutes + " min" : left.TotalMinutes >= 1 ? (int)left.TotalMinutes + " min " + left.Seconds + " s" : left.Seconds + " s")}   ·   {d / 1048576} / {total / 1048576} Mo");
        }
        using var sem = new SemaphoreSlim(12);
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = tok }, async (f, ct) =>
        {
            if (!chunks.TryGetValue(f.Key, out var list)) throw new Exception("morceaux introuvables pour " + f.Key);
            if (File.Exists(f.Path) && new FileInfo(f.Path).Length == f.Size && await Task.Run(() => IgFileOk(f.Path, list))) { Interlocked.Add(ref done, f.Size); Report(); return; }      // déjà là et intact (reprise / vérification)
            var part = f.Path + ".sanctuary_part";
            using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
            {
                for (int i = 0; i < list.Count; i += 8)
                {
                    while (igPaused && !ct.IsCancellationRequested) await Task.Delay(400, ct);          // en pause
                    var tasks = list.Skip(i).Take(8).Select(id => IgChunk(http, baseUrl, id, sem, ct)).ToList();
                    foreach (var data in await Task.WhenAll(tasks)) { await fs.WriteAsync(data, ct); Interlocked.Add(ref done, data.Length); }
                    Report();
                }
            }
            File.Move(part, f.Path, true);
        });
        say("IndieGala : « " + p.Name + " » téléchargé."); prog?.Invoke(100, "Finalisation…");
    }

    /// <summary>Le fichier est intact si chaque tranche de 1 Mo a la somme de contrôle attendue.</summary>
    static bool IgFileOk(string path, List<string> list)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            var buf = new byte[1 << 20];
            foreach (var id in list)
            {
                int n = 0; while (n < buf.Length) { int rd = fs.Read(buf, n, buf.Length - n); if (rd <= 0) break; n += rd; }
                if (n == 0) return false;
                var want = id.Contains('_') ? id.Substring(id.LastIndexOf('_') + 1) : id;
                if (!Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, n))).Equals(want, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return fs.ReadByte() < 0;
        }
        catch { return false; }
    }

    static async Task<byte[]> IgChunk(HttpClient http, string baseUrl, string id, SemaphoreSlim sem, CancellationToken ct)
    {
        var want = id.Contains('_') ? id.Substring(id.LastIndexOf('_') + 1) : id;
        Exception last = null;
        for (int a = 0; a < 5; a++)
        {
            await sem.WaitAsync(ct);
            try
            {
                var d = await http.GetByteArrayAsync(baseUrl + id, ct);
                if (Convert.ToHexString(SHA256.HashData(d)).Equals(want, StringComparison.OrdinalIgnoreCase)) return d;
                last = new Exception("somme de contrôle différente");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = ex; }
            finally { sem.Release(); }
            await Task.Delay(1000 * (1 << a), ct);
        }
        throw new Exception("morceau " + id + " : " + last?.Message);
    }
}
