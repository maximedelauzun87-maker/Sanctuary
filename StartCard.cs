using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Petit cadre Sanctuary au centre de l'écran au démarrage (bureau ou Big Picture). Il ne couvre ni l'accueil ni le Big Picture : ceux-ci n'apparaissent qu'une fois le cadre disparu.</summary>
public static class StartCard
{
    public static bool Active;
    public static Action After;      // appelé quand le cadre a disparu

    public static void Run(string sub, Action then, Action prepare = null, int holdMs = 1300)
    {
        try
        {
            Active = true; After = then;
            var card = new Border
            {
                CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromRgb(10, 12, 20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(124, 92, 255)), BorderThickness = new Thickness(1.5), Margin = new Thickness(24),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(124, 92, 255), BlurRadius = 24, ShadowDepth = 0, Opacity = 0.6 }
            };
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            try { sp.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/logo.png")), Width = 84, Height = 84, Margin = new Thickness(0, 0, 0, 10) }); } catch { }
            sp.Children.Add(new TextBlock { Text = "S A N C T U A R Y", FontSize = 34, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new Border
            {
                Height = 3, Width = 300, Margin = new Thickness(0, 8, 0, 10), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center,
                Background = new LinearGradientBrush(Color.FromRgb(0, 220, 130), Color.FromRgb(124, 92, 255), 0)
            });
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(190, 196, 215)), HorizontalAlignment = HorizontalAlignment.Center });
            card.Child = sp;
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, Topmost = true, ShowActivated = false, Width = 480, Height = 290, Content = card,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            w.Left = (SystemParameters.PrimaryScreenWidth - w.Width) / 2;
            w.Top = (SystemParameters.PrimaryScreenHeight - w.Height) / 2;
            w.Show();
            if (prepare != null) w.Dispatcher.BeginInvoke(new Action(() => { try { prepare(); } catch { } }), DispatcherPriority.Background);      // pendant que le cadre est affiché : la fenêtre suivante se construit, elle n'a plus qu'à s'afficher
            w.UpdateLayout();
            w.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));      // le cadre est dessiné tout de suite, avant que la suite du démarrage ne bloque l'interface
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(holdMs) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
                fade.Completed += (_, _) => Finish(w);
                w.BeginAnimation(UIElement.OpacityProperty, fade);
            };
            bool started = false;
            void Go() { if (started) return; started = true; t.Start(); }
            w.Dispatcher.BeginInvoke(new Action(Go), DispatcherPriority.ApplicationIdle);      // la durée d'affichage ne compte qu'à partir du moment où l'interface est libre : même délai pour le bureau et le Big Picture
            var safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; safety.Tick += (_, _) => { safety.Stop(); Go(); }; safety.Start();
        }
        catch { Active = false; var a = After; After = null; a?.Invoke(); }
    }

    static void Finish(Window w)
    {
        try { w.Close(); } catch { }
        Active = false;
        var a = After; After = null;
        try { a?.Invoke(); } catch { }
    }
}
