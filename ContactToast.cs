using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Notification façon Steam : petite fenêtre en bas à droite (avatar, pseudo, « joue à … »), sans prendre le focus, disparaît seule.</summary>
static class ContactToast
{
    static readonly List<Window> open = new();

    public static void Show(string who, string game, string avatarUrl)
    {
        if (open.Count >= 2) return;          // jamais plus de deux notifications à l'écran
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var wa = SystemParameters.WorkArea;
                var img = new Image { Width = 56, Height = 56, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 12, 0) };
                if (!string.IsNullOrEmpty(avatarUrl)) { try { img.Source = new BitmapImage(new Uri(avatarUrl)); } catch { } }
                var avatar = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0), Background = new SolidColorBrush(Color.FromRgb(0x2a, 0x33, 0x44)), Child = img };
                img.Margin = new Thickness(0);
                var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                txt.Children.Add(new TextBlock { Text = who, Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 230 });
                txt.Children.Add(new TextBlock { Text = "joue à", Foreground = new SolidColorBrush(Color.FromRgb(0x9a, 0xa5, 0xb8)), FontSize = 12 });
                txt.Children.Add(new TextBlock { Text = game, Foreground = new SolidColorBrush(Color.FromRgb(0x8b, 0xd1, 0x5c)), FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 230 });
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(avatar); row.Children.Add(txt);
                var card = new Border { Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1d, 0x25)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3d, 0x4b, 0x5e)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = row };
                var w = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true, ShowActivated = false,
                    SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Content = card, Focusable = false, Opacity = 0
                };
                w.MouseLeftButtonDown += (_, _) => Close(w);
                w.Loaded += (_, _) =>
                {
                    w.Left = wa.Left + (wa.Width - w.ActualWidth) / 2;      // au milieu, en bas
                    w.Top = wa.Bottom - (w.ActualHeight + 8) * (open.Count) - 6;
                    w.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
                };
                open.Add(w);
                w.Closed += (_, _) => open.Remove(w);
                w.Show();
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                t.Tick += (_, _) => { t.Stop(); Close(w); };
                t.Start();
            }
            catch { }
        }));
    }

    static void Close(Window w) { try { w.Close(); } catch { } }
}
