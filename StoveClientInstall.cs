// StoveClientInstall.cs — pilote le client STOVE installé sur ce PC par l'accessibilité Windows (UI Automation),
// comme pour le Rockstar Games Launcher : cherche le jeu dans le client et appuie sur « Installer ».
#nullable disable
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Drawing;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using RockstarScan;

namespace RAWGame;

public static class StoveClientInstall
{
    static string Key(string s)
    {
        var d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return Regex.Replace(sb.ToString().ToLowerInvariant(), "[^a-z0-9]+", "");
    }

    /// <summary>Fenêtre principale du client STOVE (processus « stove… », la plus grande), affichée, réduite ou dans la zone de notification.</summary>
    static IntPtr FindWindow()
    {
        IntPtr best = IntPtr.Zero; long bestScore = -1;
        Native.EnumWindows((h, _) =>
        {
            try
            {
                Native.GetWindowThreadProcessId(h, out uint pid);
                string pn; try { pn = Process.GetProcessById((int)pid).ProcessName; } catch { return true; }
                if (!pn.StartsWith("stove", StringComparison.OrdinalIgnoreCase)) return true;
                var wp = new Native.WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
                if (!Native.GetWindowPlacement(h, ref wp)) return true;
                long w = wp.rcNormalPosition.Right - wp.rcNormalPosition.Left, ht = wp.rcNormalPosition.Bottom - wp.rcNormalPosition.Top;
                if (w < 500 || ht < 350) return true;
                long score = w * ht + (Native.IsWindowVisible(h) ? 1L << 40 : 0);
                if (score > bestScore) { bestScore = score; best = h; }
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    static class Wk
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [System.Runtime.InteropServices.DllImport("oleacc.dll")]
        public static extern int AccessibleObjectFromWindow(IntPtr h, uint objId, ref Guid riid, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.IUnknown)] out object obj);
    }

    /// <summary>Toutes les sous-fenêtres Chromium (page web) du client.</summary>
    static List<IntPtr> WebHosts(IntPtr hwnd)
    {
        var l = new List<IntPtr>(); var sb = new StringBuilder(256);
        Native.EnumChildWindows(hwnd, (h, _) => { sb.Clear(); Native.GetClassName(h, sb, 256); var c = sb.ToString(); if (c == "Chrome_RenderWidgetHostHWND" || c == "Chrome_WidgetWin_1") l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }

    /// <summary>Réveille l'accessibilité de Chromium : il ne l'active que si quelqu'un l'interroge (WM_GETOBJECT / MSAA).</summary>
    static void Wake(IntPtr hwnd)
    {
        try
        {
            var all = new List<IntPtr> { hwnd }; all.AddRange(WebHosts(hwnd));
            var iacc = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            foreach (var h in all)
            {
                foreach (long id in new long[] { -25, -4 })           // UiaRootObjectId, OBJID_CLIENT
                    try { Wk.SendMessageTimeout(h, 0x003D, IntPtr.Zero, new IntPtr(id), 0x0002, 500, out _); } catch { }
                try { Wk.AccessibleObjectFromWindow(h, 0xFFFFFFFC, ref iacc, out _); } catch { }
            }
        }
        catch { }
    }

    static AutomationElement PaneOf(IntPtr hwnd)
    {
        try
        {
            Wake(hwnd);
            AutomationElement best = null; int bestN = -1;
            foreach (var h in WebHosts(hwnd))
            {
                try
                {
                    var e = AutomationElement.FromHandle(h);
                    int n = All(e, 80).Count;
                    if (n > bestN) { best = e; bestN = n; }
                }
                catch { }
            }
            return best ?? AutomationElement.FromHandle(hwnd);
        }
        catch { return null; }
    }

    static List<AutomationElement> All(AutomationElement root, int max = 4000)
    {
        var l = new List<AutomationElement>();
        try { foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, Condition.TrueCondition)) { l.Add(e); if (l.Count >= max) break; } } catch { }
        return l;
    }

    /// <summary>Page du client + toutes les autres fenêtres du même processus (la boîte d'installation peut être une fenêtre à part).</summary>
    static List<AutomationElement> Roots(IntPtr hwnd, AutomationElement pane)
    {
        var l = new List<AutomationElement> { pane };
        try
        {
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, (int)pid)))
                l.Add(w);
        }
        catch { }
        return l;
    }

    static string NameOf(AutomationElement e) { try { return e.Current.Name ?? ""; } catch { return ""; } }
    static string ValueOf(AutomationElement e)
    {
        try { return e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value ?? "" : ""; } catch { return ""; }
    }

    static bool Visible(AutomationElement e) { try { var r = e.Current.BoundingRectangle; return !r.IsEmpty && r.Width > 2 && r.Height > 2 && !e.Current.IsOffscreen; } catch { return false; } }

    static bool Activate(IntPtr hwnd, AutomationElement el)
    {
        try { if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) { ((InvokePattern)p).Invoke(); return true; } } catch { }
        try { if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p)) { ((SelectionItemPattern)p).Select(); return true; } } catch { }
        try
        {
            var r = el.Current.BoundingRectangle; if (r.IsEmpty) return false;
            Native.PostClick(hwnd, (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
            return true;
        }
        catch { return false; }
    }

    static readonly Regex InstallRx = new(@"^\s*(install|installer|installation|install game|installer le jeu|download|t[eé]l[eé]charger|get|설치|다운로드|게임 설치)\s*$", RegexOptions.IgnoreCase);
    static readonly Regex PlayRx = new(@"^\s*(play|jouer|launch|lancer|start|플레이|게임 실행|실행)\s*$", RegexOptions.IgnoreCase);

    static readonly HashSet<string> UiWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "home","store","library","community","settings","login","log in","sign in","install","play","download","search","close","minimize","maximize","restore","back","next","cancel","ok",
        "menu","more","all","games","my games","news","event","events","support","help","cart","wishlist","friends","chat","notifications","profile","download manager","play now","update","launch","pause","resume",
        "accueil","bibliothèque","paramètres","fermer","jouer","installer","rechercher","settings","language","region","privacy","terms","logout","log out","quit","exit","top","new","sale","free","filter","sort"
    };

    /// <summary>Lit la liste des jeux affichée par le client STOVE (onglet bibliothèque) et renvoie les noms probables, à valider par l'utilisateur.</summary>
    public static Task<(bool Ok, string Message, List<string> Names)> ScanAsync(string exe, Action<string> log)
    {
        return Task.Run(async () =>
        {
            StealthShow stealth = null; int prevSr = -1; IntPtr hwnd = IntPtr.Zero;
            try
            {
                hwnd = FindWindow();
                if (hwnd == IntPtr.Zero)
                {
                    log("Ouverture du client STOVE…");
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
                    for (int i = 0; i < 45 && hwnd == IntPtr.Zero; i++) { await Task.Delay(1000); hwnd = FindWindow(); }
                }
                if (hwnd == IntPtr.Zero) return (false, "La fenêtre du client STOVE est introuvable : ouvre le client STOVE puis réessaie.", new List<string>());
                stealth = StealthShow.TryBegin(hwnd);
                await Task.Delay(stealth != null ? 1200 : 400);
                log("Lecture de l'interface du client STOVE (accessibilité Windows)…");
                if (Native.SpiGet(Native.SPI_GETSCREENREADER, 0, out int prev, 0)) { prevSr = prev; if (prev == 0) Native.SpiSet(Native.SPI_SETSCREENREADER, 1, IntPtr.Zero, Native.SPIF_SENDCHANGE); }
                var pane = PaneOf(hwnd);
                if (pane == null) return (false, "Interface du client STOVE inaccessible.", new List<string>());
                for (int i = 0; i < 25 && All(pane, 60).Count < 25; i++) { await Task.Delay(1000); if (i % 3 == 2) { Wake(hwnd); pane = PaneOf(hwnd) ?? pane; } }

                // onglet « bibliothèque » du client
                var tab = All(pane).FirstOrDefault(e => { var k = Key(NameOf(e)); return (k == "library" || k == "mygames" || k == "mylibrary" || k == "bibliotheque" || k == "라이브러리" || k == "내게임") && Visible(e); });
                if (tab != null) { log("Ouverture de la bibliothèque…"); Activate(hwnd, tab); await Task.Delay(3000); }

                // défilement : la liste peut être longue ; on lit à plusieurs reprises
                var names = new List<string>(); var seen = new HashSet<string>();
                for (int pass = 0; pass < 6; pass++)
                {
                    foreach (var e in All(pane))
                    {
                        string n = NameOf(e).Trim();
                        if (n.Length < 2 || n.Length > 60 || !Visible(e) || n.Contains('\n') || UiWords.Contains(n)) continue;
                        ControlType ct; try { ct = e.Current.ControlType; } catch { continue; }
                        if (ct != ControlType.ListItem && ct != ControlType.Hyperlink && ct != ControlType.Button && ct != ControlType.Text && ct != ControlType.Custom && ct != ControlType.Group && ct != ControlType.DataItem) continue;
                        if (Regex.IsMatch(n, @"^[\d\s.,:%/\-+]+$") || Regex.IsMatch(n, @"\b(GB|MB|KB|hours?|minutes?|played|installed|update)\b", RegexOptions.IgnoreCase)) continue;
                        if (seen.Add(Key(n))) names.Add(n);
                    }
                    try { Native.PostWheel(hwnd, (int)(AutomationElement.FromHandle(hwnd).Current.BoundingRectangle.X + 700), (int)(AutomationElement.FromHandle(hwnd).Current.BoundingRectangle.Y + 500), -5); } catch { }
                    await Task.Delay(900);
                }
                if (names.Count == 0)
                {
                    try { Fail(hwnd, pane, "scan", "accessibilité vide : lecture par reconnaissance de texte"); } catch { }
                    log("Interface non lisible : lecture par reconnaissance de texte (ne touche à rien)…");
                    stealth?.Dispose(); stealth = null;
                    var ocr = await OcrScan(hwnd, log);
                    if (ocr.Count > 0) return (true, "OCR:" + ocr.Count + " titres lus à l'écran dans le client STOVE.", ocr);
                    return (false, "aucun jeu lisible dans le client STOVE (ni accessibilité, ni lecture d'écran). Détails : " + Path.Combine(Paths.Data, "stove_uia.txt"), names);
                }
                try { Fail(hwnd, pane, "scan", ""); } catch { }                // garde aussi l'état de l'interface pour pouvoir affiner la lecture
                return (true, names.Count + " éléments lus dans le client STOVE.", names);
            }
            catch (Exception ex) { return (false, "Client STOVE : " + ex.Message, new List<string>()); }
            finally
            {
                if (prevSr == 0) { try { Native.SpiSet(Native.SPI_SETSCREENREADER, 0, IntPtr.Zero, Native.SPIF_SENDCHANGE); } catch { } }
                stealth?.Dispose();
            }
        });
    }

    // ---------- pilotage par l'écran : OCR + vrais clics / vraies touches ----------
    static void RealClick(int x, int y)
    {
        Native.GetCursorPos(out var old);
        Native.SetCursorPos(x + 4, y + 3); Thread.Sleep(120);          // un petit déplacement avant : la page web ignore parfois un clic sans survol
        Native.SetCursorPos(x, y); Thread.Sleep(250);
        Native.mouse_event(0x0001, 1, 0, 0, UIntPtr.Zero); Thread.Sleep(120);       // vrai mouvement : le bouton web passe à l'état « survolé » avant le clic
        Native.mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(140);
        Native.mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(200);
        Native.SetCursorPos(old.X, old.Y);
    }

    static string SendKeysEscape(string t)
    {
        var sb = new StringBuilder();
        foreach (char c in t) sb.Append("+^%~(){}[]".IndexOf(c) >= 0 ? "{" + c + "}" : c.ToString());
        return sb.ToString();
    }

    static Bitmap ScreenShot(IntPtr hwnd, out Rectangle rc)
    {
        rc = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        var bmp = new Bitmap(rc.Width, rc.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(rc.Left, rc.Top, 0, 0, rc.Size);
        return bmp;
    }

    static Bitmap lastShot;

    /// <summary>Capture + OCR. inWin : ne garde que le texte situé dans la fenêtre STOVE (pas la barre des tâches, l'explorateur, Sanctuary…).</summary>
    static async Task<(List<(string Text, Rectangle Box)> Lines, Rectangle Rc)> Look(OcrEngine eng, IntPtr hwnd, string tag, bool inWin = true)
    {
        try { Native.SetForegroundWindow(hwnd); } catch { }
        try { lastShot?.Dispose(); } catch { }
        lastShot = ScreenShot(hwnd, out var rc);
        var lines = await OcrLines(eng, lastShot);
        try
        {
            lastShot.Save(Path.Combine(Paths.Data, "stove_ocr_" + tag + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            File.WriteAllText(Path.Combine(Paths.Data, "stove_ocr_" + tag + ".txt"), string.Join("\n", lines.Select(l => l.Text)));
        }
        catch { }
        if (inWin && Native.GetWindowRect(hwnd, out var wr))
        {
            var w = new Rectangle(wr.Left - rc.Left, wr.Top - rc.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
            lines = lines.Where(l => w.Contains(l.Box.X + l.Box.Width / 2, l.Box.Y + l.Box.Height / 2)).ToList();
        }
        return (lines, rc);
    }

    /// <summary>Icône bleue de téléchargement de la carte du jeu (pas de texte dessus) : centre des pixels bleus au-dessus du titre.</summary>
    static bool FindBlueIcon(Rectangle title, Rectangle rc, out int sx, out int sy)
    {
        sx = sy = 0;
        var bmp = lastShot; if (bmp == null) return false;
        int W = rc.Width;
        int x1 = Math.Max(0, title.X - (int)(W * 0.01)), x2 = Math.Min(bmp.Width - 1, title.X + (int)(W * 0.10));
        int y1 = Math.Max(0, title.Y - (int)(W * 0.10)), y2 = Math.Max(0, title.Y - (int)(W * 0.005));
        long n = 0, sumx = 0, sumy = 0;
        for (int y = y1; y < y2; y++)
            for (int x = x1; x < x2; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.B > 200 && c.R < 120 && c.G > 80 && c.G < 170 && c.B - c.R > 110) { n++; sumx += x; sumy += y; }
            }
        if (n < 40) return false;
        sx = rc.Left + (int)(sumx / n); sy = rc.Top + (int)(sumy / n);
        return true;
    }

    static (string Text, Rectangle Box) FindLine(List<(string Text, Rectangle Box)> lines, Func<string, bool> pred)
        => lines.Where(l => pred(Key(l.Text))).OrderByDescending(l => l.Box.Width * l.Box.Height).FirstOrDefault();

    static readonly Regex InstallKeyRx = new(@"^(install|installer|installation|installerlejeu|설치|게임설치)$");
    static readonly Regex PlayKeyRx = new(@"^(play|jouer|launch|lancer|실행|플레이|게임실행)$");

    // ---------- lecture par reconnaissance de texte (OCR Windows) ----------
    static OcrEngine MakeOcr()
    {
        try { var o = OcrEngine.TryCreateFromUserProfileLanguages(); if (o != null) return o; } catch { }
        try { return OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")); } catch { return null; }
    }

    static Bitmap Shot(IntPtr hwnd, out Rectangle rc)
    {
        Native.GetWindowRect(hwnd, out var r);
        rc = new Rectangle(r.Left, r.Top, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
        var bmp = new Bitmap(rc.Width, rc.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(rc.Left, rc.Top, 0, 0, rc.Size);
        return bmp;
    }

    static async Task<List<(string Text, Rectangle Box)>> OcrLines(OcrEngine eng, Bitmap bmp)
    {
        var res = new List<(string, Rectangle)>();
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); ms.Position = 0;
        var dec = await BitmapDecoder.CreateAsync(ms.AsRandomAccessStream());
        using var sb = await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var o = await eng.RecognizeAsync(sb);
        foreach (var line in o.Lines)
        {
            if (line.Words.Count == 0) continue;
            double x1 = line.Words.Min(w => w.BoundingRect.X), y1 = line.Words.Min(w => w.BoundingRect.Y);
            double x2 = line.Words.Max(w => w.BoundingRect.X + w.BoundingRect.Width), y2 = line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            res.Add((line.Text, new Rectangle((int)x1, (int)y1, (int)(x2 - x1), (int)(y2 - y1))));
        }
        return res;
    }

    static async Task<List<string>> OcrScan(IntPtr hwnd, Action<string> log)
    {
        var names = new List<string>(); var seen = new HashSet<string>();
        try { File.Delete(Path.Combine(Paths.Data, "stove_ocr.txt")); } catch { }
        var eng = MakeOcr();
        if (eng == null) { log("Reconnaissance de texte Windows indisponible."); return names; }
        try
        {
            Native.ShowWindow(hwnd, 9); Native.SetForegroundWindow(hwnd);
            await Task.Delay(1500);
            Rectangle rc;
            // onglet bibliothèque : on le cherche à l'écran et on clique dessus
            using (var b0 = Shot(hwnd, out rc))
            {
                var l0 = await OcrLines(eng, b0);
                var tab = l0.FirstOrDefault(l => { var k = Key(l.Text); return k == "library" || k == "mygames" || k == "mylibrary" || k == "bibliotheque" || k == "mabibliotheque" || k == "라이브러리" || k == "내게임"; });
                if (tab.Text != null) { log("Ouverture de la bibliothèque…"); Native.PostClick(hwnd, rc.Left + tab.Box.X + tab.Box.Width / 2, rc.Top + tab.Box.Y + tab.Box.Height / 2); await Task.Delay(3000); }
            }
            int still = 0;
            for (int pass = 0; pass < 10 && still < 2; pass++)
            {
                Native.SetForegroundWindow(hwnd);
                using var b = Shot(hwnd, out rc);
                int before = names.Count;
                var lines = await OcrLines(eng, b);
                try
                {
                    if (pass == 0) b.Save(Path.Combine(Paths.Data, "stove_ocr.png"), System.Drawing.Imaging.ImageFormat.Png);
                    File.AppendAllText(Path.Combine(Paths.Data, "stove_ocr.txt"), (pass == 0 ? "" : "\n") + "--- passe " + pass + " (fenêtre " + rc.Width + "x" + rc.Height + ", moteur " + eng.RecognizerLanguage.LanguageTag + ") : " + lines.Count + " lignes\n" + string.Join("\n", lines.Select(l => l.Text)) + "\n");
                }
                catch { }
                foreach (var (text, box) in lines)
                {
                    string n = text.Trim();
                    if (box.Y < rc.Height * 0.08) continue;                       // barre de titre
                    if (n.Length < 2 || n.Length > 50 || UiWords.Contains(n) || !n.Any(char.IsLetter)) continue;
                    if (Regex.IsMatch(n, @"^[\d\s.,:%/\-+]+$") || Regex.IsMatch(n, @"\b(GB|MB|KB|hours?|minutes?|played|installed|update|http|www)\b", RegexOptions.IgnoreCase)) continue;
                    if (seen.Add(Key(n))) names.Add(n);
                }
                still = names.Count == before ? still + 1 : 0;
                try { Native.PostWheel(hwnd, rc.Left + rc.Width * 2 / 3, rc.Top + rc.Height / 2, -5); } catch { }
                await Task.Delay(1200);
            }
        }
        catch (Exception ex) { log("Lecture d'écran : " + ex.Message); }
        return names;
    }

    /// <summary>Échec : l'état de l'interface (fenêtres, sous-fenêtres, éléments d'accessibilité) est enregistré pour améliorer la détection.</summary>
    static string Fail(IntPtr hwnd, AutomationElement pane, string game, string why)
    {
        string file = Path.Combine(Paths.Data, "stove_uia.txt");
        try
        {
            var sb = new StringBuilder("Diagnostic du client STOVE\n");
            try
            {
                var t = new StringBuilder(256); Native.GetWindowText(hwnd, t, 256);
                var c = new StringBuilder(256); Native.GetClassName(hwnd, c, 256);
                Native.GetWindowRect(hwnd, out var rc);
                sb.AppendLine($"Fenêtre principale : classe={c} titre='{t}' visible={Native.IsWindowVisible(hwnd)} réduite={Native.IsIconic(hwnd)} taille={rc.Right - rc.Left}x{rc.Bottom - rc.Top}");
            }
            catch { }
            sb.AppendLine("Sous-fenêtres (classes) :");
            try
            {
                var seen = new HashSet<string>();
                Native.EnumChildWindows(hwnd, (h, _) => { var c2 = new StringBuilder(256); Native.GetClassName(h, c2, 256); if (seen.Add(c2.ToString())) sb.AppendLine("  " + c2); return true; }, IntPtr.Zero);
            }
            catch { }
            try { sb.AppendLine("Éléments de la page (pane) : " + All(pane, 4000).Count); } catch { }
            AutomationElement top = null; try { top = AutomationElement.FromHandle(hwnd); } catch { }
            var els = top != null ? All(top, 1500) : new List<AutomationElement>();
            sb.AppendLine("Éléments de la fenêtre entière : " + els.Count + "\n\ntype | nom | classe | id");
            foreach (var e in els)
            {
                try
                {
                    var n = NameOf(e); if (n.Length > 70) n = n[..70];
                    sb.AppendLine($"{e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")} | {n} | {e.Current.ClassName} | {e.Current.AutomationId}");
                }
                catch { }
            }
            File.WriteAllText(file, sb.ToString());
        }
        catch { }
        return why + ". Cherche-le toi-même dans le client (nom copié) ; l'état de l'interface est dans : " + file;
    }
}
