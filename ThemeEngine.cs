using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace RAWGame;

/// <summary>Lecture des thèmes EmulationStation / Batocera (fichiers theme.xml) : includes, variables, vues, puis dessin des éléments fixes
/// (image, texte, rectangle) sur un Canvas. Non repris : carrousels, listes, vidéos, ninepatch, sons, métadonnées de jeu (Sanctuary affiche les siennes).</summary>
public static class ThemeEngine
{
    public class El
    {
        public string Type, Name, BaseDir; public bool Extra; public Dictionary<string, string> P = new(StringComparer.OrdinalIgnoreCase); public int Order;
        public string Get(string k) => P.TryGetValue(k, out var v) ? v : null;
    }

    static readonly Dictionary<string, string[]> Folders = new()
    {
        ["snes"] = new[] { "snes", "sfc", "supernintendo" }, ["n64"] = new[] { "n64" }, ["gc"] = new[] { "gc", "gamecube" }, ["wii"] = new[] { "wii" },
        ["ps1"] = new[] { "psx", "ps1", "playstation" }, ["ps2"] = new[] { "ps2" }, ["ps3"] = new[] { "ps3" },
        ["sms"] = new[] { "mastersystem", "sms" }, ["md"] = new[] { "megadrive", "genesis" }, ["saturn"] = new[] { "saturn" }, ["dc"] = new[] { "dreamcast" },
    };
    static readonly string[] GameViews = { "detailed", "basic", "video", "grid" };
    static readonly Dictionary<string, List<El>> cache = new();

    public static void Forget(string theme) { lock (cache) foreach (var k in cache.Keys.Where(k => k.StartsWith(theme + "|")).ToList()) cache.Remove(k); }

    static string SystemFolder(string theme, string key)
    {
        if (!Folders.TryGetValue(key, out var names)) return null;
        var root = Path.Combine(ThemeStore.Dir, theme);
        foreach (var n in names) { var d = Path.Combine(root, n); if (Directory.Exists(d)) return d; }
        return null;
    }

    // ----- chargement XML avec includes
    sealed class Ctx { public Dictionary<string, string> Vars = new(StringComparer.OrdinalIgnoreCase); public List<(XElement View, string Dir)> Views = new(); public int Files; }

    static void LoadFile(string file, Ctx cx, int depth)
    {
        if (depth > 12 || cx.Files > 200 || !File.Exists(file)) return;
        cx.Files++;
        XDocument doc;
        try { doc = XDocument.Load(file); } catch { return; }
        var dir = Path.GetDirectoryName(file);
        if (doc.Root == null) return;
        foreach (var child in doc.Root.Elements().ToList())
        {
            var ln = child.Name.LocalName;
            if (ln == "include")
            {
                var rel = Sub((child.Value ?? "").Trim(), cx.Vars);
                if (rel.Length > 0) { var inc = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar))); LoadFile(inc, cx, depth + 1); }
            }
            else if (ln == "variables") { foreach (var v in child.Elements()) cx.Vars[v.Name.LocalName] = (v.Value ?? "").Trim(); }
            else if (ln == "view") cx.Views.Add((child, dir));
        }
    }

    static string Sub(string s, Dictionary<string, string> vars)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains("${")) return s;
        return Regex.Replace(s, @"\$\{([^}]+)\}", m => vars.TryGetValue(m.Groups[1].Value.Trim(), out var v) ? v : m.Value);
    }

    /// <summary>Éléments du thème pour la liste de jeux d'une console (vue « detailed », sinon « basic »…), triés par zIndex.</summary>
    public static List<El> View(string theme, string key)
    {
        var ck = theme + "|" + key;
        lock (cache) if (cache.TryGetValue(ck, out var hit)) return hit;
        var res = new List<El>();
        try
        {
            var sysDir = SystemFolder(theme, key);
            var root = Path.Combine(ThemeStore.Dir, theme);
            var cx = new Ctx();
            var sysName = sysDir == null ? key : Path.GetFileName(sysDir);
            cx.Vars["system.theme"] = sysName; cx.Vars["system.name"] = sysName; cx.Vars["system.fullName"] = sysName;
            var sysFile = sysDir == null ? null : Path.Combine(sysDir, "theme.xml");
            if (sysFile != null && File.Exists(sysFile)) LoadFile(sysFile, cx, 0);
            else LoadFile(Path.Combine(root, "theme.xml"), cx, 0);
            if (cx.Views.Count == 0 && sysFile != null) LoadFile(Path.Combine(root, "theme.xml"), cx, 0);

            string viewName = GameViews.FirstOrDefault(v => cx.Views.Any(x => ViewNames(x.View).Contains(v)));
            if (viewName != null)
            {
                var map = new Dictionary<string, El>(StringComparer.OrdinalIgnoreCase); int order = 0;
                foreach (var (view, dir) in cx.Views.Where(x => ViewNames(x.View).Contains(viewName)))
                    foreach (var e in view.Elements())
                    {
                        var type = e.Name.LocalName;
                        if (type is not ("image" or "text" or "rectangle")) continue;
                        if (e.Attribute("ifSubset") != null || e.Attribute("tinyScreen") != null || e.Attribute("lang") != null || e.Attribute("region") != null || e.Attribute("ifArch") != null || e.Attribute("ifHelpPrompts") != null) continue;
                        var name = (string)e.Attribute("name") ?? "";
                        if (name.StartsWith("md_", StringComparison.OrdinalIgnoreCase)) continue;          // métadonnées du jeu : Sanctuary affiche les siennes
                        var id = type + ":" + (name.Length > 0 ? name : "#" + order);
                        if (!map.TryGetValue(id, out var el)) { map[id] = el = new El { Type = type, Name = name, Order = order++ }; }
                        el.BaseDir = dir; el.Extra = ((string)e.Attribute("extra") ?? "").Equals("true", StringComparison.OrdinalIgnoreCase) || el.Extra;
                        foreach (var p in e.Elements()) el.P[p.Name.LocalName] = Sub((p.Value ?? "").Trim(), cx.Vars);
                    }
                res = map.Values.Where(e => !string.Equals(e.Get("visible"), "false", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => ZOf(e)).ThenBy(e => e.Order).ToList();
            }
        }
        catch { res = new List<El>(); }
        lock (cache) cache[ck] = res;
        return res;
    }

    static IEnumerable<string> ViewNames(XElement view) => ((string)view.Attribute("name") ?? "").Split(',').Select(s => s.Trim());
    static double ZOf(El e) => double.TryParse(e.Get("zIndex"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z) ? z : (e.Extra ? 10 : 50);

    // ----- dessin
    static bool Pair(string s, out double a, out double b)
    {
        a = b = 0; if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries); if (t.Length == 0) return false;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (!double.TryParse(t[0], System.Globalization.NumberStyles.Float, ci, out a)) return false;
        b = t.Length > 1 && double.TryParse(t[1], System.Globalization.NumberStyles.Float, ci, out var bb) ? bb : a;
        return true;
    }
    static Color Col(string hex, Color def)
    {
        try
        {
            var h = (hex ?? "").Trim().TrimStart('#'); if (h.Length != 6 && h.Length != 8) return def;
            byte r = Convert.ToByte(h.Substring(0, 2), 16), g = Convert.ToByte(h.Substring(2, 2), 16), b = Convert.ToByte(h.Substring(4, 2), 16), a = h.Length == 8 ? Convert.ToByte(h.Substring(6, 2), 16) : (byte)255;
            return Color.FromArgb(a, r, g, b);
        }
        catch { return def; }
    }

    /// <summary>Dessine les éléments sur le canvas (taille en pixels W × H). Renvoie le nombre d'éléments dessinés.</summary>
    public static int Render(Canvas cv, List<El> els, double W, double H)
    {
        cv.Children.Clear(); cv.Width = W; cv.Height = H; int n = 0;
        foreach (var e in els)
        {
            try
            {
                Pair(e.Get("pos"), out var px, out var py); Pair(e.Get("origin"), out var ox, out var oy);
                bool hasSize = Pair(e.Get("size"), out var sw, out var sh); bool hasMax = Pair(e.Get("maxSize"), out var mw, out var mh);
                if (hasMax) { sw = mw; sh = mh; hasSize = true; }
                double bw = sw * W, bh = sh * H;
                if (e.Type == "image")
                {
                    var rel = e.Get("path"); if (string.IsNullOrWhiteSpace(rel) || rel.StartsWith("~") ) continue;
                    var full = Path.GetFullPath(Path.Combine(e.BaseDir ?? "", rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!File.Exists(full)) continue;
                    if (!hasSize || (bw <= 0 && bh <= 0)) { bw = 0.2 * W; bh = 0.2 * H; }
                    if (bw <= 0) bw = bh; if (bh <= 0) bh = bw;
                    var col = Col(e.Get("color"), Colors.White);
                    FrameworkElement vis = ThemeStore.Visual(full, bw, bh, 1920);
                    if (vis == null) continue;
                    vis.Opacity = col.A / 255.0;
                    Canvas.SetLeft(vis, px * W - ox * bw); Canvas.SetTop(vis, py * H - oy * bh); cv.Children.Add(vis); n++;
                }
                else if (e.Type == "rectangle")
                {
                    if (!hasSize || bw <= 0 || bh <= 0) continue;
                    var fill = Col(e.Get("color"), Color.FromArgb(0, 0, 0, 0)); var bc = Col(e.Get("borderColor"), Color.FromArgb(0, 0, 0, 0));
                    double.TryParse(e.Get("borderSize"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var bs);
                    var r = new Border { Width = bw, Height = bh, Background = new SolidColorBrush(fill), BorderBrush = new SolidColorBrush(bc), BorderThickness = new Thickness(bs), IsHitTestVisible = false };
                    Canvas.SetLeft(r, px * W - ox * bw); Canvas.SetTop(r, py * H - oy * bh); cv.Children.Add(r); n++;
                }
                else if (e.Type == "text")
                {
                    var txt = e.Get("text"); if (string.IsNullOrWhiteSpace(txt)) continue;
                    if (string.Equals(e.Get("forceUppercase"), "true", StringComparison.OrdinalIgnoreCase) || e.Get("forceUppercase") == "1") txt = txt.ToUpperInvariant();
                    double fs = 0.045; double.TryParse(e.Get("fontSize"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fs); if (fs <= 0) fs = 0.045;
                    var al = (e.Get("alignment") ?? "left").ToLowerInvariant();
                    var tb = new TextBlock { Text = txt, FontSize = Math.Max(8, fs * H), Foreground = new SolidColorBrush(Col(e.Get("color"), Colors.White)), TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false,
                        TextAlignment = al == "center" ? TextAlignment.Center : al == "right" ? TextAlignment.Right : TextAlignment.Left };
                    if (bw > 0) tb.Width = bw;
                    tb.Measure(new Size(bw > 0 ? bw : W, H)); double tw = bw > 0 ? bw : tb.DesiredSize.Width, th = bh > 0 ? bh : tb.DesiredSize.Height;
                    Canvas.SetLeft(tb, px * W - ox * tw); Canvas.SetTop(tb, py * H - oy * th); cv.Children.Add(tb); n++;
                }
            }
            catch { }
        }
        return n;
    }
}
