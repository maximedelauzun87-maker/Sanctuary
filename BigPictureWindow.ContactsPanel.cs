using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public partial class BigPictureWindow
{
    Border contactsPop; StackPanel contactsRows; bool contactsOn; int cIx; ushort cLastNav;
    readonly List<(Border Row, Contact C)> contactItems = new();

    /// <summary>Liste « Contacts » dans le style de Big Picture, sous la carte en haut à gauche : ▲▼ choisir, A écrire, B fermer.</summary>
    void ToggleContactsPanel()
    {
        if (contactsOn) { CloseContactsPanel(); return; }
        if (contactsPop == null)
        {
            contactsRows = new StackPanel();
            contactsPop = new Border
            {
                Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(64, 104, 0, 40),
                CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 14, 16, 12), Width = 440,
                Background = new SolidColorBrush(Color.FromArgb(0xF0, 10, 12, 22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 },
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = contactsRows },
            };
            Panel.SetZIndex(contactsPop, 70);
            fRootGrid.Children.Add(contactsPop);
        }
        FillContactsPanel();
        contactsPop.MaxHeight = Math.Max(300, fRootGrid.ActualHeight - 210);
        contactsPop.Visibility = Visibility.Visible; contactsOn = true; cIx = 0; ContactsFocus();
        BigSound.Move();
    }

    void CloseContactsPanel() { contactsOn = false; if (contactsPop != null) contactsPop.Visibility = Visibility.Collapsed; BigSound.Move(); }

    void FillContactsPanel()
    {
        contactsRows.Children.Clear(); contactItems.Clear();
        var list = main.ContactsList();
        contactsRows.Children.Add(new TextBlock { Text = "👥  Contacts", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 8) });
        if (list.Count == 0) { contactsRows.Children.Add(new TextBlock { Text = "Aucun contact", FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), Margin = new Thickness(4, 4, 0, 8) }); }
        int lastGrp = -1;
        void Header(int grp)          // « EN JEU » et « EN LIGNE » s'affichent toujours, même vides
        {
            int n = list.Count(x => x.Grp == grp);
            contactsRows.Children.Add(new TextBlock { Text = (grp == 0 ? "EN JEU" : grp == 1 ? "EN LIGNE" : "HORS LIGNE") + "  ·  " + n, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(grp == 0 ? Color.FromRgb(144, 186, 60) : grp == 1 ? Color.FromRgb(87, 203, 222) : Color.FromRgb(150, 158, 182)), Margin = new Thickness(4, 10, 0, 4) });
            if (n == 0 && grp < 2) contactsRows.Children.Add(new TextBlock { Text = grp == 0 ? "Personne en jeu" : "Personne en ligne", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(130, 138, 160)), Margin = new Thickness(10, 0, 0, 4) });
        }
        foreach (var it in list)
        {
            for (int g = lastGrp + 1; g <= it.Grp; g++) Header(g);
            lastGrp = it.Grp;
            var col = it.Grp == 0 ? Color.FromRgb(144, 186, 60) : it.Grp == 1 ? Color.FromRgb(87, 203, 222) : Color.FromRgb(130, 140, 150);
            var av = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(col), Background = new SolidColorBrush(Color.FromRgb(30, 34, 46)), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0), Opacity = it.Grp == 2 ? 0.6 : 1 };
            bool img = false;
            if (!string.IsNullOrEmpty(it.Avatar)) { try { var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(it.Avatar); bi.DecodePixelWidth = 76; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); av.Child = new Image { Source = bi, Stretch = Stretch.UniformToFill }; img = true; } catch { } }
            if (!img) av.Child = new TextBlock { Text = (it.Name ?? "?").Substring(0, 1).ToUpperInvariant(), Foreground = new SolidColorBrush(col), FontWeight = FontWeights.Bold, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            av.Clip = new EllipseGeometry(new Point(19, 19), 17, 17);
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(new TextBlock { Text = it.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = it.Grp == 2 ? new SolidColorBrush(Color.FromRgb(170, 176, 196)) : Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 });
            if (!string.IsNullOrEmpty(it.Sub)) tx.Children.Add(new TextBlock { Text = it.Sub, FontSize = 12.5, Foreground = new SolidColorBrush(col), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 });
            var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(av); row.Children.Add(tx);
            var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 3), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255)), Child = row, Cursor = Cursors.Hand };
            var cc = it.C;
            card.MouseLeftButtonUp += (_, _) => { CloseContactsPanel(); OpenContactChat(cc); };
            contactsRows.Children.Add(card); contactItems.Add((card, cc));
        }
        if (list.Count > 0) for (int g = lastGrp + 1; g <= 2; g++) Header(g);
        contactsRows.Children.Add(new TextBlock { Text = "▲▼ choisir    A : écrire    B : fermer    (LB + RB : ouvrir / fermer)", FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromRgb(170, 176, 196)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });
    }

    void ContactsFocus()
    {
        for (int i = 0; i < contactItems.Count; i++)
        {
            bool on = contactsOn && i == cIx;
            contactItems[i].Row.BorderBrush = on ? FocusBrush : Brushes.Transparent;
            if (on) contactItems[i].Row.BringIntoView();
        }
    }

    void ContactsMove(int d) { if (contactItems.Count == 0) return; cIx = Math.Clamp(cIx + d, 0, contactItems.Count - 1); BigSound.Move(); ContactsFocus(); }
    void ContactsActivate() { if (cIx < 0 || cIx >= contactItems.Count) { CloseContactsPanel(); return; } var c = contactItems[cIx].C; CloseContactsPanel(); OpenContactChat(c); }

    /// <summary>Ouvre la discussion du contact (Steam, Discord ou Xbox, selon ce qu'il a), donne la souris à la manette et affiche le clavier de Windows pour écrire.</summary>
    void OpenContactChat(Contact c)
    {
        try
        {
            main.MessageContactPublic(c);
            main.EnableExternalPad(600);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            t.Tick += (_, _) => { t.Stop(); try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("osk.exe") { UseShellExecute = true }); } catch { } };
            t.Start();
            PadToast("Discussion ouverte : stick gauche = souris, A = clic, clavier Windows à l'écran");
        }
        catch { }
    }
}
