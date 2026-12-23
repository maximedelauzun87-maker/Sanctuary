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
        tb = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = tb,
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 27, 33, 46)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1),
        };
        var bg = b.Background;
        b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(0xF2, 48, 58, 80));
        b.MouseLeave += (_, _) => b.Background = bg;
        return b;
    }

    /// <summary>Mêmes vignettes que la barre du bureau (Mes contacts, Captures, Bons plans), en haut à droite : à la souris, ou au clavier F6 / F7 / F8.</summary>
    void AddTopChips(Panel rightBox)
    {
        chipContacts = MakeTopChip("👥  Mes contacts  ▾", out _);
        chipCaptures = MakeTopChip("📸  Captures", out _);
        chipDeals = MakeTopChip("🔔", out chipDealsTxt);
        chipContacts.MouseLeftButtonUp += (_, _) => OpenChipContacts();
        chipCaptures.MouseLeftButtonUp += (_, _) => OpenChipCaptures();
        chipDeals.MouseLeftButtonUp += (_, _) => OpenChipDeals();
        rightBox.Children.Add(chipContacts); rightBox.Children.Add(chipCaptures); rightBox.Children.Add(chipDeals);
    }

    void RefreshDealChip()
    {
        try { main.ShowCachedDeals(); int n = main.DealCount; chipDealsTxt.Text = n > 0 ? "🔔 " + n : "🔔"; chipDealsTxt.Foreground = n > 0 ? new SolidColorBrush(Color.FromRgb(0x5B, 0xE3, 0x9A)) : Brushes.White; } catch { }
    }

    void OpenChipContacts() { try { main.TopContacts_Click(chipContacts, null); } catch { } }
    void OpenChipCaptures() { try { main.OpenCapturesOnTop(); } catch { } }
    void OpenChipDeals() { try { RefreshDealChip(); main.TopDeals_Click(chipDeals, null); } catch { } }
}
