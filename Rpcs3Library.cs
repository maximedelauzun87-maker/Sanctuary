using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Un jeu PS3 installé dans RPCS3, relié (si possible) à sa fiche IGDB.</summary>
public class Rpcs3Entry
{
    [JsonPropertyName("serial")] public string Serial { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("game")] public Game Game { get; set; }          // fiche IGDB trouvée par le titre
    [JsonPropertyName("searched")] public bool Searched { get; set; }
}

public class Rpcs3Cache
{
    [JsonPropertyName("entries")] public List<Rpcs3Entry> Entries { get; set; } = new();
    [JsonPropertyName("updated")] public double Updated { get; set; }

    static string FilePath => System.IO.Path.Combine(Paths.Data, "rpcs3_games.json");
    public static Rpcs3Cache Load() { var c = Json.Read<Rpcs3Cache>(FilePath) ?? new Rpcs3Cache(); c.Entries ??= new(); return c; }
    public void Save() => Json.Write(FilePath, this);
}

/// <summary>Lecture de la liste des jeux de RPCS3 (config/games.yml + dossiers dev_hdd0/game) et de leurs titres (PARAM.SFO).</summary>
public static class Rpcs3Library
{
    public static string RootOf(string configured)
    {
        var p = (configured ?? "").Trim().Trim('"');
        if (p.Length == 0) return "";
        if (File.Exists(p)) p = System.IO.Path.GetDirectoryName(p);
        p = p.TrimEnd('\\', '/');
        if (System.IO.Path.GetFileName(p).Equals("dev_hdd0", StringComparison.OrdinalIgnoreCase)) p = System.IO.Path.GetDirectoryName(p);
        return p;
    }

    /// <summary>
    /// Dossier qui contient « dev_hdd0 » et « config » : à côté de rpcs3.exe (RPCS3 portable), sinon %APPDATA%\rpcs3 (installation classique),
    /// sinon l'emplacement indiqué par le fichier VFS.yml de RPCS3. C'est là que RPCS3 enregistre les trophées.
    /// </summary>
    public static string DataRoot(string configured)
    {
        var root = RootOf(configured);
        bool Has(string d) { try { return !string.IsNullOrEmpty(d) && Directory.Exists(System.IO.Path.Combine(d, "dev_hdd0")); } catch { return false; } }
        if (Has(root)) return root;
        var dirs = new List<string>
        {
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rpcs3"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rpcs3"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "rpcs3"),
        };
        foreach (var d in dirs) if (Has(d)) return d;
        // VFS.yml : « /dev_hdd0/: D:\Jeux\RPCS3\dev_hdd0/ »
        foreach (var d in new[] { root }.Concat(dirs))
        {
            try
            {
                var vfs = System.IO.Path.Combine(d ?? "", "config", "vfs.yml");
                if (!File.Exists(vfs)) continue;
                foreach (var line in File.ReadAllLines(vfs))
                {
                    var t = line.Trim();
                    if (!t.StartsWith("/dev_hdd0/:", StringComparison.OrdinalIgnoreCase)) continue;
                    var v = t.Substring(t.IndexOf(':') + 1).Trim().Trim('"', '\'').Replace("$(EmulatorDir)", d.TrimEnd('\\', '/') + "\\").Replace('/', '\\').TrimEnd('\\');
                    if (v.Length == 0) continue;
                    var parent = System.IO.Path.GetDirectoryName(v);
                    if (System.IO.Path.GetFileName(v).Equals("dev_hdd0", StringComparison.OrdinalIgnoreCase) && Has(parent)) return parent;
                }
            }
            catch { }
        }
        return root;
    }

    public static string ExePath(string configured)
    {
        var root = RootOf(configured);
        var exe = System.IO.Path.Combine(root, "rpcs3.exe");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>TITLE de PARAM.SFO (format PSF : table de clés/valeurs, petit-boutiste).</summary>
    static string SfoTitle(string sfo)
    {
        try
        {
            var b = File.ReadAllBytes(sfo);
            if (b.Length < 20 || b[1] != 'P' || b[2] != 'S' || b[3] != 'F') return null;
            uint keyOff = BitConverter.ToUInt32(b, 8), dataOff = BitConverter.ToUInt32(b, 12), count = BitConverter.ToUInt32(b, 16);
            for (int i = 0; i < count && 20 + (i + 1) * 16 <= b.Length; i++)
            {
                int e = 20 + i * 16;
                ushort kOff = BitConverter.ToUInt16(b, e);
                uint len = BitConverter.ToUInt32(b, e + 4), dOff = BitConverter.ToUInt32(b, e + 12);
                int ks = (int)keyOff + kOff, ke = ks;
                while (ke < b.Length && b[ke] != 0) ke++;
                if (Encoding.ASCII.GetString(b, ks, ke - ks) != "TITLE") continue;
                int ds = (int)(dataOff + dOff), n = 0;
                while (n < len && ds + n < b.Length && b[ds + n] != 0) n++;
                return Encoding.UTF8.GetString(b, ds, n).Replace("\n", " ").Trim();
            }
        }
        catch { }
        return null;
    }

    static string TitleOf(string dir)
    {
        foreach (var rel in new[] { "PARAM.SFO", @"PS3_GAME\PARAM.SFO", @"USRDIR\..\PARAM.SFO" })
        {
            var f = System.IO.Path.Combine(dir, rel);
            if (File.Exists(f)) { var t = SfoTitle(f); if (!string.IsNullOrEmpty(t)) return t; }
        }
        return null;
    }

    public static List<Rpcs3Entry> Scan(string configured)
    {
        var root = DataRoot(configured);
        if (!Directory.Exists(root)) throw new Exception($"dossier RPCS3 introuvable : {root}");
        var list = new List<Rpcs3Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var yml = System.IO.Path.Combine(root, "config", "games.yml");
        if (File.Exists(yml))
            foreach (var line in File.ReadAllLines(yml))
            {
                var m = Regex.Match(line, @"^\s*""?([A-Z0-9]{9})""?\s*:\s*""?(.+?)""?\s*$");
                if (!m.Success) continue;
                var path = m.Groups[2].Value.Replace("$(EmulatorDir)", root + "\\").Replace('/', '\\');
                if (!Directory.Exists(path) && !File.Exists(path)) continue;
                var dir = Directory.Exists(path) ? path : System.IO.Path.GetDirectoryName(path);
                var title = TitleOf(dir) ?? System.IO.Path.GetFileName(dir.TrimEnd('\\'));
                if (seen.Add(m.Groups[1].Value)) list.Add(new Rpcs3Entry { Serial = m.Groups[1].Value, Title = title, Path = path });
            }

        // jeux installés (PSN / HDD) non listés dans games.yml
        var hdd = System.IO.Path.Combine(root, "dev_hdd0", "game");
        if (Directory.Exists(hdd))
            foreach (var d in Directory.GetDirectories(hdd))
            {
                var serial = System.IO.Path.GetFileName(d);
                if (!Regex.IsMatch(serial, "^[A-Z]{4}[0-9]{5}$") || seen.Contains(serial)) continue;
                if (!File.Exists(System.IO.Path.Combine(d, "USRDIR", "EBOOT.BIN"))) continue;      // mise à jour / DLC / données : rien à lancer (RPCS3 : « Nothing to boot »)
                var title = TitleOf(d);
                if (title == null) continue;
                seen.Add(serial);
                list.Add(new Rpcs3Entry { Serial = serial, Title = title, Path = d });
            }

        if (list.Count == 0) throw new Exception("aucun jeu trouvé (config\\games.yml vide ou introuvable) — lancez RPCS3 et ajoutez vos jeux");
        return list.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---------- jeux en ISO (ex. F:\PS3 ISO) ----------
    public static string IsoFolder(string configured)
    {
        var p = (configured ?? "").Trim().Trim('"');
        if (p.Length == 0 || !Directory.Exists(p))
            foreach (var d in new[] { @"F:\Emulation\PS3", @"F:\PS3 ISO" })          // dossiers habituels si rien n'est indiqué
                if (Directory.Exists(d)) { p = d; break; }
        return Directory.Exists(p) ? p : "";
    }

    static string SfoValue(byte[] b, string key)
    {
        try
        {
            if (b.Length < 20 || b[1] != 'P' || b[2] != 'S' || b[3] != 'F') return null;
            uint keyOff = BitConverter.ToUInt32(b, 8), dataOff = BitConverter.ToUInt32(b, 12), count = BitConverter.ToUInt32(b, 16);
            for (int i = 0; i < count && 20 + (i + 1) * 16 <= b.Length; i++)
            {
                int e = 20 + i * 16;
                ushort kOff = BitConverter.ToUInt16(b, e);
                uint len = BitConverter.ToUInt32(b, e + 4), dOff = BitConverter.ToUInt32(b, e + 12);
                int ks = (int)keyOff + kOff, ke = ks;
                while (ke < b.Length && b[ke] != 0) ke++;
                if (Encoding.ASCII.GetString(b, ks, ke - ks) != key) continue;
                int ds = (int)(dataOff + dOff), n = 0;
                while (n < len && ds + n < b.Length && b[ds + n] != 0) n++;
                return Encoding.UTF8.GetString(b, ds, n).Replace("\n", " ").Trim();
            }
        }
        catch { }
        return null;
    }

    /// <summary>Lit PS3_GAME/PARAM.SFO dans une image ISO 9660 (secteurs de 2048 octets).</summary>
    static byte[] IsoReadSfo(string iso)
    {
        try
        {
            using var fs = new FileStream(iso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var pvd = new byte[2048];
            fs.Seek(16 * 2048L, SeekOrigin.Begin);
            if (fs.Read(pvd, 0, 2048) < 2048 || pvd[0] != 1) return null;
            uint ext = BitConverter.ToUInt32(pvd, 156 + 2), size = BitConverter.ToUInt32(pvd, 156 + 10);
            foreach (var part in new[] { "PS3_GAME", "PARAM.SFO" })
            {
                if (size == 0 || size > 4_000_000) return null;
                var dir = new byte[size];
                fs.Seek(ext * 2048L, SeekOrigin.Begin);
                int got = 0; while (got < dir.Length) { int r = fs.Read(dir, got, dir.Length - got); if (r <= 0) break; got += r; }
                bool found = false; int pos = 0;
                while (pos < dir.Length)
                {
                    int len = dir[pos];
                    if (len == 0) { pos = (pos / 2048 + 1) * 2048; continue; }
                    int nl = dir[pos + 32];
                    var name = Encoding.ASCII.GetString(dir, pos + 33, nl);
                    int semi = name.IndexOf(';'); if (semi >= 0) name = name.Substring(0, semi);
                    if (name.Equals(part, StringComparison.OrdinalIgnoreCase))
                    {
                        ext = BitConverter.ToUInt32(dir, pos + 2); size = BitConverter.ToUInt32(dir, pos + 10); found = true; break;
                    }
                    pos += len;
                }
                if (!found) return null;
            }
            if (size == 0 || size > 1_000_000) return null;
            var sfo = new byte[size];
            fs.Seek(ext * 2048L, SeekOrigin.Begin);
            int g2 = 0; while (g2 < sfo.Length) { int r = fs.Read(sfo, g2, sfo.Length - g2); if (r <= 0) break; g2 += r; }
            return sfo;
        }
        catch { return null; }
    }

    public static List<Rpcs3Entry> ScanIsos(string folder)
    {
        var list = new List<Rpcs3Entry>();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder, "*.iso", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 3 }).ToList(); }
        catch { return list; }
        // jeux « dossier » (PS3_GAME\PARAM.SFO, format JB) rangés dans le même dossier : détectés aussi, sans descendre dans un jeu déjà trouvé
        void WalkDirs(string dir, int depth)
        {
            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(dir).ToList(); } catch { return; }
            foreach (var d in subs)
            {
                var sfoPath = System.IO.Path.Combine(d, "PS3_GAME", "PARAM.SFO");
                if (File.Exists(sfoPath))
                {
                    try
                    {
                        var b = File.ReadAllBytes(sfoPath);
                        var t = SfoValue(b, "TITLE"); var sid = SfoValue(b, "TITLE_ID");
                        if (string.IsNullOrWhiteSpace(t)) t = System.IO.Path.GetFileName(d).Replace('_', ' ').Trim();
                        list.Add(new Rpcs3Entry { Serial = string.IsNullOrWhiteSpace(sid) ? "DIR_" + System.IO.Path.GetFileName(d) : sid, Title = t, Path = d });
                    }
                    catch { }
                }
                else if (depth < 3) WalkDirs(d, depth + 1);
            }
        }
        WalkDirs(folder, 1);
        foreach (var f in files)
        {
            string title = null, serial = null;
            var sfo = IsoReadSfo(f);
            if (sfo != null) { title = SfoValue(sfo, "TITLE"); serial = SfoValue(sfo, "TITLE_ID"); }
            if (string.IsNullOrWhiteSpace(title))
                title = Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(f), @"\s*[\(\[].*?[\)\]]", "").Replace('_', ' ').Trim();
            if (string.IsNullOrWhiteSpace(serial)) serial = "ISO_" + System.IO.Path.GetFileNameWithoutExtension(f);
            list.Add(new Rpcs3Entry { Serial = serial, Title = title, Path = f });
        }
        return list;
    }

    /// <summary>Cherche rpcs3.exe aux emplacements habituels (et près du dossier des ISO) ; renvoie son dossier ou null.</summary>
    public static string FindExeFolder(string isoFolder)
    {
        var c = new List<string>();
        var iso = (isoFolder ?? "").TrimEnd('\\', '/');
        if (iso.Length > 0)
        {
            var par = System.IO.Path.GetDirectoryName(iso);
            c.Add(System.IO.Path.Combine(iso, "RPCS3")); c.Add(iso);
            if (!string.IsNullOrEmpty(par)) { c.Add(par); c.Add(System.IO.Path.Combine(par, "RPCS3")); }
        }
        foreach (var d in DriveInfo.GetDrives().Where(x => x.IsReady).Select(x => x.Name))
            foreach (var sub in new[] { "RPCS3", @"Emulateurs\RPCS3", @"Emulators\RPCS3", @"Emulation\RPCS3", @"Games\RPCS3", @"Jeux\RPCS3", @"Outils\RPCS3", @"Tools\RPCS3" })
                c.Add(System.IO.Path.Combine(d, sub));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var sub in new[] { "RPCS3", @"Downloads\RPCS3", @"Desktop\RPCS3", @"Documents\RPCS3" }) c.Add(System.IO.Path.Combine(home, sub));
        c.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RPCS3"));
        foreach (var f in c) { try { if (File.Exists(System.IO.Path.Combine(f, "rpcs3.exe"))) return f; } catch { } }
        return null;
    }
}
