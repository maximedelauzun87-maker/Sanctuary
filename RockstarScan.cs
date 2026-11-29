// RockstarScan.cs — version « accessibilité Windows » (UI Automation) — sans OCR et sans IA.
// Lit la bibliothèque du Rockstar Games Launcher (onglet Jeux > « Ma bibliothèque ») et appuie sur « Installer »
// en passant par l'accessibilité de Windows : le launcher dit lui-même quels sont ses jeux, s'ils sont installés
// et où est son bouton. Gratuit, hors ligne, exact.
//
// Projet : il faut référencer UI Automation, c'est-à-dire <UseWPF>true</UseWPF> dans le .csproj
// (net8.0-windows). Aucune clé API, aucune connexion Internet.
//
// Scan :
//     var games = await RockstarScan.RockstarLibraryScanner.ScanAsync(
//         new Progress<string>(msg => statusLabel.Text = msg));
//     foreach (var g in games) Console.WriteLine($"{g.Title} — {g.Status}");
//
// Installation (bouton « Installer » de ton application) :
//     var r = await RockstarScan.RockstarLibraryScanner.InstallAsync(
//         game.SidebarName, new Progress<string>(msg => statusLabel.Text = msg));
//     MessageBox.Show(r.Message);
//     // ou plusieurs jeux : await RockstarLibraryScanner.InstallManyAsync(new[] { "Red Dead Redemption 2", "..." });
#nullable disable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace RockstarScan;

// ───────────────────────────── API publique ─────────────────────────────
public class RockstarGame
{
    /// <summary>Nom du jeu tel qu'écrit dans le launcher.</summary>
    public string Title { get; set; }
    /// <summary>Nom tel qu'affiché dans la barre de gauche (identique à Title).</summary>
    public string SidebarName { get; set; }
    /// <summary>« Installé » ou « Non installé ».</summary>
    public string Status { get; set; }
    /// <summary>true si le jeu est déjà installé (déduit de Status).</summary>
    public bool EstInstalle =>
        !string.IsNullOrEmpty(Status)
        && Status.IndexOf("install", StringComparison.OrdinalIgnoreCase) >= 0
        && Status.IndexOf("non", StringComparison.OrdinalIgnoreCase) < 0;
}

public class RockstarInstallResult
{
    /// <summary>Nom du jeu demandé.</summary>
    public string Game { get; set; }
    /// <summary>true si l'installation est lancée (ou le jeu déjà installé / en cours d'installation).</summary>
    public bool Success { get; set; }
    /// <summary>Message prêt à afficher à l'utilisateur.</summary>
    public string Message { get; set; }
    /// <summary>true si la fenêtre « Installation du jeu » est affichée : c'est à l'utilisateur de choisir et de cliquer.</summary>
    public bool WaitingForUser { get; set; }
}

public static class RockstarLibraryScanner
{
    /// <summary>
    /// Lit la bibliothèque Rockstar (jeux sous « Ma bibliothèque », installés ou non).
    /// Le launcher doit être lancé (ouvert, réduit ou dans la zone de notification). Ne bloque pas l'interface.
    /// Lève une exception avec un message clair en cas d'échec.
    /// </summary>
    /// <param name="progress">Messages d'avancement (facultatif).</param>
    /// <param name="openFiches">Conservé pour compatibilité (inutile : l'état installé est lu directement).</param>
    /// <param name="snapToKnownTitles">Conservé pour compatibilité (inutile).</param>
    public static Task<List<RockstarGame>> ScanAsync(
        IProgress<string> progress = null, bool openFiches = true, bool snapToKnownTitles = true)
    {
        return Task.Run(async () =>
        {
            var infos = await Scanner.ScanAsync(openFiches, m => progress?.Report(m));
            return infos.Select(i => new RockstarGame
            {
                Title = i.Title,
                SidebarName = i.SidebarName,
                Status = i.Status
            }).ToList();
        });
    }

    /// <summary>
    /// Ouvre la fiche du jeu demandé dans le Rockstar Games Launcher et active « INSTALLER ».
    /// La fenêtre « Installation du jeu » qui s'ouvre ensuite est montrée devant : le plugin ne clique
    /// sur rien dedans, c'est l'utilisateur qui choisit (emplacement, raccourcis, Installer / Annuler).
    /// Ne lève pas d'exception : lis Success / Message.
    /// </summary>
    /// <param name="gameName">Nom du jeu (idéalement RockstarGame.SidebarName).</param>
    public static Task<RockstarInstallResult> InstallAsync(string gameName, IProgress<string> progress = null)
    {
        return Task.Run(async () =>
        {
            try
            {
                var r = await Scanner.InstallGameAsync(gameName, m => progress?.Report(m));
                return new RockstarInstallResult { Game = gameName, Success = r.Success, Message = r.Message, WaitingForUser = r.WaitingForUser };
            }
            catch (Exception ex)
            {
                return new RockstarInstallResult { Game = gameName, Success = false, Message = ex.Message };
            }
        });
    }

    /// <summary>Installe plusieurs jeux à la suite (un après l'autre, dans l'ordre donné).</summary>
    public static async Task<List<RockstarInstallResult>> InstallManyAsync(
        IEnumerable<string> gameNames, IProgress<string> progress = null)
    {
        var results = new List<RockstarInstallResult>();
        foreach (var name in gameNames.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            progress?.Report($"── {name} ──");
            var res = await InstallAsync(name, progress);
            results.Add(res);
            // La fenêtre d'installation est entre les mains de l'utilisateur : on attend qu'il l'ait fermée.
            if (res.WaitingForUser)
                await Task.Run(() => Scanner.WaitDialogClosedAsync(m => progress?.Report(m)));
            await Task.Delay(1500); // laisse le launcher se stabiliser avant le jeu suivant
        }
        return results;
    }
}

// ───────────────────────────── Win32 ─────────────────────────────
internal static class Native
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SpiGet(uint action, uint param, out int value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SpiSet(uint action, uint param, IntPtr value, uint ini);
    public const uint SPI_GETSCREENREADER = 0x0046, SPI_SETSCREENREADER = 0x0047, SPIF_SENDCHANGE = 0x0002;

    // Première sous-fenêtre d'une classe donnée (ex. « Chrome_RenderWidgetHostHWND » : la page web du launcher).
    public static IntPtr FindChildByClass(IntPtr parent, string cls)
    {
        var sb = new StringBuilder(256);
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (h, _) =>
        {
            sb.Clear();
            GetClassName(h, sb, sb.Capacity);
            if (sb.ToString() == cls) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern IntPtr ChildWindowFromPointEx(IntPtr hWndParent, POINT pt, uint flags);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    public const uint PW_RENDERFULLCONTENT = 2;
    public const uint WM_MOUSEWHEEL = 0x020A;
    public const uint CWP_SKIPINVISIBLE = 1;

    // Fenêtre enfant la plus profonde sous un point d'écran (sans toucher à la souris réelle).
    public static IntPtr DeepestChildAt(IntPtr root, int sx, int sy)
    {
        var cur = root;
        for (int i = 0; i < 10; i++)
        {
            var pt = new POINT { X = sx, Y = sy };
            ScreenToClient(cur, ref pt);
            var child = ChildWindowFromPointEx(cur, pt, CWP_SKIPINVISIBLE);
            if (child == IntPtr.Zero || child == cur) break;
            cur = child;
        }
        return cur;
    }

    // Envoie un défilement molette directement à la fenêtre, sans premier plan ni déplacement du curseur.
    public static void PostWheel(IntPtr root, int sx, int sy, int clicks)
    {
        var target = DeepestChildAt(root, sx, sy);
        short delta = (short)(120 * clicks);
        var wParam = new IntPtr((long)((uint)(ushort)delta << 16));
        var lParam = new IntPtr((sx & 0xFFFF) | (sy << 16));
        PostMessage(target, WM_MOUSEWHEEL, wParam, lParam);
    }

    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    public const int SW_RESTORE = 9;

    // Fenêtres visibles (assez grandes) appartenant au même processus que « reference » (ex. fenêtre d'installation).
    public static List<IntPtr> VisibleWindowsOfSameProcess(IntPtr reference)
    {
        GetWindowThreadProcessId(reference, out uint pid);
        var list = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (h == reference || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint p);
            if (p != pid) return true;
            if (!GetWindowRect(h, out var r)) return true;
            if (r.Right - r.Left < 400 || r.Bottom - r.Top < 300) return true;
            list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);

    // Variante : clic envoyé à une fenêtre précise (ici la fenêtre principale, sans chercher l'enfant).

    // Clic gauche envoyé directement à la fenêtre (vrai curseur intact, pas de premier plan).
    public static void PostClick(IntPtr root, int sx, int sy)
    {
        var target = DeepestChildAt(root, sx, sy);
        var pt = new POINT { X = sx, Y = sy };
        ScreenToClient(target, ref pt);
        var lParam = new IntPtr((pt.X & 0xFFFF) | (pt.Y << 16));
        PostMessage(target, 0x0200, IntPtr.Zero, lParam);   // WM_MOUSEMOVE
        Thread.Sleep(80);
        PostMessage(target, 0x0201, new IntPtr(1), lParam); // WM_LBUTTONDOWN
        Thread.Sleep(60);
        PostMessage(target, 0x0202, IntPtr.Zero, lParam);   // WM_LBUTTONUP
    }

    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] public static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd;
        public POINT ptMinPosition, ptMaxPosition;
        public RECT rcNormalPosition;
    }

    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint LWA_ALPHA = 2;
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

    // Trouve la fenêtre du launcher, qu'elle soit affichée, réduite ou cachée dans la zone de notification.
    public static IntPtr FindLauncher(string title)
    {
        IntPtr best = IntPtr.Zero;
        long bestScore = -1;
        EnumWindows((h, _) =>
        {
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            var t = sb.ToString();
            if (!t.Contains(title, StringComparison.OrdinalIgnoreCase)) return true;

            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(h, ref wp)) return true;
            long w = wp.rcNormalPosition.Right - wp.rcNormalPosition.Left;
            long ht = wp.rcNormalPosition.Bottom - wp.rcNormalPosition.Top;
            if (w < 400 || ht < 300) return true; // ignore les petites fenêtres techniques

            long score = w * ht;
            if (t.Equals(title, StringComparison.OrdinalIgnoreCase)) score += 1L << 50;
            if (IsWindowVisible(h)) score += 1L << 45;
            if (score > bestScore) { bestScore = score; best = h; }
            return true;
        }, IntPtr.Zero);
        return best;
    }
}

// Réaffiche temporairement un launcher caché/réduit de façon invisible :
// transparent (alpha 1/255), au fond de la pile, sans focus, insensible aux clics, hors barre des tâches.
// Au Dispose, tout est remis comme avant (caché dans la zone de notification ou réduit).
internal sealed class StealthShow : IDisposable
{
    private readonly IntPtr _h;
    private readonly Native.WINDOWPLACEMENT _orig;
    private readonly IntPtr _exOrig;
    private readonly bool _wasMinimized;
    private bool _revealed;

    private StealthShow(IntPtr h, bool wasMinimized)
    {
        _h = h;
        _wasMinimized = wasMinimized;
        _orig = new Native.WINDOWPLACEMENT { length = Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
        Native.GetWindowPlacement(h, ref _orig);
        _exOrig = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);

        long ex = _exOrig.ToInt64() | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT
                  | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex));
        Native.SetLayeredWindowAttributes(h, 0, 1, Native.LWA_ALPHA);

        var show = _orig;
        show.showCmd = Native.SW_SHOWNOACTIVATE;
        Native.SetWindowPlacement(h, ref show);
        // Au-dessus des autres fenêtres mais transparent à 99,6 % et insensible aux clics :
        // si elle était cachée derrière d'autres fenêtres, Chromium arrêterait de la redessiner.
        Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // Vrai clic de souris sur la fenêtre invisible : le curseur saute une fraction de seconde puis revient.
    public void RealClick(int sx, int sy)
    {
        long ex = Native.GetWindowLongPtr(_h, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(_h, Native.GWL_EXSTYLE, new IntPtr(ex & ~Native.WS_EX_TRANSPARENT));
        Native.GetCursorPos(out var old);
        Native.SetCursorPos(sx, sy);
        Thread.Sleep(120);
        Native.mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); // bouton gauche enfoncé
        Thread.Sleep(80);
        Native.mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); // bouton gauche relâché
        Thread.Sleep(120);
        Native.SetCursorPos(old.X, old.Y);
        Native.SetWindowLongPtr(_h, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TRANSPARENT));
    }

    // Rend la fenêtre normale et visible (au lieu de la recacher au Dispose) : l'utilisateur va s'en servir.
    public void RevealForUser()
    {
        _revealed = true;
        Native.SetLayeredWindowAttributes(_h, 0, 255, Native.LWA_ALPHA);
        Native.SetWindowLongPtr(_h, Native.GWL_EXSTYLE, _exOrig);
        Native.SetWindowPos(_h, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Native.ShowWindow(_h, Native.SW_RESTORE);
    }

    // null si la fenêtre est déjà affichée normalement (rien à faire).
    public static StealthShow? TryBegin(IntPtr h)
    {
        bool minimized = Native.IsIconic(h);
        if (Native.IsWindowVisible(h) && !minimized) return null;
        return new StealthShow(h, minimized);
    }

    public void Dispose()
    {
        if (_revealed) return; // la fenêtre reste visible pour l'utilisateur
        Native.SetWindowPos(_h, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Native.ShowWindow(_h, Native.SW_HIDE);
        Native.SetLayeredWindowAttributes(_h, 0, 255, Native.LWA_ALPHA);
        Native.SetWindowLongPtr(_h, Native.GWL_EXSTYLE, _exOrig);
        var back = _orig;
        back.showCmd = _wasMinimized ? Native.SW_SHOWMINNOACTIVE : Native.SW_HIDE;
        Native.SetWindowPlacement(_h, ref back);
    }
}

// ───────────────────────────── Logique (UI Automation) ─────────────────────────────
internal record GameInfo(string Title, string SidebarName, string Status)
{
    public override string ToString() => string.IsNullOrEmpty(Status) ? Title : $"{Title}  —  {Status}";
}

internal sealed record InstallInfo(bool Success, string Message, bool WaitingForUser = false);

// Un jeu de la barre latérale du launcher.
internal sealed class SideItem
{
    public string Name = "", Section = "", Classes = "";
    public bool Installed, Selected;
    public AutomationElement Element;
}

// Le gros bouton de la fiche du jeu (INSTALLER / JOUER / PAUSE…).
internal sealed class Cta
{
    public string Name = "", Kind = "none";   // install | play | update | pause | none
    public AutomationElement Element;
    public double Area;
}

internal sealed class Session : IDisposable
{
    public IntPtr Hwnd;
    public StealthShow Stealth;
    public AutomationElement Pane;     // « Chrome Legacy Window » : contient la page web du launcher
    public int PrevScreenReader = -1;

    public void Dispose()
    {
        if (PrevScreenReader == 0)
        {
            try { Native.SpiSet(Native.SPI_SETSCREENREADER, 0, IntPtr.Zero, Native.SPIF_SENDCHANGE); } catch { }
        }
        Stealth?.Dispose();   // ne fait rien si la fenêtre a été montrée à l'utilisateur
    }
}

internal static class Scanner
{
    private const string WindowTitle = "Rockstar Games Launcher";

    // ───────── Outils sur les noms ─────────
    public static string Norm(string s)
    {
        var d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        var t = Regex.Replace(sb.ToString().ToLowerInvariant(), @"\s+", " ");
        return t.Trim(' ', '.', ':', '-', '_', '|');
    }

    private static string Key(string s) => Regex.Replace(Norm(s), "[^a-z0-9]", "");
    private static string Digits(string s) => Regex.Replace(s, "[^0-9]", "");

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    private static double Ratio(string a, string b)
    {
        int m = Math.Max(a.Length, b.Length);
        return m == 0 ? 1 : (double)Levenshtein(a, b) / m;
    }

    // Même nom ? Strict : « Red Dead Redemption » ≠ « Red Dead Redemption 2 », « GTA IV » ≠ « GTA V ».
    private static bool KeyEq(string a, string b)
    {
        if (a == b) return true;
        if (a.Length == 0 || b.Length == 0) return false;
        if (Math.Max(a.Length, b.Length) < 20) return false;
        return Digits(a) == Digits(b) && Levenshtein(a, b) <= 2;
    }

    private static bool NameEq(string a, string b) => KeyEq(Key(a), Key(b));

    // Le jeu de la bibliothèque qui correspond au nom demandé (null si aucun ne convient).
    private static SideItem FindWanted(List<SideItem> items, string wanted)
    {
        var kw = Key(wanted);
        if (kw.Length == 0) return null;
        SideItem best = null;
        double bestScore = 1;
        foreach (var it in items)
        {
            var kc = Key(it.Name);
            if (kc.Length == 0) continue;
            if (Digits(kc) != Digits(kw)) continue; // « … 2 » n'est jamais « … »
            double ratio = Ratio(kw, kc);
            double score = KeyEq(kw, kc) ? 0
                : (kc.Contains(kw) || kw.Contains(kc)) ? 0.05 + 0.3 * ratio
                : ratio;
            if (score < bestScore) { bestScore = score; best = it; }
        }
        return bestScore <= 0.35 ? best : null;
    }

    private static bool IsLibrarySection(string section)
    {
        var n = Norm(section);
        return n.Contains("bibliotheque") || n.Contains("library") || n.Contains("biblioteca")
            || n.Contains("bibliothek") || n.Contains("libreria");
    }

    // « Maintenant disponible » : jeux que l'utilisateur ne possède pas.
    private static bool IsOtherSection(string section)
    {
        var n = Norm(section);
        return n.Contains("maintenant disponible") || n.Contains("now available") || n.Contains("available now")
            || n.Contains("coming soon") || n.Contains("prochainement") || n.Contains("bientot");
    }

    // ───────── UI Automation : accès à la page du launcher ─────────
    // La page web du launcher est dans une sous-fenêtre « Chrome_RenderWidgetHostHWND ».
    private static AutomationElement FindRenderPane(IntPtr hwnd)
    {
        try
        {
            IntPtr child = Native.FindChildByClass(hwnd, "Chrome_RenderWidgetHostHWND");
            return AutomationElement.FromHandle(child != IntPtr.Zero ? child : hwnd);
        }
        catch { return null; }
    }

    private static AutomationElement FindById(AutomationElement root, string id)
    {
        try { return root?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)); }
        catch { return null; }
    }

    private static AutomationElement FindByName(AutomationElement root, ControlType type, params string[] names)
    {
        try
        {
            var conds = names.Select(n => (Condition)new PropertyCondition(
                AutomationElement.NameProperty, n, PropertyConditionFlags.IgnoreCase)).ToArray();
            Condition byName = conds.Length == 1 ? conds[0] : new OrCondition(conds);
            return root?.FindFirst(TreeScope.Descendants,
                type == null ? byName : new AndCondition(byName, new PropertyCondition(AutomationElement.ControlTypeProperty, type)));
        }
        catch { return null; }
    }

    // Barre latérale : par id « sidebar » ; sinon (si le launcher a changé d'id) la page entière, dès qu'on
    // y trouve des éléments « SideBarItem__gameItem ».
    private static AutomationElement FindSidebarRoot(AutomationElement pane)
    {
        if (pane == null) return null;
        var byId = FindById(pane, "sidebar");
        if (byId != null) return byId;
        return HasGameItems(pane) ? pane : null;
    }

    private static bool HasGameItems(AutomationElement root)
    {
        try
        {
            var cr = new CacheRequest();
            cr.Add(AutomationElement.ClassNameProperty);
            cr.TreeFilter = Automation.RawViewCondition;
            AutomationElementCollection all;
            using (cr.Activate())
                all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement e in all)
                if ((e.Cached.ClassName ?? "").Contains("SideBarItem__gameItem")) return true;
        }
        catch { }
        return false;
    }

    // Diagnostic : écrit l'arbre UI Automation de la page du launcher sur le Bureau (RockstarScanner_debug\uia.txt).
    private static string DumpTree(AutomationElement root)
    {
        try
        {
            if (root == null) return "";
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "RockstarScanner_debug");
            Directory.CreateDirectory(dir);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.ClassNameProperty);
            cr.Add(AutomationElement.AutomationIdProperty);
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.TreeFilter = Automation.RawViewCondition;
            AutomationElementCollection all;
            using (cr.Activate())
                all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            var sb = new StringBuilder();
            sb.AppendLine($"Éléments : {all.Count} (4000 max écrits)");
            int n = 0;
            foreach (AutomationElement e in all)
            {
                if (++n > 4000) break;
                string name = e.Cached.Name ?? "";
                if (name.Length > 80) name = name.Substring(0, 80) + "…";
                sb.AppendLine($"{e.Cached.ControlType.ProgrammaticName} | id={e.Cached.AutomationId} | class={e.Cached.ClassName} | name={name}");
            }
            File.WriteAllText(Path.Combine(dir, "uia.txt"), sb.ToString(), new UTF8Encoding(true));
            return dir;
        }
        catch { return ""; }
    }


    // Lit tous les jeux de la barre latérale, avec leur section, leur état « installé » et leur sélection.
    private static List<SideItem> ReadSidebar(AutomationElement sidebar)
    {
        var cr = new CacheRequest();
        cr.Add(AutomationElement.NameProperty);
        cr.Add(AutomationElement.ClassNameProperty);
        cr.TreeFilter = Automation.RawViewCondition;
        AutomationElementCollection all;
        using (cr.Activate())
            all = sidebar.FindAll(TreeScope.Descendants, Condition.TrueCondition);

        var items = new List<SideItem>();
        string section = "";
        SideItem cur = null;
        foreach (AutomationElement e in all)
        {
            string cls = e.Cached.ClassName ?? "";
            string name = e.Cached.Name ?? "";
            if (cls.Contains("SideBar__navHeading")) { section = name; cur = null; continue; }
            if (cls.Contains("SideBarItem__gameItem"))
            {
                var tokens = cls.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                cur = new SideItem
                {
                    Section = section,
                    Classes = cls,
                    Element = e,
                    Installed = tokens.Contains("installed"),
                    // le jeu sélectionné porte une classe « SideBarItem__… » en plus de « SideBarItem__gameItem__… »
                    Selected = tokens.Any(t => t.StartsWith("SideBarItem__") && !t.StartsWith("SideBarItem__gameItem"))
                };
                items.Add(cur);
                continue;
            }
            if (cur != null && cur.Name.Length == 0 && cls.Contains("SideBarItem__title") && name.Length > 0)
                cur.Name = name;
        }
        return items.Where(i => i.Name.Length > 0).ToList();
    }

    // Jeux de « Ma bibliothèque » (jamais ceux de « Maintenant disponible »).
    private static List<SideItem> ReadLibrary(Session s)
    {
        s.Pane = FindRenderPane(s.Hwnd) ?? s.Pane;
        var sidebar = FindSidebarRoot(s.Pane);
        if (sidebar == null) return new List<SideItem>();
        List<SideItem> all;
        try { all = ReadSidebar(sidebar); }
        catch { return new List<SideItem>(); }
        var lib = all.Where(i => IsLibrarySection(i.Section)).ToList();
        if (lib.Count == 0) lib = all.Where(i => !IsOtherSection(i.Section)).ToList();
        return lib;
    }

    private static string KindOf(string buttonName)
    {
        var n = Norm(buttonName);
        if (n.Contains("pause") || n.Contains("reprendre") || n.Contains("resume") || n.Contains("installing")
            || n.Contains("downloading") || n.Contains("annuler") || n.Contains("cancel") || n.Contains("en cours"))
            return "pause";
        if (n.Contains("install")) return "install";
        if (n.Contains("jouer") || n.Contains("play") || n.Contains("lancer") || n.Contains("launch")) return "play";
        if (n.Contains("mettre a jour") || n.Contains("update") || n.Contains("actualizar") || n.Contains("aktualisieren")) return "update";
        return "none";
    }

    // Le gros bouton principal de la fiche du jeu affichée (INSTALLER, JOUER, PAUSE…).
    private static Cta ReadMainButton(Session s)
    {
        if (s.Pane == null) s.Pane = FindRenderPane(s.Hwnd);
        if (s.Pane == null) return null;
        var cr = new CacheRequest();
        cr.Add(AutomationElement.NameProperty);
        cr.Add(AutomationElement.ClassNameProperty);
        cr.Add(AutomationElement.BoundingRectangleProperty);
        cr.TreeFilter = Automation.RawViewCondition;
        AutomationElementCollection col;
        try
        {
            using (cr.Activate())
                col = s.Pane.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        }
        catch { s.Pane = FindRenderPane(s.Hwnd) ?? s.Pane; return null; }   // page rechargée : on retrouve le panneau

        Cta best = null;
        foreach (AutomationElement b in col)
        {
            string cls = b.Cached.ClassName ?? "";
            if (!cls.Contains("UI__Button")) continue;
            string name = b.Cached.Name ?? "";
            var r = b.Cached.BoundingRectangle;
            double area = r.IsEmpty ? 0 : r.Width * r.Height;
            if (best == null || area > best.Area)
                best = new Cta { Name = name, Element = b, Area = area, Kind = KindOf(name) };
        }
        return best;
    }

    // Active un élément : action « Invoke » d'accessibilité (sans souris) ; à défaut, clic au centre de l'élément.
    private static bool Activate(Session s, AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
            {
                ((InvokePattern)p).Invoke();
                return true;
            }
        }
        catch { }
        try
        {
            var r = el.Current.BoundingRectangle;
            if (r.IsEmpty) return false;
            Native.PostClick(s.Hwnd, (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
            return true;
        }
        catch { return false; }
    }

    // ───────── Connexion au launcher ─────────
    private static async Task<AutomationElement> WaitSidebarAsync(Session s, int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var pane = FindRenderPane(s.Hwnd);
            if (pane != null)
            {
                s.Pane = pane;
                var sidebar = FindSidebarRoot(pane);
                if (sidebar != null) return sidebar;
            }
            if (DateTime.UtcNow >= end) return null;
            await Task.Delay(400);
        }
    }

    // Ouvre une session : trouve le launcher, le rend lisible (même caché) et attend sa barre latérale.
    private static async Task<Session> OpenAsync(Action<string> log)
    {
        var hwnd = Native.FindLauncher(WindowTitle);
        if (hwnd == IntPtr.Zero)
            throw new InvalidOperationException(
                "Fenêtre « Rockstar Games Launcher » introuvable.\n" +
                "Vérifiez que le launcher est lancé (même s'il est dans la zone de notification) puis réessayez.");

        var s = new Session { Hwnd = hwnd, Stealth = StealthShow.TryBegin(hwnd) };
        try
        {
            if (s.Stealth != null)
            {
                log("Launcher en arrière-plan : lecture invisible…");
                await Task.Delay(800);
            }
            log("Connexion à l'interface du launcher (accessibilité Windows)…");
            var sidebar = await WaitSidebarAsync(s, 8);

            // Pas sur l'onglet Jeux ? On y va.
            if (sidebar == null && s.Pane != null)
            {
                var tab = FindByName(s.Pane, ControlType.Hyperlink, "JEUX", "GAMES");
                if (tab != null && Activate(s, tab))
                {
                    log("Clic sur l'onglet Jeux…");
                    sidebar = await WaitSidebarAsync(s, 8);
                }
            }

            // Toujours rien : on active le mode « lecteur d'écran » de Windows (comme le Narrateur) pendant l'opération.
            if (sidebar == null)
            {
                log("Activation de l'accessibilité du launcher…");
                if (Native.SpiGet(Native.SPI_GETSCREENREADER, 0, out int prev, 0))
                {
                    s.PrevScreenReader = prev;
                    if (prev == 0) Native.SpiSet(Native.SPI_SETSCREENREADER, 1, IntPtr.Zero, Native.SPIF_SENDCHANGE);
                }
                sidebar = await WaitSidebarAsync(s, 15);
            }

            if (sidebar == null)
            {
                string where = DumpTree(FindRenderPane(hwnd) ?? s.Pane);
                throw new InvalidOperationException(
                    "Impossible de lire la bibliothèque : la barre latérale du launcher n'est pas accessible.\n" +
                    "Ouvrez le launcher sur l'onglet Jeux (sans le réduire), ou lancez le Narrateur Windows " +
                    "(Win + Ctrl + Entrée), puis réessayez." +
                    (where.Length > 0 ? $"\nDiagnostic (arbre d'accessibilité) enregistré dans : {where}\\uia.txt" : ""));
            }
            return s;
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    // ───────── Scan ─────────
    private static string StatusOfKind(string kind) => kind switch
    {
        "play" => "Installé",
        "update" => "Mise à jour disponible",
        "pause" => "Installation en cours",
        "install" => "Non installé",
        _ => ""
    };

    // Ouvre la fiche du jeu et lit son gros bouton : source fiable de l'état (JOUER / INSTALLER / …).
    // Lecture légère (un seul appel) : cet élément de la barre latérale est-il sélectionné ?
    // Si la lecture échoue (élément périmé), on renvoie null.
    private static bool? IsSelectedNow(SideItem it)
    {
        try
        {
            var tokens = (it.Element.Current.ClassName ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(t => t.StartsWith("SideBarItem__") && !t.StartsWith("SideBarItem__gameItem"));
        }
        catch { return null; }
    }

    // Les éléments déjà lus sont réutilisés (pas de relecture de toute la barre pour chaque jeu) ;
    // on ne relit la liste que si un élément est devenu périmé après un clic.
    private static async Task<string> ReadKindAsync(Session s, SideItem it, List<SideItem> lib)
    {
        for (int round = 0; round < 2; round++)
        {
            if (round == 1)
            {
                var fresh = ReadLibrary(s);
                var again = fresh.FirstOrDefault(x => NameEq(x.Name, it.Name));
                if (again == null) return null;
                lib.Clear(); lib.AddRange(fresh);
                it = again;
            }
            if (!Activate(s, it.Element)) continue;

            var t0 = DateTime.UtcNow;
            while ((DateTime.UtcNow - t0).TotalMilliseconds < 4000)
            {
                await Task.Delay(150);
                var sel = IsSelectedNow(it);
                if (sel == null) break;                                   // élément périmé : on relit la liste
                bool waited = (DateTime.UtcNow - t0).TotalMilliseconds > 1200;
                if (sel == false && !waited) continue;                    // fiche pas encore ouverte
                var cta = ReadMainButton(s);
                if (cta != null && cta.Kind != "none") return cta.Kind;
            }
        }
        return null;
    }

    public static async Task<List<GameInfo>> ScanAsync(bool openFiches, Action<string> log)
    {
        using var s = await OpenAsync(log);
        var lib = ReadLibrary(s);
        log("Jeux sous « Ma bibliothèque » : " + (lib.Count > 0 ? string.Join(" | ", lib.Select(i => i.Name)) : "(rien lu)"));
        foreach (var it in lib.Take(3)) log($"[diag] {it.Name} → classes : {it.Classes}");

        var result = new List<GameInfo>();
        foreach (var it in lib.ToList())   // copie : ReadKindAsync peut rafraîchir « lib »
        {
            string status = it.Installed ? "Installé" : "Non installé";
            if (openFiches)
            {
                log($"Fiche : {it.Name}…");
                string kind = await ReadKindAsync(s, it, lib);
                if (kind != null) status = StatusOfKind(kind);
                else log($"  (état non lu pour « {it.Name} », valeur approximative)");
            }
            result.Add(new GameInfo(it.Name, it.Name, status));
        }
        int ok = result.Count(r => r.Status == "Installé");
        log($"Terminé : {result.Count} jeu(x), {ok} installé(s), {result.Count - ok} non installé(s) ou autre.");
        return result;
    }

    // ───────── Fenêtre « Installation du jeu » ─────────
    private static IntPtr _lastDialogWin = IntPtr.Zero;

    // Cherche la fenêtre « Installation du jeu » : nouvelle fenêtre du launcher, ou bouton PARCOURIR dans la page.
    private static bool DialogOpen(Session s, List<IntPtr> windowsBefore, out IntPtr dialogWin)
    {
        dialogWin = IntPtr.Zero;
        var fresh = Native.VisibleWindowsOfSameProcess(s.Hwnd).Where(w => !windowsBefore.Contains(w)).ToList();
        if (fresh.Count > 0) { dialogWin = fresh[0]; return true; }
        s.Pane = FindRenderPane(s.Hwnd) ?? s.Pane;
        return FindByName(s.Pane, null, "PARCOURIR", "BROWSE", "EXAMINAR", "DURCHSUCHEN") != null;
    }

    // Montre le launcher (et sa fenêtre d'installation) devant, sans cliquer sur rien.
    private static void ShowToUser(Session s, IntPtr dialog)
    {
        if (s.Stealth != null) s.Stealth.RevealForUser();
        else if (Native.IsIconic(s.Hwnd)) Native.ShowWindow(s.Hwnd, Native.SW_RESTORE);
        Native.SetForegroundWindow(dialog != IntPtr.Zero ? dialog : s.Hwnd);
    }

    // Attend que l'utilisateur ait fini avec la fenêtre d'installation (Installer ou Annuler).
    public static async Task<bool> WaitDialogClosedAsync(Action<string> log, int timeoutSeconds = 600)
    {
        var hwnd = Native.FindLauncher(WindowTitle);
        if (hwnd == IntPtr.Zero) return true;
        log("En attente de ton choix dans la fenêtre d'installation…");
        var end = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        var dlg = _lastDialogWin;
        if (dlg != IntPtr.Zero)
        {
            while (DateTime.UtcNow < end)
            {
                if (!Native.IsWindow(dlg) || !Native.IsWindowVisible(dlg)) return true;
                await Task.Delay(1000);
            }
            return false;
        }
        int unreadable = 0;
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(2000);
            var pane = FindRenderPane(hwnd);
            if (pane == null || FindSidebarRoot(pane) == null)
            {
                if (++unreadable >= 5) return true;   // page illisible : on ne bloque pas
                continue;
            }
            unreadable = 0;
            if (FindByName(pane, null, "PARCOURIR", "BROWSE", "EXAMINAR", "DURCHSUCHEN") == null) return true;
        }
        return false;
    }

    // ───────── Installation ─────────
    // Ouvre la fiche du jeu demandé et active « INSTALLER ». Si la fenêtre « Installation du jeu » s'ouvre,
    // on NE clique PAS dedans : on la montre à l'utilisateur, c'est lui qui choisit.
    public static async Task<InstallInfo> InstallGameAsync(string wanted, Action<string> log)
    {
        Session s;
        try { s = await OpenAsync(log); }
        catch (InvalidOperationException ex) { return new InstallInfo(false, ex.Message); }

        using (s)
        {
            // 1) Retrouver le jeu dans « Ma bibliothèque ».
            var lib = ReadLibrary(s);
            log("Sous « Ma bibliothèque » : " + (lib.Count > 0 ? string.Join(" | ", lib.Select(i => i.Name)) : "(rien lu)"));
            var target = FindWanted(lib, wanted);
            if (target == null)
                return new InstallInfo(false, $"« {wanted} » n'a pas été trouvé dans ta bibliothèque Rockstar.");

            // 2) Ouvrir sa fiche (on vérifie la sélection).
            log($"Ouverture de la fiche : {target.Name}…");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!Activate(s, target.Element))
                    return new InstallInfo(false, $"Impossible d'ouvrir la fiche de « {target.Name} ».");
                await Task.Delay(1500);
                var now = ReadLibrary(s);
                var me = now.FirstOrDefault(i => NameEq(i.Name, target.Name));
                bool otherSelected = now.Any(i => i.Selected && !NameEq(i.Name, target.Name));
                if (me != null) target = me;                 // élément à jour
                if (!otherSelected) break;                   // la fiche affichée est bien la sienne (ou on ne peut pas savoir)
                if (attempt == 1)
                    return new InstallInfo(false, $"La fiche de « {target.Name} » ne s'est pas ouverte (on évite de cliquer au hasard).");
            }

            // 3) Lire le gros bouton de la fiche.
            Cta cta = null;
            for (int i = 0; i < 10; i++)
            {
                cta = ReadMainButton(s);
                if (cta != null && cta.Kind != "none") break;
                await Task.Delay(600);
            }
            if (cta == null || cta.Kind == "none")
                return new InstallInfo(false,
                    $"Bouton principal introuvable sur la fiche de « {target.Name} »" +
                    (cta != null && cta.Name.Length > 0 ? $" (bouton lu : « {cta.Name} »)." : "."));

            switch (cta.Kind)
            {
                case "play":
                    return new InstallInfo(true, $"« {target.Name} » est déjà installé.");
                case "pause":
                    return new InstallInfo(true, $"« {target.Name} » est déjà en cours d'installation.");
                case "update":
                    return new InstallInfo(false, $"« {target.Name} » est installé : une mise à jour est proposée, pas une installation.");
            }

            // 4) Activer « INSTALLER » puis regarder ce qui se passe.
            log($"Clic sur « {cta.Name} »…");
            var windowsBefore = Native.VisibleWindowsOfSameProcess(s.Hwnd);
            _lastDialogWin = IntPtr.Zero;
            if (!Activate(s, cta.Element))
                return new InstallInfo(false, $"Impossible d'activer le bouton « {cta.Name} » pour « {target.Name} ».");

            bool retried = false;
            var end = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                await Task.Delay(600);
                if (DialogOpen(s, windowsBefore, out var dialogWin))
                {
                    log("Fenêtre d'installation détectée : je te la montre, je ne clique sur rien.");
                    _lastDialogWin = dialogWin;
                    ShowToUser(s, dialogWin);
                    return new InstallInfo(true,
                        $"La fenêtre d'installation de « {target.Name} » est affichée devant : choisis l'emplacement " +
                        "et les raccourcis, puis clique toi-même sur Installer (ou Annuler).", true);
                }
                var now = ReadMainButton(s);
                if (now != null && now.Kind == "pause")
                    return new InstallInfo(true, $"Installation de « {target.Name} » lancée dans le Rockstar Games Launcher.");

                if (DateTime.UtcNow >= end)
                {
                    if (retried)
                        return new InstallInfo(false, $"Le clic sur « {cta.Name} » n'a eu aucun effet visible pour « {target.Name} ».");
                    // 2e essai : vrai clic de souris au centre du bouton
                    retried = true;
                    log("Pas de réaction : nouvel essai par clic de souris…");
                    try
                    {
                        var r = cta.Element.Current.BoundingRectangle;
                        if (!r.IsEmpty) Native.PostClick(s.Hwnd, (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                    }
                    catch { }
                    end = DateTime.UtcNow.AddSeconds(8);
                }
            }
        }
    }
}
