using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

public partial class BigPictureWindow
{
    Border menuPop, chipMenu; StackPanel menuRows; bool menuOn; int mIx; ushort mLastNav;
    readonly List<(Border Row, TextBlock Txt, Func<string> Label, Action Run)> menuItems = new();

    /// <summary>Menu latéral façon Steam Deck (pastille ☰ en haut à droite, ou F5) : ▲▼ choisir, A valider, B fermer.</summary>
    void ToggleMenuPanel()
    {
        if (menuOn) { CloseMenuPanel(); return; }
        if (fRootGrid == null) return;
        if (menuPop == null)
        {
            menuRows = new StackPanel();
            menuPop = new Border
            {
                Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Width = 440,
                CornerRadius = new CornerRadius(0, 22, 22, 0), Padding = new Thickness(28, 34, 24, 24),
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(0, 0, 1, 0),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.6 },
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = menuRows },
            };
            Panel.SetZIndex(menuPop, 75);
            fRootGrid.Children.Add(menuPop);
        }
        FillMenu();
        menuPop.Visibility = Visibility.Visible; menuOn = true; mIx = 0; MenuFocus();
        BigSound.Move();
    }

    void CloseMenuPanel() { menuOn = false; if (menuPop != null) menuPop.Visibility = Visibility.Collapsed; BigSound.Move(); }

    int RecentTabIx() { foreach (var i in ViewTabs()) if (tabs[i].Name == "Récents") return i; return 0; }
    int AllTabIx() { foreach (var i in ViewTabs()) if (tabs[i].Name == "Tous") return i; return 0; }

    void FillMenu()
    {
        menuRows.Children.Clear(); menuItems.Clear();
        menuRows.Children.Add(new TextBlock { Text = "☰  Menu", FontSize = 26, FontWeight = FontWeights.Black, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 18) });
        void Add(Func<string> label, Action run)
        {
            var tb = new TextBlock { Text = label(), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var row = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)), Cursor = Cursors.Hand, Child = tb };
            Action go = () => { CloseMenuPanel(); run(); };
            row.MouseLeftButtonUp += (_, _) => go();
            menuRows.Children.Add(row); menuItems.Add((row, tb, label, go));
        }
        Add(() => "🏠  Accueil : jeux récents", () => SelectTab(RecentTabIx(), false, true));
        Add(() => "📚  Toute la bibliothèque", () => SelectTab(AllTabIx(), false, true));
        if (CanEntry()) Add(() => bgGroup == "pc" ? "🕹  Passer aux jeux émulés" : "🖥  Passer aux jeux PC", ToggleGroup);
        foreach (var ti in ViewTabs()) { int tix = ti; Add(() => "      " + tabs[tix].Name + (tix == tab ? "  ✓" : ""), () => SelectTab(tix, false, true)); }
        Add(() => "🔎  Rechercher", ToggleSearch);
        Add(() => "⚙  Filtres", ToggleFilter);
        Add(() => "👥  Contacts", ToggleContactsPanel);
        Add(() => "📸  Captures", ToggleCapturesPanel);
        Add(() => "🎮  Style Steam Deck : " + (main.Cfg.BigDeck ? "activé" : "désactivé"), ToggleDeck);
        Add(() => "⏻  Quitter Big Picture", () => Close());
        menuRows.Children.Add(new TextBlock { Text = "▲▼ choisir    A : valider    B : fermer", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), Margin = new Thickness(4, 18, 0, 0) });
    }

    void MenuFocus()
    {
        for (int i = 0; i < menuItems.Count; i++)
        {
            bool on = menuOn && i == mIx;
            menuItems[i].Row.BorderBrush = on ? FocusBrush : Brushes.Transparent;
            menuItems[i].Row.Background = new SolidColorBrush(Color.FromArgb(on ? (byte)0x40 : (byte)0x1C, 255, 255, 255));
            if (on) menuItems[i].Row.BringIntoView();
        }
    }

    void MenuMove(int d) { if (menuItems.Count == 0) return; mIx = Math.Clamp(mIx + d, 0, menuItems.Count - 1); BigSound.Move(); MenuFocus(); }
    void MenuActivate() { if (mIx < 0 || mIx >= menuItems.Count) { CloseMenuPanel(); return; } menuItems[mIx].Run(); }
}
