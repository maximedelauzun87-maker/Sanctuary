using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Petit cadre Sanctuary centré au lancement (mode bureau et Big Picture), refermé dès que la fenêtre principale est prête.</summary>
public sealed class SplashWindow : Window
{
    static SplashWindow cur; static long shownAt;
    /// <summary>Appelé dès que le chargement est fini : met la fenêtre principale à l'écran, derrière le cadre, qui reste encore un instant pour qu'elle se dessine.</summary>
    public static Action AfterClose;
    /// <summary>Appelé au début du fondu de sortie : lance l'animation d'apparition de l'accueil.</summary>
    public static Action BeforeFade;

    public static void ShowNow(bool big = false)
    {
        try
        {
            if (cur != null) return;
            cur = new SplashWindow(big);
            cur.Show();
            shownAt = Environment.TickCount64;
            cur.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);      // dessiné tout de suite, avant le chargement
            var safe = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; safe.Tick += (_, _) => { safe.Stop(); CloseWhenReady(); }; safe.Start();      // filet de sécurité
        }
        catch { cur = null; }
    }

    /// <summary>Referme le cadre (affiché au moins 1,2 s pour ne pas clignoter).</summary>
    public static void CloseWhenReady()
    {
        var s = cur; if (s == null) return; cur = null;
        long hold = 900;
        long left = Math.Max(1200 - (Environment.TickCount64 - shownAt), hold);      // le cadre reste seul à l'écran pendant que l'accueil se dessine hors de l'écran
        void Close()
        {
            try
            {
                var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn } };
                fade.Completed += (_, _) => { try { s.Close(); } catch { } Reveal2s(); };
                s.BeginAnimation(OpacityProperty, fade);
            }
            catch { try { s.Close(); } catch { } Reveal2s(); }
        }
        void Reveal2s()      // le cadre a disparu : l'accueil, déjà chargé hors de l'écran, s'affiche 2 s plus tard
        {
            var a = AfterClose; AfterClose = null; if (a == null) return;
            var w = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            w.Tick += (_, _) => { w.Stop(); try { a(); } catch { } };
            w.Start();
        }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(left) };
        t.Tick += (_, _) => { t.Stop(); Close(); };
        t.Start();
    }

    SplashWindow(bool big)
    {
        AllowsTransparency = true;      // pour le fondu de sortie
        Width = big ? 640 : 520; Height = big ? 260 : 300; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = big ? new SolidColorBrush(Color.FromRgb(5, 8, 18)) : Brushes.Transparent;      // bureau : style Playnite, logo seul sur fond transparent
        var frame = new Border { BorderThickness = new Thickness(big ? 1.5 : 0), CornerRadius = new CornerRadius(0), BorderBrush = big ? new LinearGradientBrush(Color.FromRgb(0, 190, 255), Color.FromRgb(255, 90, 160), 20) : new LinearGradientBrush(Color.FromRgb(0, 220, 130), Color.FromRgb(124, 92, 255), 45) };
        var sp = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        try { sp.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/logo.png")), Width = big ? 72 : 150, Height = big ? 72 : 150, Margin = new Thickness(0, 0, 0, 10) }); } catch { }
        sp.Children.Add(new TextBlock { Text = big ? "S A N C T U A R Y" : "SANCTUARY", FontSize = big ? 34 : 46, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
            Effect = new DropShadowEffect { Color = big ? Color.FromRgb(0, 190, 255) : Color.FromRgb(124, 92, 255), BlurRadius = 20, ShadowDepth = 0, Opacity = 0.9 } });
        if (big)
        {
            sp.Children.Add(new TextBlock { Text = big ? "BIG PICTURE  ·  mode manette" : "Chargement de ta bibliothèque…", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(150, 156, 175)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 18) });
            sp.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 300, Height = 4, Foreground = new SolidColorBrush(big ? Color.FromRgb(0, 190, 255) : Color.FromRgb(124, 92, 255)), Background = new SolidColorBrush(Color.FromRgb(30, 34, 48)), BorderThickness = new Thickness(0) });
        }
        frame.Child = sp; Content = frame;
    }
}
