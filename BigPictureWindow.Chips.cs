using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

public partial class BigPictureWindow
{
    Border chipContacts, chipCaptures, chipDeals; TextBlock chipDealsTxt;

    Border MakeTopChip(string text, out TextBlock tb)
    {
        tb = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var normalBg = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)); var normalBorder = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        var b = new Border
        {
            CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 10, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = tb,
            Background = normalBg, BorderBrush = normalBorder, BorderThickness = new Thickness(1),          // même style que les pastilles de Big Picture (Rechercher / Filtres)
        };
        b.MouseEnter += (_, _) => { b.Background = new SolidColorBrush(Color.FromArgb(0x58, 255, 255, 255)); b.BorderBrush = accentBrush; };
        b.MouseLeave += (_, _) => { b.Background = normalBg; b.BorderBrush = normalBorder; };
        return b;
    }

    /// <summary>Pastilles en haut à droite, dans le style de Big Picture : 🔔 notifications (F8), 👥 contacts (F6), 📸 captures (F7), 🖥 retour au bureau (F9).</summary>
    void AddTopChips(Panel rightBox)
    {
        chipDeals = MakeTopChip("🔔", out chipDealsTxt);
        chipContacts = MakeTopChip("👥  Contacts", out _);
        chipCaptures = MakeTopChip("📸  Captures", out _);
        var chipDesktop = MakeTopChip("🖥  Bureau", out _);
        chipDeals.ToolTip = "Notifications : promos de ta liste de souhaits (F8)"; chipContacts.ToolTip = "Mes contacts (F6)"; chipCaptures.ToolTip = "Captures (F7)"; chipDesktop.ToolTip = "Retour au bureau (F9)";
        chipDeals.MouseLeftButtonUp += (_, _) => OpenChipDeals();
        chipContacts.MouseLeftButtonUp += (_, _) => OpenChipContacts();
        chipCaptures.MouseLeftButtonUp += (_, _) => OpenChipCaptures();
        chipDesktop.MouseLeftButtonUp += (_, _) => Close();
        rightBox.Children.Add(chipDeals); rightBox.Children.Add(chipContacts); rightBox.Children.Add(chipCaptures); rightBox.Children.Add(chipDesktop);
    }

    void RefreshDealChip()
    {
        try { main.ShowCachedDeals(); int n = main.DealCount; chipDealsTxt.Text = n > 0 ? "🔔 " + n : "🔔"; chipDealsTxt.Foreground = n > 0 ? new SolidColorBrush(Color.FromRgb(0x5B, 0xE3, 0x9A)) : Brushes.White; } catch { }
    }

    void OpenChipContacts() { try { main.TopContacts_Click(chipContacts, null); } catch { } }
    void OpenChipCaptures() { try { main.OpenCapturesOnTop(); } catch { } }
    void OpenChipDeals() { try { RefreshDealChip(); main.TopDeals_Click(chipDeals, null); } catch { } }
}
