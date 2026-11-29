using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Guide pour débloquer un succès : recherche web / vidéo / page Exophase, dans une fenêtre de Sanctuary.</summary>
public class AchGuideWindow : Window
{
    readonly WebView2 wv = new();

    // ---- manette : curseur (stick gauche), A = clic et molette sont gérés par Sanctuary ; ici B ferme, LB / RB = page précédente / suivante
    [StructLayout(LayoutKind.Sequential)] struct XS { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGet(uint user, out XS st);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    readonly DispatcherTimer padTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    ushort padLast; bool padDead; int padSkip;

    // ---- pilotage complet à la manette, propre à cette fenêtre (XInput ou SHIELD) : stick gauche = souris, A = clic, stick droit = défilement
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    /// <summary>Vrai tant que cette fenêtre est ouverte : le pointeur global de Sanctuary se met en pause pour ne pas doubler le mouvement.</summary>
    public static volatile bool Open;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    /// <summary>Ouverte depuis l'overlay pendant un jeu, la fenêtre n'a pas le focus (Windows protège le jeu au premier plan) et la manette ne la pilotait pas : on force le premier plan.</summary>
    void ForceFront()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);          // un appui sur Alt autorise SetForegroundWindow
            SetForegroundWindow(h); Activate(); Focus();
        }
        catch { }
    }
    readonly DispatcherTimer moveTimer = new() { Interval = TimeSpan.FromMilliseconds(8) };
    double mvX, mvY, scr, svx, svy, curX, curY; bool aDown, curKnown;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    readonly System.Diagnostics.Stopwatch mvClock = System.Diagnostics.Stopwatch.StartNew();

    bool GetPad(out ushort buttons, out short lx, out short ly, out short rx, out short ry)
    {
        buttons = 0; lx = ly = rx = ry = 0;
        if (!padDead)
        {
            try
            {
                XS st = default; bool found = false;
                for (uint u = 0; u < 4 && !found; u++) found = XGet(u, out st) == 0;
                if (found) { buttons = st.Buttons; lx = st.LX; ly = st.LY; rx = st.RX; ry = st.RY; return true; }
            }
            catch (DllNotFoundException) { padDead = true; }
            catch { }
        }
        try
        {
            if (ShieldBridge.TryGetState(out var sb, out _, out _, out var slx, out var sly, out var srx, out var sry))
            { buttons = (ushort)sb; lx = (short)slx; ly = (short)sly; rx = (short)srx; ry = (short)sry; return true; }
        }
        catch { }
        return false;
    }

    void MoveStep()
    {
        if (!GetPad(out var b, out var lx, out var ly, out var rx, out var ry)) { if (aDown) { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); aDown = false; } return; }
        // curseur fluide : mouvement proportionnel au temps écoulé (pas au nombre d'images), zone morte circulaire, courbe douce et lissage du stick
        double dt = Math.Min(0.05, Math.Max(0.001, mvClock.Elapsed.TotalSeconds)); mvClock.Restart();
        double sx = lx / 32768.0, sy = ly / 32768.0, mag = Math.Sqrt(sx * sx + sy * sy), tx = 0, ty = 0;
        if (mag > 0.15)
        {
            double k = Math.Pow(Math.Min(1.0, (mag - 0.15) / 0.85), 1.7) / mag;          // zone morte retirée puis courbe : précis au centre, rapide au bord
            tx = sx * k; ty = sy * k;
        }
        double smooth = Math.Min(1.0, dt * 16);
        svx += (tx - svx) * smooth; svy += (ty - svy) * smooth;
        if (Math.Abs(svx) > 0.004 || Math.Abs(svy) > 0.004)
        {
            double speed = Math.Max(900, SystemParameters.PrimaryScreenWidth * 0.7);          // pixels par seconde au maximum du stick
            if (GetCursorPos(out var p))
            {
                if (!curKnown || Math.Abs(p.X - curX) > 3 || Math.Abs(p.Y - curY) > 3) { curX = p.X; curY = p.Y; curKnown = true; }          // la souris a bougé ailleurs : on repart de sa position
                curX += svx * speed * dt; curY -= svy * speed * dt;
                int nxp = (int)Math.Round(curX), nyp = (int)Math.Round(curY);
                if (nxp != p.X || nyp != p.Y) SetCursorPos(nxp, nyp);
            }
        }
        else curKnown = false;
        bool a = (b & 0x1000) != 0;
        if (a && !aDown) { mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); aDown = true; }
        else if (!a && aDown) { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); aDown = false; }
        if (Math.Abs(ry) > 7000 || (b & 3) != 0)          // stick droit ou croix haut / bas : défilement
        {
            double v = Math.Abs(ry) > 7000 ? ry / 32768.0 * 36 : ((b & 1) != 0 ? 20 : -20);
            scr += v; int w = (int)scr; if (w != 0) { scr -= w; mouse_event(0x0800, 0, 0, w, UIntPtr.Zero); }
        }
    }

    void PollPad()
    {
        if (!IsActive) return;
        if (padSkip > 0) { padSkip--; return; }
        try
        {
            if (!GetPad(out var bts, out _, out _, out _, out _)) { padSkip = 16; padLast = 0; return; }
            ushort pressed = (ushort)(bts & ~padLast);
            padLast = bts;
            if ((pressed & 0x2000) != 0) Close();                                   // B
            if ((pressed & 0x100) != 0) { try { if (wv.CoreWebView2?.CanGoBack == true) wv.CoreWebView2.GoBack(); } catch { } }      // LB
            if ((pressed & 0x200) != 0) { try { if (wv.CoreWebView2?.CanGoForward == true) wv.CoreWebView2.GoForward(); } catch { } } // RB
        }
        catch (DllNotFoundException) { padDead = true; }
        catch { }
    }

    readonly string game, title, exoUrl;

    public AchGuideWindow(Window owner, string game, string title, string exoUrl, string kind = "")
    {
        this.game = game; this.title = title; this.exoUrl = exoUrl;
        Owner = owner;
        Title = "Guide — " + title;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized;
        Background = new SolidColorBrush(Color.FromRgb(0x0b, 0x0f, 0x1e));
        var neon = Color.FromRgb(0x00, 0xf0, 0xff);

        var bar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x20, 0x2d)), Height = 46 };
        var close = new Button { Content = "✕", Width = 46, FontSize = 17, Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(new TextBlock { Text = "🏆 " + title + "  —  " + game, Foreground = new SolidColorBrush(neon), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center });
        void Tab(string label, Func<string> url)
        {
            var b = new Button { Content = label, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 8, 8), Background = new SolidColorBrush(Color.FromRgb(0x24, 0x34, 0x4a)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
            b.Click += (_, _) => Go(url());
            bar.Children.Add(b);
        }
        string Q(string extra) => Uri.EscapeDataString($"{game} \"{title}\" {extra}");
        string Psthc() => "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString($"site:psthc.fr {game} {title}");
        string Start() => kind switch
        {
            "ps" => Psthc(),
            "steam" => "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString($"site:truesteamachievements.com {game} {title}"),
            _ => "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString($"site:trueachievements.com {game} {title}"),
        };
        if (kind == "steam") Tab("💨 TrueSteamAchievements", Start);
        else if (kind != "ps") Tab("🧩 TrueAchievements", Start);
        Tab("📘 PSTHC", Psthc);
        Tab("📖 Guide web", () => "https://www.bing.com/search?setlang=fr&q=" + Q("succès comment débloquer guide"));
        Tab("▶ Vidéo YouTube", () => "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString($"{game} {title} succès trophée guide"));
        string Site(string site, string extra) => "https://www.bing.com/search?setlang=fr&q=" + Uri.EscapeDataString($"site:{site} {game} {title} {extra}");
        Tab("🏆 PSNProfiles", () => Site("psnprofiles.com", "trophy guide"));
        Tab("🎮 PowerPyx", () => Site("powerpyx.com", "trophy guide"));
        Tab("🏅 TrueTrophies", () => Site("truetrophies.com", title));
        Tab("🧩 TrueAchievements", () => Site("trueachievements.com", "achievement guide"));
        Tab("💨 Guides Steam", () => Site("steamcommunity.com", "achievement guide"));
        if (!string.IsNullOrWhiteSpace(exoUrl)) Tab("Page Exophase", () => exoUrl);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(wv, 1);
        grid.Children.Add(bar); grid.Children.Add(wv);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        padTimer.Tick += (_, _) => PollPad();
        moveTimer.Tick += (_, _) => { try { if (IsActive) MoveStep(); } catch { } };
        Closed += (_, _) => { padTimer.Stop(); moveTimer.Stop(); Open = false; try { timeEndPeriod(1); } catch { } if (aDown) { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); aDown = false; } };
        Loaded += async (_, _) =>
        {
            padTimer.Start(); moveTimer.Start(); Open = true;
            try { timeBeginPeriod(1); } catch { }          // horloge Windows à 1 ms : timer régulier, curseur fluide
            ForceFront(); _ = Task.Delay(500).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { if (!IsActive) ForceFront(); })));          // 2e essai : le jeu peut reprendre le focus
            try { SetCursorPos((int)(SystemParameters.PrimaryScreenWidth / 2), (int)(SystemParameters.PrimaryScreenHeight / 2)); } catch { }      // curseur visible au centre
            try
            {
                var folder = Path.Combine(Paths.Data, "webview");
                Directory.CreateDirectory(folder);
                var env = await WebEnv.GetAsync();
                await wv.EnsureCoreWebView2Async(env);
                wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
                wv.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
                wv.CoreWebView2.WebResourceRequested += (_, e) => e.Request.Headers.SetHeader("Accept-Language", "fr-FR,fr;q=0.9");
                Go(Start());          // ouvre d'abord le site adapté à la plateforme du jeu, pour le succès choisi seulement
            }
            catch (Exception ex) { MessageBox.Show(this, "Affichage impossible : " + ex.Message, "Sanctuary"); Close(); }
        };
    }

    void Go(string url) { try { wv.CoreWebView2?.Navigate(url); } catch { } }
}
