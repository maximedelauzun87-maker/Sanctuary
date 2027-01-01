using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

public partial class BigPictureWindow
{
    Border chipContacts, chipCaptures, chipDeals, chipDesktop; int chipIx; TextBlock chipDealsTxt;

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
        chipMenu = MakeTopChip("☰", out _);
        chipMenu.ToolTip = "Menu (F5)";
        chipMenu.MouseLeftButtonUp += (_, _) => ToggleMenuPanel();
        rightBox.Children.Add(chipMenu);
        chipCaptures = MakeTopChip("📸", out _);
        chipCaptures.ToolTip = "Captures (F7)";
        chipCaptures.MouseLeftButtonUp += (_, _) => OpenChipCaptures();
        rightBox.Children.Add(chipCaptures);
    }

    void RefreshDealChip()
    {
        try { main.ShowCachedDeals(); int n = main.DealCount; chipDealsTxt.Text = n > 0 ? "🔔 " + n : "🔔"; chipDealsTxt.Foreground = Brushes.White; } catch { }
    }

    void OpenChipContacts() { try { ToggleContactsPanel(); } catch { } }
    void OpenChipCaptures() { try { ToggleCapturesPanel(); } catch { } }
    void OpenChipDeals() { try { RefreshDealChip(); main.TopDeals_Click(chipDeals, null); } catch { } }

    // ----- manette / clavier : zone 4 = pastilles du coin (Haut depuis les catégories ; ◀ ▶ pour choisir, A pour ouvrir, B pour revenir)
    List<Border> TopPadChips() => new[] { chipContacts, chipMenu, chipCaptures }.Where(x => x != null).ToList();

    void ApplyChipFocus()
    {
        var l = TopPadChips();
        for (int i = 0; i < l.Count; i++)
        {
            bool on = zone == 4 && i == chipIx;
            bool card = ReferenceEquals(l[i], chipContacts);
            l[i].BorderBrush = on ? FocusBrush : new SolidColorBrush(Color.FromArgb(card ? (byte)0x38 : (byte)0x30, 255, 255, 255));
            l[i].BorderThickness = new Thickness(on ? 3 : 1);
        }
    }

    void ActivateTopChip()
    {
        var l = TopPadChips(); if (chipIx < 0 || chipIx >= l.Count) return;
        var c = l[chipIx];
        if (ReferenceEquals(c, chipContacts)) OpenChipContacts();
        else if (ReferenceEquals(c, chipMenu)) ToggleMenuPanel();
        else if (ReferenceEquals(c, chipCaptures)) OpenChipCaptures();
    }
}
