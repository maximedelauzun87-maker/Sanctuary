using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static RAWGame.IgdbClient;

namespace RAWGame;

/// <summary>Visionneuse plein format : captures d'écran et vidéos d'un jeu.</summary>
public partial class MediaWindow : Window
{
    readonly List<MediaItem> items;
    int index;
    bool paused;

    public MediaWindow(Window owner, string title, List<MediaItem> items, int start)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        this.items = items;
        index = Math.Clamp(start, 0, Math.Max(0, items.Count - 1));
        Closed += (_, _) => { padTimer.Stop(); StopPlayer(); try { wv?.Dispose(); } catch { } };
        BuildPadHints();
        padTimer.Tick += (_, _) => PollPad();
        padTimer.Start();
        StateChanged += (_, _) => RedrawStage();
        Loaded += (_, _) => { ApplyMode(ForceFull || ((MainWindow)Application.Current.MainWindow).Cfg.MediaFull); Show_(); };
    }

    // ---- manette Xbox : ◀ ▶ (croix / stick) = précédent / suivant, A = lecture / pause, B = fermer
    [StructLayout(LayoutKind.Sequential)] struct XS { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGet(uint user, out XS st);
    readonly DispatcherTimer padTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    ushort padLast; bool padDead;

    int padSeekTick;
    System.Windows.Threading.DispatcherTimer osdTimer;

    void Osd(string text)
    {
        Msg.Text = text;
        osdTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        osdTimer.Stop();
        osdTimer.Tick -= OsdClear; osdTimer.Tick += OsdClear;
        osdTimer.Start();
    }

    void OsdClear(object s, EventArgs e) { osdTimer.Stop(); if (Player.Visibility == Visibility.Visible) Msg.Text = ""; }

    void PollPad()
    {
        if (padDead || !IsActive) return;
        try
        {
            XS st = default; bool found = false;
            for (uint u = 0; u < 4 && !found; u++) found = XGet(u, out st) == 0;
            if (!found) { padLast = 0; return; }
            ushort b = st.Buttons;
            if (st.LX < -14000) b |= 0x4; else if (st.LX > 14000) b |= 0x8;
            if (st.LT > 120) b |= 0x100; if (st.RT > 120) b |= 0x200;
            ushort pressed = (ushort)(b & ~padLast);
            padLast = b;
            if ((pressed & 0x4) != 0 || (pressed & 0x100) != 0) Go(-1);
            if ((pressed & 0x8) != 0 || (pressed & 0x200) != 0) Go(1);
            if ((pressed & 0x1000) != 0) TogglePlay();
            if ((pressed & 0x8000) != 0) Toggle_Mode();      // Y : fenêtre / plein écran
            if ((pressed & 0x2000) != 0) { Close(); return; }

            // vidéo : stick droit ◀ ▶ = reculer / avancer de 10 s, croix ▲ ▼ = volume
            if (Player.Visibility == Visibility.Visible && Player.Source != null)
            {
                if (pressed != 0 && ((pressed & 0x1) != 0 || (pressed & 0x2) != 0))
                {
                    Player.Volume = Math.Clamp(Player.Volume + ((pressed & 0x1) != 0 ? 0.1 : -0.1), 0, 1);
                    Osd($"🔊  {(int)Math.Round(Player.Volume * 100)} %");
                }
                if (Math.Abs((int)st.RX) > 14000 && ++padSeekTick % 4 == 1)
                {
                    int dir = st.RX > 0 ? 1 : -1;
                    try
                    {
                        var t = Player.Position + TimeSpan.FromSeconds(10 * dir);
                        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
                        Player.Position = t;
                        Osd(dir > 0 ? "⏩  +10 s" : "⏪  −10 s");
                    }
                    catch { }
                }
                else if (Math.Abs((int)st.RX) <= 14000) padSeekTick = 0;
            }
        }
        catch (DllNotFoundException) { padDead = true; }
        catch { }
    }

    // ---- aide des commandes de la manette Xbox, en bas de la visionneuse
    readonly List<UIElement> videoHints = new();
    bool hintsVideo;
    void SetHintsVideo(bool video) { hintsVideo = video; foreach (var h in videoHints) h.Visibility = video ? Visibility.Visible : Visibility.Collapsed; }

    void BuildPadHints()
    {
        void Btn(string glyph, Color? color, string label, bool videoOnly = false)
        {
            FrameworkElement icon = color is Color c
                ? new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = glyph, FontSize = 14, FontWeight = FontWeights.Black, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }
                : new Border { MinWidth = 34, Height = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromRgb(70, 76, 92)), BorderBrush = new SolidColorBrush(Color.FromRgb(150, 156, 175)), BorderThickness = new Thickness(1.5),
                    Child = new TextBlock { Text = glyph, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            PadHints.Children.Add(icon);
            var lbl = new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(215, 219, 232)), Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
            PadHints.Children.Add(lbl);
            if (videoOnly) { videoHints.Add(icon); videoHints.Add(lbl); }
        }
        PadHints.Margin = new Thickness(0, 6, 0, 8);
        Btn("◀▶", null, "Précédent / suivant");
        Btn("A", Color.FromRgb(16, 185, 70), "Lecture / pause", true);          // vidéos seulement : pour une image on garde Précédent / suivant, Y et B
        Btn("RS ◀▶", null, "−10 s / +10 s", true);
        Btn("✚ ▲▼", null, "Volume", true);
        Btn("Y", Color.FromRgb(250, 204, 21), "Fenêtre / plein écran");
        Btn("B", Color.FromRgb(239, 68, 68), "Fermer");
        SetHintsVideo(false);
    }

    // ---- fenêtre ou plein écran (le choix est mémorisé ; touche F, bouton ⛶ ou Y à la manette pour basculer)
    bool full;
    public bool ForceFull;        // vidéos : toujours en plein écran

    void ApplyMode(bool on)
    {
        full = on;
        if (on) { WindowStyle = WindowStyle.None; WindowState = WindowState.Normal; WindowState = WindowState.Maximized; }
        else { WindowStyle = WindowStyle.SingleBorderWindow; WindowState = WindowState.Normal; Width = 1100; Height = 720; WindowStartupLocation = WindowStartupLocation.CenterScreen; Left = (SystemParameters.WorkArea.Width - Width) / 2; Top = (SystemParameters.WorkArea.Height - Height) / 2; }
        ModeBtn.Content = on ? "🗗  En fenêtre" : "⛶  Plein écran";
        RedrawStage();
    }

    /// <summary>Après un agrandissement / retour en fenêtre, la surface vidéo reste parfois noire : on force le redessin.</summary>
    void RedrawStage()
    {
        void Do()
        {
            try
            {
                UpdateLayout(); Stage.InvalidateVisual(); Pic.InvalidateVisual();
                if (Player.Visibility == Visibility.Visible) { var p = Player.Position; Player.Position = p; Player.InvalidateVisual(); }
            }
            catch { }
        }
        Dispatcher.BeginInvoke(new Action(Do), DispatcherPriority.Background);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        t.Tick += (_, _) => { t.Stop(); Do(); };
        t.Start();
    }

    void Toggle_Mode()
    {
        ApplyMode(!full);
        var cfg = ((MainWindow)Application.Current.MainWindow).Cfg; cfg.MediaFull = full; cfg.Save();
    }

    void Mode_Click(object sender, RoutedEventArgs e) => Toggle_Mode();

    MediaItem Current => items[index];

    Microsoft.Web.WebView2.Wpf.WebView2 wv;

    void StopPlayer()
    {
        try { Player.Stop(); Player.Source = null; } catch { }
        try
        {
            if (wv != null)
            {
                wv.CoreWebView2?.Navigate("about:blank");     // coupe le son d'une vidéo YouTube en cours
                wv.Visibility = Visibility.Collapsed;
            }
        }
        catch { }
    }

    static string YoutubeId(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:v=|youtu\.be/|/embed/)([\w-]{11})");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Vidéo YouTube : yt-dlp donne l'adresse du fichier, lu directement ; à défaut, lecteur YouTube intégré.</summary>
    async void PlayYoutubeDirect(MediaItem it)
    {
        string direct = null;
        try { direct = await YtDlp.ResolveAsync(it.Url, s => ((MainWindow)Application.Current.MainWindow).LogAdd(s)); } catch { }
        if (it != Current) return;                       // l'utilisateur est déjà passé à autre chose
        if (direct == null) { PlayYoutube(it.Url); return; }
        try
        {
            Pic.Visibility = Visibility.Collapsed;
            Player.Visibility = Visibility.Visible;
            PlayBtn.Visibility = Visibility.Visible;
            Player.Source = new Uri(direct);
            Player.Play();
        }
        catch { PlayYoutube(it.Url); }
    }

    /// <summary>Lit la vidéo YouTube dans la fenêtre (WebView2), sans ouvrir le navigateur.</summary>
    async void PlayYoutube(string url)
    {
        var shown = Current;
        var id = YoutubeId(url);
        if (id == null) { Msg.Text = "Adresse YouTube non reconnue."; return; }
        Msg.Text = "Chargement de la vidéo…";
        try
        {
            if (wv == null)
            {
                wv = new Microsoft.Web.WebView2.Wpf.WebView2 { Visibility = Visibility.Collapsed, DefaultBackgroundColor = System.Drawing.Color.Black };
                Stage.Children.Insert(Stage.Children.Count - 1, wv);        // sous le message
                var folder = System.IO.Path.Combine(Paths.Data, "webview");
                System.IO.Directory.CreateDirectory(folder);
                var env = await WebEnv.GetAsync();
                await wv.EnsureCoreWebView2Async(env);
            }
            if (shown != Current) return;
            Pic.Visibility = Visibility.Collapsed;
            wv.Visibility = Visibility.Visible;
            YoutubePlayer.Play(wv.CoreWebView2, id);        // la vidéo seule, sans erreur 153
            Msg.Text = "";
        }
        catch (Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            Msg.Text = "WebView2 est absent de Windows : installez « Microsoft Edge WebView2 Runtime », ou utilisez VLC / le navigateur.";
        }
        catch (Exception ex) { Msg.Text = "Lecture impossible : " + ex.Message; }
    }

    void Show_()
    {
        if (items.Count == 0) return;
        StopPlayer();
        var it = Current;
        Caption.Text = $"{index + 1} / {items.Count}  ·  {(it.IsVideo ? "Vidéo : " : "")}{it.Title}";
        Msg.Text = "Chargement…";
        paused = false;
        PlayBtn.Content = "⏸  Pause";
        bool yt = IgdbClient.IsYoutube(it.Url);
        PlayBtn.Visibility = it.IsVideo && !yt ? Visibility.Visible : Visibility.Collapsed;
        SetHintsVideo(it.IsVideo);
        if (yt)
        {
            Player.Visibility = Visibility.Collapsed;
            Pic.Visibility = Visibility.Visible;
            SetPic(it.Thumb, 1280, false);
            Msg.Text = "Préparation de la vidéo…";
            PlayYoutubeDirect(it);
        }
        else if (it.IsVideo)
        {
            Pic.Visibility = Visibility.Visible;
            SetPic(it.Thumb, 1280, false);
            Player.Visibility = Visibility.Visible;
            try
            {
                Player.Source = new Uri(it.Url);
                Player.Play();
            }
            catch (Exception ex) { Msg.Text = "Lecture impossible : " + ex.Message; }
        }
        else
        {
            Player.Visibility = Visibility.Collapsed;
            Pic.Visibility = Visibility.Visible;
            Pic.Source = null;
            SetPic(it.Url, 1600, true);
        }
    }

    async void SetPic(string url, int width, bool message)
    {
        var shown = Current;
        try
        {
            var bs = await ((MainWindow)Application.Current.MainWindow).Covers.ThumbAsync(url, width);
            if (shown != Current) return;     // l'utilisateur est déjà passé à l'élément suivant
            if (bs != null) { Pic.Source = bs; if (message) Msg.Text = ""; }
            else if (message) Msg.Text = "Image indisponible.";
        }
        catch { if (message && shown == Current) Msg.Text = "Image indisponible."; }
    }

    public static BitmapImage Thumb(string url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelWidth = width;
            bi.UriSource = new Uri(CoverService.Hires(url, width));
            bi.EndInit();
            return bi;
        }
        catch { return null; }
    }

    void Player_Opened(object sender, RoutedEventArgs e)
    {
        try { if (!paused) Player.Play(); } catch { }        // démarre toute seule
        Msg.Text = "";
        Pic.Visibility = Visibility.Collapsed;
    }

    void Player_Failed(object sender, ExceptionRoutedEventArgs e)
    {
        Player.Visibility = Visibility.Collapsed;
        if (items.Count > 0 && IgdbClient.IsYoutube(Current.Url) && wv == null) { PlayYoutube(Current.Url); return; }      // le fichier direct n'a pas pu être lu : lecteur YouTube intégré
        Msg.Text = "Cette vidéo ne peut pas être lue ici.\nPassez à l'élément suivant (◀ ▶).";
    }

    void Player_Ended(object sender, RoutedEventArgs e)
    {
        Player.Position = TimeSpan.Zero;
        Player.Pause();
        paused = true;
        PlayBtn.Content = "▶  Lire";
    }

    void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

    void TogglePlay()
    {
        if (!Current.IsVideo) return;
        if (paused) { Player.Play(); PlayBtn.Content = "⏸  Pause"; }
        else { Player.Pause(); PlayBtn.Content = "▶  Lire"; }
        paused = !paused;
    }

    void Go(int delta)
    {
        if (items.Count == 0) return;
        index = (index + delta + items.Count) % items.Count;
        Show_();
    }

    void Prev_Click(object sender, RoutedEventArgs e) => Go(-1);
    void Next_Click(object sender, RoutedEventArgs e) => Go(1);
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: Go(-1); break;
            case Key.Right: Go(1); break;
            case Key.Space: TogglePlay(); break;
            case Key.F: case Key.F11: Toggle_Mode(); break;
            case Key.Escape: Close(); break;
        }
    }
}
