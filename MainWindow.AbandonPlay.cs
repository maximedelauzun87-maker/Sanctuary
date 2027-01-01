using System.IO;
using System.IO.Compression;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace RAWGame;

/// <summary>Abandonware : le jeu téléchargé dans la section est décompressé, ajouté à la bibliothèque (collection « Abandonware ») et se lance par son bouton Jouer ; les jeux DOS passent par DOSBox.</summary>
public partial class MainWindow
{
    static string AbanCleanName(string file)
    {
        var n = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Replace('.', ' ');
        n = System.Text.RegularExpressions.Regex.Replace(n, @"[\(\[].*?[\)\]]|\bv?\d+\s\d+\b|\b(dos|win|windows|english|fr|eng|abandonware|download|setup|portable)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        n = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
        return n.Length == 0 ? Path.GetFileNameWithoutExtension(file) : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(n.ToLowerInvariant());
    }

    /// <summary>Crée (ou retrouve) la fiche du jeu, mémorise son exécutable et le range dans la collection Abandonware ; false si le jeu y était déjà.</summary>
    async Task<bool> AbanRegisterAsync(string name, string exe, bool say, string raw = null, string coll = "Recompilation")
    {
        if (IsSanctuaryPath(exe) || name.Trim().Equals("Sanctuary", StringComparison.OrdinalIgnoreCase)) return false;
        // fiche du jeu : IGDB si on le retrouve, sinon une fiche locale
            Game g = null;
            try { g = await AbanMatchAsync(name, raw, exe); } catch { }
            bool sepFiche = false;
            if (g != null && EmuEntryOf(g) != null) { g = null; sepFiche = true; }          // le jeu existe déjà en ROM d'émulateur : la recompilation a sa propre fiche
            lock (lib.Lock)
            {
                if (g == null) { var id = LocalId(sepFiche ? name + "|recomp" : name); g = new Game { Id = id, Name = name, Slug = "loc-" + Math.Abs(id) }; }
                if (!lib.Games.TryGetValue(g.Id.ToString(), out var have)) { lib.Games[g.Id.ToString()] = g; } else g = have;
                if (g.Platforms == null) g.Platforms = new();
                if (!g.Platforms.Contains("PC")) g.Platforms.Add("PC");
                g.Status = string.IsNullOrEmpty(g.Status) || g.Status == "toplay" ? "owned" : g.Status;
                if (g.Added <= 0) g.Added = Fr.Now;
            }
            lib.Save();
            var me = MetaOverrides.Get(g.Id) ?? new MetaEdit();
            me.Target = exe; MetaOverrides.Set(g.Id, me);
            await Dispatcher.InvokeAsync(() =>
            {
                var col = NewCollection(coll); if (col != null && !(coll == "Recompilation" && RecompRemoved(g.Id))) BulkAddToCollection(col, new[] { g });
                ApplyLaunch(g); BuildColList(); BuildLibPlats(); RefreshLibrary();
                bool dos = IsDosProgram(exe);
                if (say) SetStatus(dos && FindDosBox() == null
                    ? $"✔ « {g.Name} » ajouté, mais c'est un jeu DOS : installe DOSBox (dosbox.com) pour pouvoir le lancer."
                    : $"✔ « {g.Name} » est dans ta bibliothèque (collection « " + coll + " ») : prêt à jouer.");
            });
        return true;
    }

    /// <summary>Retrouve le bon jeu sur IGDB. Les indices viennent du fichier .exe lui-même (nom du produit et description dans ses propriétés, nom du fichier)
    /// et du nom du dossier ; plusieurs requêtes, puis le meilleur score (nom identique, mots communs, année, jeu PC / DOS ancien, numéro de suite cohérent).
    /// Null si rien de convaincant : fiche locale plutôt qu'un mauvais jeu.</summary>
    async Task<Game> AbanMatchAsync(string name, string raw, string exe = null)
    {
        var R = System.Text.RegularExpressions.Regex.Match(raw ?? name ?? "", @"(?<!\d)(19[789]\d|20[01]\d)(?!\d)");
        int? year = R.Success ? int.Parse(R.Value) : null;
        string Clean(string t) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(t ?? "", @"\b(19[789]\d|20[01]\d)\b|\bv?\d+(\.\d+)+\b|\b(cd|dvd)\s?\d*\b|[®™©]", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase), @"\s+", " ").Trim();
        var baseName = Clean(name); if (baseName.Length == 0) baseName = name;
        // indices propres à l'exécutable
        var exeNames = new List<string>();
        try
        {
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var generic = new System.Text.RegularExpressions.Regex(@"^$|microsoft|windows|dosbox|setup|install|launcher|loader|^(game|start|run|play|main|launch|go|app|client|win|dos)$|unknown", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                foreach (var t in new[] { vi.ProductName, vi.FileDescription, vi.InternalName })
                {
                    var n = Clean((t ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(t) : t);
                    if (n.Length >= 3 && !generic.IsMatch(n) && !exeNames.Contains(n, StringComparer.OrdinalIgnoreCase)) exeNames.Add(n);
                }
                var fn = Clean(Path.GetFileNameWithoutExtension(exe).Replace('_', ' ').Replace('-', ' '));
                if (fn.Length >= 4 && !generic.IsMatch(fn) && !exeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)) exeNames.Add(fn);
            }
        }
        catch { }
        var names = new List<string> { baseName }; names.AddRange(exeNames);
        var queries = new List<string>(names);
        if (!string.Equals(baseName, name, StringComparison.OrdinalIgnoreCase)) queries.Add(name);
        var sub = System.Text.RegularExpressions.Regex.Split(baseName, @"\s[:\-–]\s|:")[0].Trim();
        if (sub.Length > 2 && !string.Equals(sub, baseName, StringComparison.OrdinalIgnoreCase)) queries.Add(sub);
        var seen = new HashSet<int>(); var cands = new List<Game>();
        foreach (var q in queries.Distinct(StringComparer.OrdinalIgnoreCase).Take(5))
        {
            try { var (res, _, _) = await igdb.SearchAsync(q, 1, "", "", ""); foreach (var g in res) if (seen.Add(g.Id)) cands.Add(g); } catch { }
        }
        static HashSet<string> Tok(string t) => System.Text.RegularExpressions.Regex.Matches((t ?? "").ToLowerInvariant(), @"[a-z0-9]+").Select(m => m.Value).Where(w => w != "the" && w != "of" && w != "a").ToHashSet();
        double NameScore(Game g, string nm)
        {
            var qt = Tok(nm); var ct = Tok(g.Name); double sc;
            if (NormName(g.Name) == NormName(nm)) return 100;
            int inter = qt.Intersect(ct).Count(), uni = qt.Union(ct).Count();
            sc = uni == 0 ? 0 : 70.0 * inter / uni;
            if (qt.Count > 0 && qt.IsSubsetOf(ct)) sc += 12;
            foreach (var w in qt) if (w.All(char.IsDigit) && !ct.Contains(w)) sc -= 25;       // « 2 » demandé mais absent du titre trouvé
            foreach (var w in ct) if (w.All(char.IsDigit) && w.Length <= 4 && !qt.Contains(w)) sc -= 20;       // le titre trouvé est une suite qu'on ne demande pas
            return sc;
        }
        Game best = null; double bestScore = 0; string via = "";
        foreach (var g in cands)
        {
            double sc = 0; string v = "";
            foreach (var nm in names) { var x = NameScore(g, nm); if (nm != baseName) x += 6; if (x > sc) { sc = x; v = nm; } }       // le nom lu dans l'exécutable pèse un peu plus que celui du dossier
            var ry = System.Text.RegularExpressions.Regex.Match(g.Released ?? "", @"(19|20)\d\d");
            if (ry.Success)
            {
                int y = int.Parse(ry.Value);
                if (year.HasValue) sc += y == year ? 25 : Math.Abs(y - year.Value) <= 1 ? 10 : Math.Abs(y - year.Value) > 3 ? -15 : 0;
                else if (y <= 2010) sc += 8;
            }
            if ((g.Platforms ?? new()).Any(p => p != null && System.Text.RegularExpressions.Regex.IsMatch(p, @"PC|DOS|Windows|Mac", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) sc += 8;
            if (!string.IsNullOrEmpty(g.Image)) sc += 5;
            if (sc > bestScore) { bestScore = sc; best = g; via = v; }
        }
        LogAdd($"Abandonware : « {raw ?? name} »" + (exeNames.Count > 0 ? " (exe : " + string.Join(" / ", exeNames) + ")" : "") + $" → {(best != null && bestScore >= 55 ? best.Name + " via « " + via + " »" : "aucune correspondance")} (score {bestScore:0})");
        return best != null && bestScore >= 55 ? best : null;
    }

    /// <summary>Vrai pour Sanctuary lui-même (son dossier, son exécutable ou un dossier nommé Sanctuary) : jamais un jeu abandonware.</summary>
    static bool IsSanctuaryPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var p = path.Trim().Trim('"');
            if (System.Text.RegularExpressions.Regex.IsMatch(p, @"sanctuary", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            var me = AppContext.BaseDirectory.TrimEnd('\\');
            return p.StartsWith(me + "\\", StringComparison.OrdinalIgnoreCase) || p.Equals(me, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>L'exécutable du jeu parmi les fichiers extraits (sans installateurs ni utilitaires).</summary>
    static string AbanPickExe(string dir)
    {
        var bad = new System.Text.RegularExpressions.Regex(@"setup|install|unins|uninst|config|setsound|readme|dosbox|vcredist|dxsetup|redist|crack|patch|update|help", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var all = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".com", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)).ToList();
        var good = all.Where(f => !bad.IsMatch(Path.GetFileName(f))).ToList();
        var pool = good.Count > 0 ? good : all;
        return pool.OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(f => f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault();
    }

    /// <summary>Programme DOS : .com / .bat, ou .exe sans en-tête Windows (PE).</summary>
    static bool IsDosProgram(string path)
    {
        try
        {
            var e = Path.GetExtension(path).ToLowerInvariant();
            if (e is ".com" or ".bat") return true;
            if (e != ".exe") return false;
            using var fs = File.OpenRead(path);
            var h = new byte[64]; if (fs.Read(h, 0, 64) < 64 || h[0] != 'M' || h[1] != 'Z') return false;
            int pe = BitConverter.ToInt32(h, 0x3C);
            if (pe <= 0 || pe > fs.Length - 4) return true;
            fs.Seek(pe, SeekOrigin.Begin); var sig = new byte[4]; fs.Read(sig, 0, 4);
            return !(sig[0] == 'P' && sig[1] == 'E' && sig[2] == 0 && sig[3] == 0);
        }
        catch { return false; }
    }

    string FindDosBox()
    {
        if (!string.IsNullOrWhiteSpace(cfg.DosBoxExe) && File.Exists(cfg.DosBoxExe.Trim())) return cfg.DosBoxExe.Trim();          // choisi dans Paramètres > Launchers > Abandonware
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Paths.Data };
        foreach (var r in roots.Where(Directory.Exists))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(r, "DOSBox*", SearchOption.TopDirectoryOnly).Concat(new[] { r }))
                    foreach (var exe in new[] { "DOSBox.exe", "dosbox-x.exe", "dosbox-staging.exe" })
                    { var p = Path.Combine(d, exe); if (File.Exists(p)) return p; }
            }
            catch { }
        }
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            try { var p = Path.Combine(d.Trim(), "dosbox.exe"); if (File.Exists(p)) return p; } catch { }
        return null;
    }

    /// <summary>Option de lancement d'un programme choisi à la main ; les programmes DOS passent par DOSBox.</summary>
    LaunchOption PersoOption(string name, string target)
    {
        var t = target.Trim('"');
        if (!t.Contains("://") && File.Exists(t) && IsDosProgram(t) && FindDosBox() is string dbx)
            return new LaunchOption { Store = "Perso", Name = name, Target = dbx, WorkDir = Path.GetDirectoryName(t), Args = $"\"{t}\" -exit" + (string.IsNullOrWhiteSpace(cfg.DosBoxArgs) ? "" : " " + cfg.DosBoxArgs.Trim()) };
        return new LaunchOption { Store = "Perso", Name = name, Target = target, WorkDir = target.Contains("://") ? null : Path.GetDirectoryName(target) };
    }
}
