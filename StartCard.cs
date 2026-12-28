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
    public static long Since;          // heure (TickCount64) du dernier affichage du cadre : sert à détecter un cadre « bloqué »
    /// <summary>Le cadre est affiché depuis moins de 8 s ; au-delà il est considéré comme bloqué et remis à zéro (le Big Picture ne doit jamais rester impossible à ouvrir).</summary>
    public static bool Busy { get { if (Active && Environment.TickCount64 - Since > 8000) Active = false; return Active; } }
    static Action go;
    /// <summary>La fenêtre suivante est construite : le décompte d'affichage du cadre démarre.</summary>
    public static void Begin() { try { go?.Invoke(); } catch { } }
    public static Action After;      // appelé quand le cadre a disparu

    public static void Run(string sub, Action then, Action prepare = null, int holdMs = 1300)
    {
        try
        {
            Active = true; Since = Environment.TickCount64; After = then;
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(10, 12, 20)),      // cadre plein, sans transparence ni ombre
                BorderBrush = new SolidColorBrush(Color.FromRgb(124, 92, 255)), BorderThickness = new Thickness(2)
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
                WindowStyle = WindowStyle.None, Background = new SolidColorBrush(Color.FromRgb(10, 12, 20)), ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, Topmost = true, ShowActivated = false, Width = 440, Height = 250, Content = card,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            w.Left = (SystemParameters.PrimaryScreenWidth - w.Width) / 2;
            w.Top = (SystemParameters.PrimaryScreenHeight - w.Height) / 2;
            w.Show();
            w.UpdateLayout();
            w.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));      // le cadre est dessiné tout de suite, avant que la suite du démarrage ne bloque l'interface
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(holdMs) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                Finish(w);
            };
            bool started = false;
            void Go() { if (started) return; started = true; t.Start(); }
            go = Go;      // la durée d'affichage ne compte qu'à partir de Begin() (fin de la construction de la fenêtre suivante) : même délai visible pour le bureau et le Big Picture
            if (prepare != null) w.Dispatcher.BeginInvoke(new Action(() => { try { prepare(); } catch { } Go(); }), DispatcherPriority.Background);
            var safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; safety.Tick += (_, _) => { safety.Stop(); Go(); }; safety.Start();
        }
        catch { Active = false; var a = After; After = null; a?.Invoke(); }
    }

    public const int GapMs = 1000;      // pause entre la disparition du cadre et l'affichage de l'accueil / du Big Picture

    static void Finish(Window w)
    {
        try { w.Close(); } catch { }
        var d = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GapMs) };
        d.Tick += (_, _) =>
        {
            d.Stop();
            Active = false;
            var a = After; After = null;
            try { a?.Invoke(); } catch { }
        };
        d.Start();
    }
}
