using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Grande vignette de l'Accueil (icône, titre, sous-titre) ; un clic lance l'action.</summary>
    Border HomeTile(string icon, string title, string sub, Color c1, Color c2, Action click, double width = 230)
    {
        var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        st.Children.Add(new TextBlock { Text = icon, FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center });
        st.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        st.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(220, 224, 236)), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var b = new Border
        {
            Width = width, CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 16, 18, 16), Cursor = Cursors.Hand, Child = st,
            Background = new LinearGradientBrush(c1, c2, 45), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = c1, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.4 },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.88;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonUp += (_, _) => { try { click(); } catch { } };
        return b;
    }

    /// <summary>Accueil : « Mes contacts » à gauche de l'horloge, « Big Picture » à droite, « Captures » au centre sous « Reprendre ».</summary>
    void AddHomeTiles(StackPanel center)
    {
        var contacts = HomeTile("👥", "Mes contacts", "Qui joue à quoi,\net leurs succès", Color.FromRgb(38, 96, 190), Color.FromRgb(26, 62, 130), null);
        contacts.MouseLeftButtonUp += (_, _) => { try { TopContacts_Click(contacts, null); } catch { } };
        var big = HomeTile("🎮", "Big Picture", "Mode salon à la manette\n(Vue + Menu)", Color.FromRgb(124, 92, 255), Color.FromRgb(86, 60, 200), () => BigPicture_Click(null, null));
        contacts.HorizontalAlignment = HorizontalAlignment.Left; contacts.VerticalAlignment = VerticalAlignment.Top; contacts.Margin = new Thickness(40, 70, 0, 0);
        big.HorizontalAlignment = HorizontalAlignment.Right; big.VerticalAlignment = VerticalAlignment.Top; big.Margin = new Thickness(0, 70, 40, 0);
        PageHome.Children.Add(contacts); PageHome.Children.Add(big);
        var caps = HomeTile("📸", "Captures", "Mes captures d'écran de jeux", Color.FromRgb(214, 110, 56), Color.FromRgb(160, 74, 32), () => Captures_Click(null, null), 260);
        caps.Margin = new Thickness(0, 16, 0, 0); caps.Padding = new Thickness(14, 8, 14, 8);
        center.Children.Add(caps);
    }
}
