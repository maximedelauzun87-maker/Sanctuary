using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public partial class BigPictureWindow
{
    StackPanel contactsFaces; TextBlock contactsSub; TextBlock contactsPlay, contactsOnl;

    /// <summary>Carte « Contacts » en haut à gauche : visages des contacts en ligne, « N en ligne · M en jeu ». Clic (ou F6) : la liste.</summary>
    Border BuildContactsCard()
    {
        contactsFaces = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var title = new TextBlock { Text = "👥  Contacts", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
        contactsSub = new TextBlock { Text = "…", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xC8, 255, 255, 255)), Margin = new Thickness(0, 1, 0, 0), Visibility = Visibility.Collapsed };
        contactsPlay = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(144, 186, 60)), Margin = new Thickness(0, 0, 14, 0) };
        contactsOnl = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(87, 203, 222)) };
        var counts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        counts.Children.Add(contactsPlay); counts.Children.Add(contactsOnl);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(title); texts.Children.Add(counts);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(contactsFaces); row.Children.Add(texts);
        var normalBg = new LinearGradientBrush(Color.FromArgb(0x58, 255, 255, 255), Color.FromArgb(0x1C, 255, 255, 255), 90);
        var normalBorder = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255));
        var card = new Border
        {
            CornerRadius = new CornerRadius(22), Padding = new Thickness(12, 7, 18, 7), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Background = normalBg, BorderBrush = normalBorder, BorderThickness = new Thickness(1), Child = row, ToolTip = "Mes contacts (F6 · LB + RB à la manette)",
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.4 },
        };
        card.MouseEnter += (_, _) => card.BorderBrush = accentBrush;
        card.MouseLeave += (_, _) => card.BorderBrush = normalBorder;
        card.MouseLeftButtonUp += (_, _) => OpenChipContacts();
        RefreshContactsCard();
        return card;
    }

    void RefreshContactsCard()
    {
        try
        {
            if (contactsFaces == null) return;
            var s = main.ContactsSummary();
            contactsPlay.Text = "● " + s.Playing + " en jeu"; contactsOnl.Text = "● " + Math.Max(0, s.Online - s.Playing) + " en ligne";
            contactsFaces.Children.Clear();
            if (s.Faces.Count == 0) { contactsFaces.Visibility = Visibility.Collapsed; return; }
            contactsFaces.Visibility = Visibility.Visible;
            int i = 0;
            foreach (var f in s.Faces)
            {
                var ring = f.Grp == 0 ? Color.FromRgb(144, 186, 60) : Color.FromRgb(87, 203, 222);
                var circle = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(ring), Background = new SolidColorBrush(Color.FromRgb(30, 34, 46)), ClipToBounds = true, Margin = new Thickness(i++ == 0 ? 0 : -12, 0, 0, 0) };
                bool img = false;
                if (!string.IsNullOrEmpty(f.Avatar)) { try { var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(f.Avatar); bi.DecodePixelWidth = 72; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); circle.Child = new Image { Source = bi, Stretch = Stretch.UniformToFill }; img = true; } catch { } }
                if (!img) circle.Child = new TextBlock { Text = (f.Name ?? "?").Substring(0, 1).ToUpperInvariant(), Foreground = new SolidColorBrush(ring), FontWeight = FontWeights.Bold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                circle.Clip = new EllipseGeometry(new Point(18, 18), 16, 16);
                contactsFaces.Children.Add(circle);
            }
        }
        catch { }
    }
}
