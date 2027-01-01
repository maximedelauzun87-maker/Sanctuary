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
                Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, Width = 440, RenderTransform = new TranslateTransform(440, 0),
                CornerRadius = new CornerRadius(22, 0, 0, 22), Padding = new Thickness(24, 34, 28, 24),
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1, 0, 0, 0),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.6 },
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = menuRows },
            };
            Panel.SetZIndex(menuPop, 75);
            fRootGrid.Children.Add(menuPop);
        }
        FillMenu();
        menuPop.Visibility = Visibility.Visible; menuOn = true; mIx = 0; MenuFocus();
        try { ((TranslateTransform)menuPop.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(440, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } }); } catch { }
        BigSound.Move();
    }

    void CloseMenuPanel() { menuOn = false; if (menuPop != null) menuPop.Visibility = Visibility.Collapsed; BigSound.Move(); }

    int RecentTabIx() { foreach (var i in ViewTabs()) if (tabs[i].Name == "Récents") return i; return 0; }
    int AllTabIx() { foreach (var i in ViewTabs()) if (tabs[i].Name == "Tous") return i; return 0; }

    void FillMenu(bool deals = false)
    {
        menuRows.Children.Clear(); menuItems.Clear();
        try { main.ShowCachedDeals(); } catch { }
        menuRows.Children.Add(new TextBlock { Text = deals ? "🔔  Offres" : "☰  Menu", FontSize = 26, FontWeight = FontWeights.Black, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 18) });
        void Add(Func<string> label, Action run, bool keepOpen = false)
        {
            var tb = new TextBlock { Text = label(), FontSize = deals ? 16 : 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var row = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)), Cursor = Cursors.Hand, Child = tb };
            Action go = keepOpen ? run : () => { CloseMenuPanel(); run(); };
            row.MouseLeftButtonUp += (_, _) => go();
            menuRows.Children.Add(row); menuItems.Add((row, tb, label, go));
        }
        if (deals)
        {
            Add(() => "←  Retour au menu", () => { FillMenu(); mIx = 0; MenuFocus(); }, true);
            var dl = main.DealsForPad();
            if (dl.Count == 0) menuRows.Children.Add(new TextBlock { Text = "Aucun prix bas pour l'instant sur ta liste de souhaits.", FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 10, 0, 0) });
            foreach (var dd in dl)
            {
                var d2 = dd;
                Add(() => d2.Name + "\n" + (d2.Low ? "🏆 " : "") + d2.Sale + (d2.Savings > 0 ? "  ·  −" + d2.Savings + " %" : "") + (d2.Store.Length > 0 ? "  ·  " + d2.Store : ""), () => { if (!string.IsNullOrEmpty(d2.Url)) MainWindow.OpenUrl(d2.Url); });
            }
            menuRows.Children.Add(new TextBlock { Text = "▲▼ choisir    A : ouvrir l'offre    B : fermer", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), Margin = new Thickness(4, 18, 0, 0) });
            return;
        }
        Add(() => "🏠  Accueil : jeux récents", () => SelectTab(RecentTabIx(), false, true));
        Add(() => "📚  Toute la bibliothèque", () => SelectTab(AllTabIx(), false, true));
        if (CanEntry()) Add(() => bgGroup == "pc" ? "🕹  Passer aux jeux émulés" : "🖥  Passer aux jeux PC", ToggleGroup);
        foreach (var ti in ViewTabs()) { int tix = ti; Add(() => "      " + tabs[tix].Name + (tix == tab ? "  ✓" : ""), () => SelectTab(tix, false, true)); }
        Add(() => "🔎  Rechercher", ToggleSearch);
        Add(() => "⚙  Filtres", ToggleFilter);
        Add(() => "🔔  Offres" + (main.DealCount > 0 ? "  (" + main.DealCount + ")" : ""), () => { FillMenu(true); mIx = 0; MenuFocus(); }, true);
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
