using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Input;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Courte intro à l'ouverture de Sanctuary (environ 1,8 s) ; un clic ou une touche la passe.</summary>
    void ShowAppIntro()
    {
        try
        {
            if (Content is not Grid host) return;
            var ov = new Grid { Background = new SolidColorBrush(Color.FromRgb(8, 10, 16)) };
            Panel.SetZIndex(ov, 1000);
            Grid.SetRowSpan(ov, 99); Grid.SetColumnSpan(ov, 99);
            var glow = new System.Windows.Shapes.Ellipse { Width = 700, Height = 700, Opacity = 0,
                Fill = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xB0, 124, 92, 255), 0), new(Color.FromArgb(0x40, 40, 160, 255), 0.5), new(Color.FromArgb(0, 0, 0, 0), 1) }) };
            ov.Children.Add(glow);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Image logo = null;
            try { logo = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/logo.png")), Width = 110, Height = 110, Margin = new Thickness(0, 0, 0, 14), Opacity = 0 }; sp.Children.Add(logo); } catch { }
            var letters = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var tbs = new List<TextBlock>();
            foreach (var ch in "SANCTUARY")
            {
                var t = new TextBlock { Text = ch.ToString(), FontSize = 78, FontWeight = FontWeights.Black, Foreground = Brushes.White, Margin = new Thickness(4, 0, 4, 0), Opacity = 0,
                    RenderTransform = new TranslateTransform(0, 30), Effect = new DropShadowEffect { Color = Color.FromRgb(124, 92, 255), BlurRadius = 24, ShadowDepth = 0, Opacity = 0.9 } };
                tbs.Add(t); letters.Children.Add(t);
            }
            var bar = new Border { Height = 4, Width = 0, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(2),
                Background = new LinearGradientBrush(Color.FromRgb(0, 220, 130), Color.FromRgb(124, 92, 255), 0) };
            sp.Children.Add(letters); sp.Children.Add(bar);
            ov.Children.Add(sp);
            host.Children.Add(ov);

            bool done = false;
            void End()
            {
                if (done) return; done = true;
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
                fade.Completed += (_, _) => { try { host.Children.Remove(ov); } catch { } };
                ov.BeginAnimation(OpacityProperty, fade);
                ov.IsHitTestVisible = false;
            }
            ov.MouseDown += (_, _) => End();
            KeyEventHandler kh = null; kh = (_, _) => { PreviewKeyDown -= kh; End(); };
            PreviewKeyDown += kh;

            void A(DependencyObject target, DependencyProperty prop, double from, double to, double begin, double dur)
            {
                var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(dur)) { BeginTime = TimeSpan.FromMilliseconds(begin), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                if (target is Animatable an) an.BeginAnimation(prop, a); else if (target is UIElement ue) ue.BeginAnimation(prop, a);
            }
            A(glow, OpacityProperty, 0, 1, 0, 450);
            A(glow, WidthProperty, 400, 800, 0, 1500); A(glow, HeightProperty, 400, 800, 0, 1500);
            if (logo != null) A(logo, OpacityProperty, 0, 1, 50, 350);
            for (int i = 0; i < tbs.Count; i++)
            {
                A(tbs[i], OpacityProperty, 0, 1, 150 + i * 50, 250);
                ((TranslateTransform)tbs[i].RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(30, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(150 + i * 50), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            A(bar, WidthProperty, 0, 520, 500, 450);
            var t0 = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1700) };
            t0.Tick += (_, _) => { t0.Stop(); End(); };
            t0.Start();
        }
        catch { }
    }
}
