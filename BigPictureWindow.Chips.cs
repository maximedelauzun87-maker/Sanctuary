using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

public partial class BigPictureWindow
{
    Border chipContacts, chipCaptures, chipDeals; TextBlock chipDealsTxt;

    /// <summary>Bouton rond compact (icône seule, le nombre se glisse à côté) : tient dans le coin sans passer sous la barre des plateformes.</summary>
    Border MakeTopChip(string text, out TextBlock tb)
    {
        tb = new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var normalBg = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)); var normalBorder = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        var b = new Border
        {
            MinWidth = 40, Height = 40, CornerRadius = new CornerRadius(20), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = tb,
            Background = normalBg, BorderBrush = normalBorder, BorderThickness = new Thickness(1),
        };
        b.MouseEnter += (_, _) => { b.Background = new SolidColorBrush(Color.FromArgb(0x58, 255, 255, 255)); b.BorderBrush = accentBrush; };
        b.MouseLeave += (_, _) => { b.Background = normalBg; b.BorderBrush = normalBorder; };
        return b;
    }

    /// <summary>Boutons ronds en haut à droite : 🔔 notifications (F8), 📸 captures (F7), 🖥 retour au bureau (F9). Les contacts ont leur carte en haut à gauche (F6).</summary>
    void AddTopChips(Panel rightBox)
    {
        chipDeals = MakeTopChip("🔔", out chipDealsTxt);
        chipCaptures = MakeTopChip("📸", out _);
        var chipDesktop = MakeTopChip("🖥", out _);
        chipDeals.ToolTip = "Notifications : promos de ta liste de souhaits (F8)"; chipCaptures.ToolTip = "Captures (F7)"; chipDesktop.ToolTip = "Retour au bureau (F9)";
        chipDeals.MouseLeftButtonUp += (_, _) => OpenChipDeals();
        chipCaptures.MouseLeftButtonUp += (_, _) => OpenChipCaptures();
        chipDesktop.MouseLeftButtonUp += (_, _) => Close();
        rightBox.Children.Add(chipDeals); rightBox.Children.Add(chipCaptures); rightBox.Children.Add(chipDesktop);
    }

    void RefreshDealChip()
    {
        try { main.ShowCachedDeals(); int n = main.DealCount; chipDealsTxt.Text = n > 0 ? "🔔 " + n : "🔔"; chipDealsTxt.Foreground = n > 0 ? new SolidColorBrush(Color.FromRgb(0x5B, 0xE3, 0x9A)) : Brushes.White; } catch { }
    }

    void OpenChipContacts() { try { main.TopContacts_Click(chipContacts, null); } catch { } }
    void OpenChipCaptures() { try { main.OpenCapturesOnTop(); } catch { } }
    void OpenChipDeals() { try { RefreshDealChip(); main.TopDeals_Click(chipDeals, null); } catch { } }
}
