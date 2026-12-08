using System.IO;
using System.Xml.Linq;

namespace RAWGame;

/// <summary>
/// Trophées PS3 de l'émulateur RPCS3 (lus localement dans les fichiers de RPCS3, sans passer par RPCN) : RPCS3 enregistre chaque jeu dans
/// dev_hdd0/home/&lt;utilisateur&gt;/trophy/NPWRxxxxx_00/ avec TROPCONF.SFM (liste des trophées, XML)
/// et TROPUSR.DAT (trophées obtenus et dates, binaire). Lecture locale, sans réseau.
/// </summary>
public class Rpcs3Client
{
    readonly Config cfg;
    readonly Action<string> log;
    public Rpcs3Client(Config cfg, Action<string> log) { this.cfg = cfg; this.log = log; }

    public bool Configured => !string.IsNullOrWhiteSpace(cfg.Rpcs3Path) || Rpcs3Library.DataRoot(cfg.Rpcs3Path) != null || (cfg.Ps3TrophyLinks != null && cfg.Ps3TrophyLinks.Count > 0);

    /// <summary>Dossier racine de RPCS3 (celui qui contient dev_hdd0) ; accepte aussi dev_hdd0 ou rpcs3.exe.</summary>
    string Root() => Rpcs3Library.DataRoot(cfg.Rpcs3Path);

    IEnumerable<string> TrophyDirs()
    {
        var home = Path.Combine(Root(), "dev_hdd0", "home");
        if (!Directory.Exists(home)) throw new Exception($"dossier introuvable : {home} (RPCS3 enregistre ses trophées dans dev_hdd0 : lance un jeu avec RPCS3 une fois, ou indique son dossier dans Paramètres)");
        foreach (var user in Directory.GetDirectories(home))
        {
            var t = Path.Combine(user, "trophy");
            if (Directory.Exists(t))
                foreach (var d in Directory.GetDirectories(t))
                    if (File.Exists(Path.Combine(d, "TROPCONF.SFM"))) yield return d;
        }
    }

    static uint U32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    static ulong U64(byte[] b, int o) => (ulong)U32(b, o) << 32 | U32(b, o + 4);

    /// <summary>Convertit l'horodatage RPCS3 (microsecondes, millisecondes ou secondes) en secondes Unix ; 0 si incohérent.</summary>
    static double Seconds(ulong v)
    {
        if (v == 0) return 0;
        double s = v > 100_000_000_000_000UL ? v / 1e6 : v > 100_000_000_000UL ? v / 1e3 : v;
        if (s > 6.0e10) s -= 62135596800.0;                          // RPCS3 compte depuis l'an 1 (et non 1970) : on ramène en secondes Unix
        return s > 1_100_000_000 && s < 4_100_000_000 ? s : 0;       // 2004 – 2099
    }

    /// <summary>Lit TROPUSR.DAT : identifiants des trophées obtenus avec leur date.</summary>
    static Dictionary<int, double> ReadEarned(string path)
    {
        var res = new Dictionary<int, double>();
        if (!File.Exists(path)) return res;
        var b = File.ReadAllBytes(path);
        if (b.Length < 0x30 || U32(b, 0) != 0x818F54AD) throw new Exception("TROPUSR.DAT : format non reconnu");
        int tables = (int)U32(b, 8);
        for (int t = 0; t < tables && 0x30 + (t + 1) * 0x20 <= b.Length; t++)
        {
            int h = 0x30 + t * 0x20;
            uint type = U32(b, h);
            int count = (int)U32(b, h + 12);
            long offset = (long)U64(b, h + 16);
            if (type != 6) continue;                     // 6 = état de chaque trophée (obtenu + dates)
            long pos = offset;
            for (int i = 0; i < count && pos + 0x10 <= b.Length; i++)
            {
                int size = (int)U32(b, (int)pos + 4);
                int d = (int)pos + 0x10;
                if (d + 0x18 <= b.Length)
                {
                    int id = (int)U32(b, d);
                    uint state = U32(b, d + 4);
                    double ts = Seconds(U64(b, d + 16));
                    if (ts == 0) ts = Seconds(U64(b, d + 8));
                    if (state != 0 || ts > 0) res[id] = ts;
                }
                pos += 0x10 + size;
            }
        }
        return res;
    }

    public List<AchGame> Games()
    {
        var list = new List<AchGame>();
        int dirs = 0;
        foreach (var dir in TrophyDirs())
        {
            dirs++;
            try
            {
                var doc = LoadXmlTolerant(Path.Combine(dir, "TROPCONF.SFM"));
                var title = doc.Descendants("title-name").FirstOrDefault()?.Value?.Trim();
                if (string.IsNullOrEmpty(title)) title = Path.GetFileName(dir);
                var trophies = doc.Descendants("trophy").ToList();
                var earned = ReadEarned(Path.Combine(dir, "TROPUSR.DAT"));
                bool plat = false;
                foreach (var t in trophies)
                    if (int.TryParse((string)t.Attribute("id"), out var id) && earned.ContainsKey(id)
                        && string.Equals((string)t.Attribute("ttype"), "P", StringComparison.OrdinalIgnoreCase)) plat = true;
                int total = trophies.Count(t => !string.Equals((string)t.Attribute("ttype"), "", StringComparison.Ordinal));
                int got = trophies.Count(t => int.TryParse((string)t.Attribute("id"), out var id) && earned.ContainsKey(id));
                var icon = Path.Combine(dir, "ICON0.PNG");
                list.Add(new AchGame
                {
                    Source = "rpcs3", Name = title, Earned = got, Total = total, Platinum = plat,
                    Detail = "PS3 (RPCS3)", Last = earned.Count > 0 ? earned.Values.Max() : 0,
                    Icon = File.Exists(icon) ? new Uri(icon).AbsoluteUri : null,
                });
            }
            catch (Exception ex) { log?.Invoke($"RPCS3 {Path.GetFileName(dir)} : {ex.Message}"); }
        }
        if (dirs == 0) throw new Exception("aucun dossier de trophées trouvé (lancez un jeu avec trophées dans RPCS3, ou vérifiez le dossier)");
        if (list.Count == 0) throw new Exception("dossiers trouvés mais illisibles — voir le journal");
        // plusieurs profils RPCS3 : on garde le meilleur résultat par jeu
        return list.GroupBy(g => g.Name).Select(x => x.OrderByDescending(g => g.Earned).First()).ToList();
    }

    /// <summary>Liste des trophées d'un jeu PS3 (titre, description, obtenu ou non), en français si RPCS3 a gardé TROP_02.SFM.</summary>
    static readonly HashSet<string> StopWords = new() { "the", "of", "and", "a", "edition", "game", "year", "remastered", "hd", "collection", "playstation", "ps3", "version", "complete", "ultimate", "deluxe", "goty" };
    /// <summary>Compare deux titres mot par mot (sans ponctuation, sans « Edition »…) : 45 à 49 si c'est très probablement le même jeu, -1 sinon.</summary>
    static int WordMatch(string a, string b)
    {
        static List<string> Tok(string x) => System.Text.RegularExpressions.Regex.Matches((x ?? "").ToLowerInvariant().Replace("™", " ").Replace("®", " "), @"[\p{L}\p{N}]+").Select(m => m.Value).Where(w => !StopWords.Contains(w)).ToList();
        var ta = Tok(a); var tb = Tok(b);
        if (ta.Count == 0 || tb.Count == 0) return -1;
        var na = ta.Where(w => w.All(char.IsDigit)).ToHashSet(); var nb = tb.Where(w => w.All(char.IsDigit)).ToHashSet();
        if (!na.SetEquals(nb)) return -1;                 // « 2 » ou « 3 » différent : autre jeu
        int common = ta.Intersect(tb).Count(); int min = Math.Min(ta.Distinct().Count(), tb.Distinct().Count());
        if (min < 2 && !(ta.Count == tb.Count && common == ta.Count)) return -1;
        double ov = (double)common / Math.Max(1, min);
        return ov >= 0.8 ? 45 + (int)(ov * 4) : -1;
    }

    /// <summary>Jeux de ma liste RPCS3 : nom normalisé -> (chemin, numéro de série). Sert à retrouver les trophées par le jeu lui-même plutôt que par son nom.</summary>
    public static Dictionary<string, (string Path, string Serial)> GamePaths { get; } = new();

    /// <summary>Noms des dossiers de trophées (NPWR…) déclarés par le jeu : dossier TROPDIR du jeu installé ou du disque.</summary>
    IEnumerable<string> GameTrophyIds(string gamePath, string serial)
    {
        var roots = new List<string>();
        try
        {
            if (!string.IsNullOrEmpty(gamePath))
            {
                var d = File.Exists(gamePath) ? Path.GetDirectoryName(gamePath) : gamePath;
                for (int i = 0; i < 5 && !string.IsNullOrEmpty(d); i++, d = Path.GetDirectoryName(d))
                {
                    // on s'arrête au PREMIER dossier de trophées trouvé en remontant : le dossier du jeu lui-même, jamais celui d'un autre jeu rangé plus haut
                    var t1 = Path.Combine(d, "TROPDIR"); var t2 = Path.Combine(d, "PS3_GAME", "TROPDIR");
                    if (Directory.Exists(t1)) { roots.Add(t1); break; }
                    if (Directory.Exists(t2)) { roots.Add(t2); break; }
                }
            }
            var root = Root();
            if (root != null && !string.IsNullOrEmpty(serial))
            {
                roots.Add(Path.Combine(root, "dev_hdd0", "game", serial, "TROPDIR"));
                roots.Add(Path.Combine(root, "dev_hdd0", "disc", serial, "PS3_GAME", "TROPDIR"));
            }
        }
        catch { }
        foreach (var r in roots.Distinct())
        {
            string[] subs; try { subs = Directory.Exists(r) ? Directory.GetDirectories(r) : Array.Empty<string>(); } catch { continue; }
            foreach (var sub in subs) yield return Path.GetFileName(sub);
        }
    }

    public static string NameKey(string s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^\p{L}\p{N}]+", "");

    /// <summary>Tous les jeux dont RPCS3 a des trophées : (identifiant du dossier, titre, obtenus, total).</summary>
    public List<(string Id, string Title, int Earned, int Total)> TrophySets()
    {
        var res = new List<(string, string, int, int)>();
        foreach (var dir in TrophyDirs())
        {
            try
            {
                var doc = LoadXmlTolerant(Path.Combine(dir, "TROPCONF.SFM"));
                var title = doc.Descendants("title-name").FirstOrDefault()?.Value?.Trim() ?? Path.GetFileName(dir);
                var n = doc.Descendants("trophy").Count();
                int got = ReadEarned(Path.Combine(dir, "TROPUSR.DAT")).Count;
                res.Add((Path.GetFileName(dir), title, got, n));
            }
            catch { }
        }
        return res;
    }

    /// <summary>Lit un fichier XML de RPCS3 même s'il contient des caractères interdits ou un encodage inhabituel.</summary>
    static XDocument LoadXmlTolerant(string path)
    {
        try { return XDocument.Load(path); }
        catch
        {
            var txt = File.ReadAllText(path);
            var clean = new System.Text.StringBuilder(txt.Length);
            foreach (var ch in txt) if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= ' ' && ch != '\uFFFE' && ch != '\uFFFF')) clean.Append(ch);
            var t = clean.ToString(); int i = t.IndexOf('<'); if (i > 0) t = t.Substring(i);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"^<\?xml[^>]*\?>", "");
            return XDocument.Parse(t);
        }
    }

    public string LastMatch = "", LastDir = "";
    public List<AchItem> Trophies(string gameName)
    {
        static string K(string s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), @"[^\p{L}\p{N}]+", "");
        var want = K(gameName);
        var idHit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cfg.Ps3TrophyLinks != null && cfg.Ps3TrophyLinks.TryGetValue(want, out var lnk0) && lnk0 == "none") throw new Exception("aucun trophée pour ce jeu (choix manuel)");
        if (GamePaths.TryGetValue(want, out var gp)) foreach (var id in GameTrophyIds(gp.Path, gp.Serial)) idHit.Add(id);
        string forcedDir = null;
        if (cfg.Ps3TrophyLinks != null && cfg.Ps3TrophyLinks.TryGetValue(want, out var lp) && (lp.Contains('\\') || lp.Contains('/') || lp.Contains(':')) && File.Exists(Path.Combine(lp, "TROPCONF.SFM"))) forcedDir = lp;          // chemin exact donné dans les métadonnées
        if (forcedDir == null && cfg.Ps3TrophyLinks != null && cfg.Ps3TrophyLinks.TryGetValue(want, out var linked))      // choix fait à la main par l'utilisateur
        {
            // sauf si ce dossier de trophées est celui d'un AUTRE jeu de la liste (ancien lien erroné) : on le supprime
            bool other = false;
            try
            {
                var lt = K(LoadXmlTolerant(Path.Combine(TrophyDirs().FirstOrDefault(d0 => string.Equals(Path.GetFileName(d0), linked, StringComparison.OrdinalIgnoreCase)) ?? "", "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value);
                other = lt.Length > 0 && lt != want && GamePaths.Keys.Any(k0 => k0 == lt || (lt.Length >= 6 && k0.Length >= 6 && (k0.Contains(lt) || lt.Contains(k0)) && k0 != want));
            }
            catch { }
            if (other) { try { cfg.Ps3TrophyLinks.Remove(want); cfg.Save(); log?.Invoke($"Trophées RPCS3 « {gameName} » : ancien lien manuel vers {linked} supprimé (ce dossier appartient à un autre jeu)"); } catch { } }
            else idHit.Add(linked);
        }
        log?.Invoke($"Trophées RPCS3 « {gameName} » : chemin {(GamePaths.TryGetValue(want, out var gpp) ? gpp.Path : "?")} · série {(GamePaths.TryGetValue(want, out var gps) ? gps.Serial : "?")} · dossiers de trophées du jeu : " + string.Join(", ", idHit));
        // 1 dossier = 1 jeu : un dossier choisi à la main pour un autre jeu n'est jamais attribué à celui-ci
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cfg.Ps3TrophyLinks != null)
            foreach (var kv in cfg.Ps3TrophyLinks)
                if (kv.Key != want && !string.IsNullOrWhiteSpace(kv.Value) && kv.Value != "none") taken.Add(Path.GetFileName(kv.Value.TrimEnd('\\', '/')));
        string bestDir = null; int bestScore = -1; var seenTitles = new List<string>();
        foreach (var dir in forcedDir != null ? new[] { forcedDir } : TrophyDirs().ToArray())
        {
            try
            {
                if (forcedDir == null && taken.Contains(Path.GetFileName(dir))) continue;
                var t = K(LoadXmlTolerant(Path.Combine(dir, "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value);
                int sc = forcedDir != null ? 300 : idHit.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase) ? 200 : -1;     // même identifiant de trophées (NPWR…) que le jeu : sûr à 100 %
                if (sc < 0) sc = t == want ? 100 : (t.Length >= 6 && want.Length >= 6 && (t.Contains(want) || want.Contains(t))) ? 50 : -1;
                if (sc < 0) sc = WordMatch(gameName, LoadXmlTolerant(Path.Combine(dir, "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value);   // mêmes mots-clés (édition, ponctuation, ™ différents)
                seenTitles.Add(LoadXmlTolerant(Path.Combine(dir, "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value?.Trim());
                log?.Invoke($"Trophées RPCS3 « {gameName} » : dossier {Path.GetFileName(dir)} « {seenTitles[seenTitles.Count - 1]} » → score {sc}" + (idHit.Contains(Path.GetFileName(dir)) ? " (identifiant du jeu)" : ""));
                if (sc > bestScore) { bestScore = sc; bestDir = dir; }
            }
            catch { }
        }
        if (bestDir != null && bestScore > 0 && bestScore < 200)          // chaque dossier va au jeu qui lui ressemble le plus : on refuse s'il correspond mieux à un AUTRE jeu de la liste
        {
            try
            {
                var bt = K(LoadXmlTolerant(Path.Combine(bestDir, "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value);
                foreach (var k0 in GamePaths.Keys)
                {
                    if (k0 == want || k0.Length == 0) continue;
                    int s0 = k0 == bt ? 100 : (bt.Length >= 6 && k0.Length >= 6 && (bt.Contains(k0) || k0.Contains(bt))) ? 50 : -1;
                    if (s0 > bestScore) { log?.Invoke($"Trophées RPCS3 « {gameName} » : le dossier {Path.GetFileName(bestDir)} appartient plutôt à « {k0} »"); bestDir = null; break; }
                }
            }
            catch { }
        }
        if (bestDir == null || bestScore < 40) throw new Exception("jeu introuvable dans les trophées de RPCS3 (lancez-le une fois dans RPCS3)" + (seenTitles.Count > 0 ? " · trophées présents pour : " + string.Join(" / ", seenTitles.Where(x => !string.IsNullOrEmpty(x)).Take(6)) : ""));
        LastDir = bestDir;
        try { LastMatch = $"« {gameName} » → dossier {Path.GetFileName(bestDir)} « {LoadXmlTolerant(Path.Combine(bestDir, "TROPCONF.SFM")).Descendants("title-name").FirstOrDefault()?.Value?.Trim()} » (score {bestScore})"; } catch { LastMatch = ""; }
        var french = Path.Combine(bestDir, "TROP_02.SFM");
        bool fr = File.Exists(french);
        XDocument doc;
        try { doc = LoadXmlTolerant(fr ? french : Path.Combine(bestDir, "TROPCONF.SFM")); }
        catch (Exception ex1) { log?.Invoke($"Trophées RPCS3 : {Path.GetFileName(french)} illisible ({ex1.Message}) — texte anglais utilisé"); fr = false; doc = LoadXmlTolerant(Path.Combine(bestDir, "TROPCONF.SFM")); }
        Dictionary<int, double> earned;
        try { earned = ReadEarned(Path.Combine(bestDir, "TROPUSR.DAT")); }
        catch (Exception ex2) { log?.Invoke($"Trophées RPCS3 : TROPUSR.DAT illisible ({ex2.Message}) — trophées obtenus non lus"); earned = new(); }
        var res = new List<AchItem>();
        foreach (var tr in doc.Descendants("trophy"))
        {
            if (!int.TryParse((string)tr.Attribute("id"), out var id)) continue;
            var kind = (string)tr.Attribute("ttype") ?? "";
            var icon = Path.Combine(bestDir, $"TROP{id:000}.PNG");
            res.Add(new AchItem
            {
                Title = tr.Element("name")?.Value?.Trim() ?? ("Trophée " + id),
                Desc = tr.Element("detail")?.Value?.Trim() ?? "",
                Earned = earned.ContainsKey(id), Date = earned.TryGetValue(id, out var d) ? d : 0,
                Icon = File.Exists(icon) ? new Uri(icon).AbsoluteUri : null, Lang = fr ? "fr" : null,
            });
        }
        return res;
    }

    public string Test()
    {
        if (!Configured) return "Indiquez le dossier de RPCS3.";
        try
        {
            var g = Games();
            var lines = string.Join("\n", g.OrderBy(x => x.Name).Take(25).Select(x => $"   • {x.Name} : {x.Earned} / {x.Total}"));
            return $"✔ {g.Count} jeu(x) PS3 avec trophées, {g.Sum(x => x.Earned)} / {g.Sum(x => x.Total)} trophées obtenus.\nDossier lu : {Path.Combine(Root() ?? "?", "dev_hdd0", "home")}\n{lines}";
        }
        catch (Exception ex) { return "✖ " + ex.Message; }
    }
}
