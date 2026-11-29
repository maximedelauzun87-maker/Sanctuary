using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Toutes les fenêtres de Sanctuary (fiches, connexions, installations…) peuvent être agrandies et réduites.</summary>
public partial class MainWindow
{
    static bool resizableDone;

    static void MakeWindowsResizable()
    {
        if (resizableDone) return; resizableDone = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            try
            {
                if (s is not Window w) return;
                if (w.GetType().Name is "ContactToast" or "BigPictureWindow") return;        // pastille de notification ; le Big Picture gère déjà sa taille
                if (w.WindowStyle == WindowStyle.None) return;                                // fenêtres sans cadre (fiche, visionneuses) : un cadre blanc apparaîtrait
                if (w is MainWindow) return;                                                   // la fenêtre principale a son propre plein écran
                if (string.IsNullOrWhiteSpace(w.Title) || w.Title == "Sanctuary") return;      // fenêtres techniques / sans titre : jamais touchées
                if (!w.ShowInTaskbar && w.Owner == null) return;
                if (w.ActualWidth < 200 || w.ActualHeight < 100) return;                       // fenêtres minuscules (relais, pastilles) : jamais touchées
                if (w.AllowsTransparency) return;                                              // overlay, pastilles : fenêtres sans cadre
                if (w.Topmost && !w.ShowInTaskbar) return;
                if (w.ResizeMode == ResizeMode.NoResize || w.ResizeMode == ResizeMode.CanMinimize)
                {
                    // fenêtre qui s'adaptait à son contenu : on fige sa taille actuelle pour pouvoir la redimensionner
                    if (w.SizeToContent != SizeToContent.Manual)
                    {
                        double ww = w.ActualWidth, hh = w.ActualHeight;
                        w.SizeToContent = SizeToContent.Manual;
                        if (ww > 0) w.Width = ww; if (hh > 0) w.Height = hh;
                    }
                    if (w.MinWidth <= 0) w.MinWidth = Math.Min(360, w.ActualWidth);
                    if (w.MinHeight <= 0) w.MinHeight = Math.Min(200, w.ActualHeight);
                    w.ResizeMode = ResizeMode.CanResize;
                }
                if (w is not MainWindow && w.WindowStyle == WindowStyle.SingleBorderWindow && w.ResizeMode == ResizeMode.CanResize) AttachFullscreen(w);
            }
            catch { }
        }));
    }

    /// <summary>Agrandir une fenêtre de Sanctuary = vrai plein écran (sans cadre, par-dessus la barre des tâches). Échap ou le bouton ❐ en haut à droite la restaure.</summary>
    static void AttachFullscreen(Window w)
    {
        Rect restore = Rect.Empty; bool full = false;
        Adorner btn = null; UIElement host = null;
        void Exit()
        {
            if (!full) return;
            full = false;
            try
            {
                if (btn != null && host != null) AdornerLayer.GetAdornerLayer(host)?.Remove(btn);
                btn = null;
                w.WindowStyle = WindowStyle.SingleBorderWindow; w.ResizeMode = ResizeMode.CanResize;
                w.WindowState = WindowState.Normal;
                if (!restore.IsEmpty) { w.Left = restore.Left; w.Top = restore.Top; w.Width = restore.Width; w.Height = restore.Height; }
            }
            catch { }
        }
        w.StateChanged += (_, _) =>
        {
            try
            {
                if (w.WindowState != WindowState.Maximized || full) return;
                restore = w.RestoreBounds; full = true;
                var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
                var r = System.Windows.Forms.Screen.FromHandle(h).Bounds;
                var d = VisualTreeHelper.GetDpi(w);
                w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.WindowState = WindowState.Normal;
                w.Left = r.Left / d.DpiScaleX; w.Top = r.Top / d.DpiScaleY; w.Width = r.Width / d.DpiScaleX; w.Height = r.Height / d.DpiScaleY;
                host = w.Content as UIElement;
                var layer = host != null ? AdornerLayer.GetAdornerLayer(host) : null;
                if (layer != null) { btn = new RestoreAdorner(host, Exit); layer.Add(btn); }
            }
            catch { }
        };
        w.PreviewKeyDown += (_, e) => { if (full && e.Key == Key.Escape) { Exit(); e.Handled = true; } };
    }

    sealed class RestoreAdorner : Adorner
    {
        readonly Button b;
        public RestoreAdorner(UIElement el, Action exit) : base(el)
        {
            b = new Button { Content = "❐", Width = 36, Height = 30, FontSize = 15, Cursor = Cursors.Hand, ToolTip = "Quitter le plein écran (Échap)", Opacity = 0.75,
                             Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x24, 0x30)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            b.Click += (_, _) => exit();
            AddVisualChild(b);
        }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int i) => b;
        protected override Size MeasureOverride(Size c) { b.Measure(new Size(36, 30)); return c; }
        protected override Size ArrangeOverride(Size f) { b.Arrange(new Rect(Math.Max(0, f.Width - 40), 4, 36, 30)); return f; }
    }
}
