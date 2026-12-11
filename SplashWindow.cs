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

    public static void ShowNow()
    {
        try
        {
            if (cur != null) return;
            cur = new SplashWindow();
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
        long left = 1200 - (Environment.TickCount64 - shownAt);
        void Close() { try { s.Close(); } catch { } }
        if (left <= 0) { Close(); return; }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(left) };
        t.Tick += (_, _) => { t.Stop(); Close(); };
        t.Start();
    }

    SplashWindow()
    {
        Width = 520; Height = 300; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = new SolidColorBrush(Color.FromRgb(12, 14, 22));
        var frame = new Border { BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(0), BorderBrush = new LinearGradientBrush(Color.FromRgb(0, 220, 130), Color.FromRgb(124, 92, 255), 45) };
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        try { sp.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/logo.png")), Width = 96, Height = 96, Margin = new Thickness(0, 0, 0, 10) }); } catch { }
        sp.Children.Add(new TextBlock { Text = "SANCTUARY", FontSize = 40, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
            Effect = new DropShadowEffect { Color = Color.FromRgb(124, 92, 255), BlurRadius = 20, ShadowDepth = 0, Opacity = 0.9 } });
        sp.Children.Add(new TextBlock { Text = "Chargement de ta bibliothèque…", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(150, 156, 175)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 18) });
        sp.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 300, Height = 4, Foreground = new SolidColorBrush(Color.FromRgb(124, 92, 255)), Background = new SolidColorBrush(Color.FromRgb(30, 34, 48)), BorderThickness = new Thickness(0) });
        frame.Child = sp; Content = frame;
    }
}
