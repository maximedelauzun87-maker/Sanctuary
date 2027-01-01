using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace RAWGame;

public partial class BigPictureWindow
{
    Style shelfBaseF, shelfBaseDeckF; Border deckBar; TextBlock deckBarTab, deckBarNote;
    const bool DeckLandscape = false;          // tuiles paysage désactivées : jaquettes verticales conservées
    double TileW => DeckLandscape && main.Cfg.BigDeck && !gridMode ? 320 : 190;

    const string LandscapeTileXaml = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Viewbox Width='320' Height='180'>
    <Grid Width='320' Height='180' SnapsToDevicePixels='True'>
      <Grid.Clip><RectangleGeometry Rect='0,0,320,180' RadiusX='12' RadiusY='12'/></Grid.Clip>
      <Rectangle Fill='#161a26'/>
      <Image Source='{Binding CoverShown}' Stretch='UniformToFill'><Image.Effect><BlurEffect Radius='16'/></Image.Effect></Image>
      <Rectangle Fill='#80000000'/>
      <Image Source='{Binding CoverShown}' Stretch='Uniform' Margin='0,6,0,6'/>
      <Image Source='{Binding Landscape}' Stretch='UniformToFill'/>
      <Border VerticalAlignment='Bottom' Height='90' Visibility='{Binding NoCoverVisibility}' IsHitTestVisible='False'>
        <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#00080A0C' Offset='0'/><GradientStop Color='#EE080A0C' Offset='1'/></LinearGradientBrush></Border.Background>
      </Border>
      <TextBlock Text='{Binding Name}' Visibility='{Binding NoCoverVisibility}' VerticalAlignment='Bottom' Margin='14,0,14,12' Foreground='White' FontWeight='Bold' FontSize='20' TextWrapping='Wrap' TextTrimming='CharacterEllipsis' MaxHeight='70'/>
      <Border Visibility='{Binding RatingVisibility}' HorizontalAlignment='Left' VerticalAlignment='Top' Margin='8' CornerRadius='7' ClipToBounds='True' IsHitTestVisible='False' Background='#D00b0c10'>
        <Border Background='{Binding RatingBrush}' MinWidth='30' Padding='7,3'><TextBlock Text='{Binding RatingNumber}' Foreground='#0b0c10' FontSize='13' FontWeight='ExtraBold' HorizontalAlignment='Center'/></Border>
      </Border>
      <Border Visibility='{Binding BeatVisibility}' HorizontalAlignment='Right' VerticalAlignment='Bottom' Margin='0,0,8,8' Width='24' Height='24' CornerRadius='12' Background='#f5b800' IsHitTestVisible='False'>
        <TextBlock Text='🏅' FontSize='13' HorizontalAlignment='Center' VerticalAlignment='Center'/>
      </Border>
    </Grid>
  </Viewbox>
</DataTemplate>";

    /// <summary>Style Steam Deck : tuiles paysage (16:9) sur l'étagère ; sinon (ou en mode grille) jaquettes verticales d'origine.</summary>
    void ApplyTileShape()
    {
        if (shelfBaseF == null) return;
        bool land = DeckLandscape && main.Cfg.BigDeck && !gridMode;
        if (land)
        {
            shelfBaseDeckF ??= MakeDeckStyle();
            shelf.ItemTemplate = (DataTemplate)XamlReader.Parse(LandscapeTileXaml);
            shelf.ItemContainerStyle = shelfBaseDeckF;
            shelf.ItemContainerStyleSelector = new ShelfEnds(this, shelfBaseDeckF);
        }
        else
        {
            var itemTpl = new DataTemplate();
            var vb = new FrameworkElementFactory(typeof(Viewbox));
            vb.SetValue(WidthProperty, 190.0); vb.SetValue(HeightProperty, 285.0);
            var cc = new FrameworkElementFactory(typeof(ContentControl));
            cc.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding());
            cc.SetValue(ContentControl.ContentTemplateProperty, Application.Current.Resources["CoverTemplate"]);
            vb.AppendChild(cc);
            itemTpl.VisualTree = vb;
            shelf.ItemTemplate = itemTpl;
            shelf.ItemContainerStyle = shelfBaseF;
            shelf.ItemContainerStyleSelector = new ShelfEnds(this, shelfBaseF);
        }
        var keep = Selected;
        var src = shelf.ItemsSource; shelf.ItemsSource = null; shelf.ItemsSource = src;          // reconstruit les conteneurs avec le nouveau modèle
        if (keep != null && current != null && current.Contains(keep)) shelf.SelectedItem = keep;
        scrollCur = 0; scrollTarget = 0;
        Dispatcher.BeginInvoke(new Action(() => { var sv = FindScroll(shelf); sv?.ScrollToHorizontalOffset(0); scrollCur = 0; CenterSelected(); }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    Style MakeDeckStyle()
    {
        var s = new Style(typeof(ListBoxItem), shelfBaseF);
        s.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        return s;
    }

    /// <summary>Barre d'état du style Steam Deck, au centre du haut (à la place de la barre des plateformes) : catégorie courante (LB / RB pour changer) et nombre d'offres. L'heure et les batteries restent à droite ; la liste des catégories est dans le menu ☰.</summary>
    Border BuildDeckBar()
    {
        deckBarTab = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        deckBarNote = new TextBlock { FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(200, 205, 222)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(deckBarTab); row.Children.Add(deckBarNote);
        deckBar = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(26, 8, 26, 8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromArgb(0x70, 10, 12, 20)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255)), BorderThickness = new Thickness(1), Child = row };
        deckBar.MouseLeftButtonUp += (_, _) => ToggleMenuPanel();
        return deckBar;
    }

    /// <summary>Aide de la fiche de jeu, avec les boutons de la manette branchée (Xbox, PlayStation, Nintendo / 8BitDo).</summary>
    internal string SheetHint()
    {
        string ok = "A", bk = "B", vid = "X", ed = "Y";
        var st = PadStyle();
        if (st == "sony") { ok = "✕"; bk = "○"; vid = "□"; ed = "△"; }
        else if (st == "nintendo") { ok = "B"; bk = "A"; vid = "Y"; ed = "X"; }          // disposition Nintendo : lettres imprimées déplacées par rapport à Xbox
        const string sep = "    ·    ";
        return "↵ / " + ok + "  valider" + sep + "◀ ▶ ▲ ▼ / stick  se déplacer" + sep + "stick droit  défiler" + sep + "V / " + vid + "  vidéo" + sep + "Y / " + ed + "  éditer les métadonnées" + sep + "Échap / " + bk + "  retour";
    }

    void UpdateDeckBar()
    {
        if (deckBar == null) return;
        try
        {
            string nm = tab >= 0 && tab < tabs.Count ? tabs[tab].Name : "";
            deckBarTab.Text = "◀  " + nm + "  ▶";
            int n = main.DealCount;
            deckBarNote.Text = n > 0 ? "🔔 " + n + (n > 1 ? " offres" : " offre") : "";
        }
        catch { }
    }
}
