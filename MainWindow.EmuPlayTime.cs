using System.IO;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Temps de jeu compté par l'émulateur lui-même (PCSX2 : fichier « playtime.dat », une ligne par jeu : numéro de série, secondes jouées, dernière partie).</summary>
public partial class MainWindow
{
    readonly Dictionary<string, string> ps2SerialCache = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, double> ps2PlayCache = new(StringComparer.OrdinalIgnoreCase);
    string ps2PlayFile; DateTime ps2PlayStamp;

    /// <summary>Cherche playtime.dat de PCSX2 : dossier d'installation de Sanctuary, Documents\PCSX2, puis dossier de l'exe.</summary>
    string FindPcsx2PlayFile()
    {
        var dirs = new List<string>();
        try { dirs.Add(EmuDir("ps2")); } catch { }
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCSX2"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCSX2"));
        foreach (var d in dirs)
        {
            try
            {
                if (!Directory.Exists(d)) continue;
                var f = Directory.EnumerateFiles(d, "playtime.dat", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                    .OrderByDescending(x => new FileInfo(x).LastWriteTimeUtc).FirstOrDefault();
                if (f != null) return f;
            }
            catch { }
        }
        return null;
    }

    Dictionary<string, double> Pcsx2Playtimes()
    {
        try
        {
            var f = ps2PlayFile != null && File.Exists(ps2PlayFile) ? ps2PlayFile : FindPcsx2PlayFile();
            if (f == null) return ps2PlayCache;
            var st = File.GetLastWriteTimeUtc(f);
            if (f == ps2PlayFile && st == ps2PlayStamp) return ps2PlayCache;
            var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
                for (string line; (line = sr.ReadLine()) != null;)
                {
                    var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 2 && double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec)) d[p[0].Trim()] = sec;
                }
            ps2PlayFile = f; ps2PlayStamp = st; ps2PlayCache = d;
        }
        catch { }
        return ps2PlayCache;
    }

    Dictionary<string, string> ps2PathSerial = new(StringComparer.OrdinalIgnoreCase);
    string ps2ListFile; DateTime ps2ListStamp;

    /// <summary>Liste « fichier → numéro de série » tenue par PCSX2 lui-même (cache\gamelist.cache) : marche aussi pour les CHD, CSO…</summary>
    Dictionary<string, string> Pcsx2GameList()
    {
        try
        {
            var cands = new List<string>();
            var pf = ps2PlayFile ?? FindPcsx2PlayFile();
            if (pf != null) cands.Add(Path.Combine(Path.GetDirectoryName(pf), "cache", "gamelist.cache"));
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "cache", "gamelist.cache"));
            try { cands.Add(Path.Combine(EmuDir("ps2"), "cache", "gamelist.cache")); } catch { }
            var f = cands.FirstOrDefault(File.Exists); if (f == null) return ps2PathSerial;
            var st = File.GetLastWriteTimeUtc(f);
            if (f == ps2ListFile && st == ps2ListStamp) return ps2PathSerial;
            string txt; using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var b = new byte[fs.Length]; fs.Read(b, 0, b.Length); txt = System.Text.Encoding.Latin1.GetString(b); }
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(txt, @"([A-Za-z]:\\[\x20-\x7e]*?\.(?:chd|iso|cso|gz|bin|cue|mdf|zso|cdi))[^\x20-\x7e]{0,8}?(?:[\x00-\x1f\x80-\xff\x20-\x2f]{0,6})([A-Z]{4}-\d{5})"))
                d[m.Groups[1].Value] = m.Groups[2].Value;
            ps2ListFile = f; ps2ListStamp = st; ps2PathSerial = d;
        }
        catch { }
        return ps2PathSerial;
    }

    /// <summary>Numéro de série d'un ISO PS2 (SYSTEM.CNF : BOOT2 = cdrom0:\SLES_523.76;1 → SLES-52376), ou null (CHD, CSO… non lus).</summary>
    string Ps2Serial(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (ps2SerialCache) if (ps2SerialCache.TryGetValue(path, out var c) && c != null) return c;
        string serial = Pcsx2GameList().TryGetValue(path, out var fromList) ? fromList : null;          // d'abord la liste de PCSX2 (tous formats)
        try
        {
            if (serial == null && path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var pvd = new byte[2048]; fs.Seek(16L * 2048, SeekOrigin.Begin); if (fs.Read(pvd, 0, 2048) == 2048 && pvd[1] == 'C' && pvd[2] == 'D' && pvd[3] == '0' && pvd[4] == '0' && pvd[5] == '1')
                {
                    uint rootLba = BitConverter.ToUInt32(pvd, 156 + 2), rootLen = BitConverter.ToUInt32(pvd, 156 + 10);
                    var dir = new byte[Math.Min(rootLen, 65536)]; fs.Seek((long)rootLba * 2048, SeekOrigin.Begin); fs.Read(dir, 0, dir.Length);
                    int off = 0;
                    while (off < dir.Length)
                    {
                        int len = dir[off]; if (len == 0) { off = (off / 2048 + 1) * 2048; continue; }
                        int nl = dir[off + 32]; var name = System.Text.Encoding.ASCII.GetString(dir, off + 33, nl);
                        if (name.StartsWith("SYSTEM.CNF", StringComparison.OrdinalIgnoreCase))
                        {
                            uint lba = BitConverter.ToUInt32(dir, off + 2), sz = BitConverter.ToUInt32(dir, off + 10);
                            var buf = new byte[Math.Min(sz, 4096)]; fs.Seek((long)lba * 2048, SeekOrigin.Begin); fs.Read(buf, 0, buf.Length);
                            var m = Regex.Match(System.Text.Encoding.ASCII.GetString(buf), @"BOOT2\s*=\s*cdrom0:\\?([A-Z]{4})_(\d{3})\.(\d{2})", RegexOptions.IgnoreCase);
                            if (m.Success) serial = (m.Groups[1].Value + "-" + m.Groups[2].Value + m.Groups[3].Value).ToUpperInvariant();
                            break;
                        }
                        off += len;
                    }
                }
            }
        }
        catch { }
        if (serial != null) lock (ps2SerialCache) ps2SerialCache[path] = serial;          // pas de mémorisation d'un échec : la liste de PCSX2 peut arriver plus tard
        return serial;
    }

    /// <summary>Minutes jouées sur un jeu PS2 d'après PCSX2 (0 si inconnu).</summary>
    double EmuMinutes(Game g)
    {
        try
        {
            var ee = EmuEntryOf(g);
            if (ee == null || ee.Console != "ps2") return 0;
            var ser = Ps2Serial(ee.Path); if (ser == null) return 0;
            return Pcsx2Playtimes().TryGetValue(ser, out var sec) ? sec / 60.0 : 0;
        }
        catch { return 0; }
    }
}
