using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Fenêtre « Éditer les métadonnées » d'un jeu.</summary>
public class EditMetaWindow : Window
{
    readonly Game game;
    readonly MainWindow main;
    readonly Action<MetaEdit> onSave;
    readonly TextBox target = new(), name = new(), released = new(), genres = new(), platforms = new(), image = new(), desc = new(), playTime = new(), trophy = new();
    string playTimeInit = "", trophyInit = "";
    string TrophyKey() => Rpcs3Client.NameKey(main.Ps3TrophyName(game));

    readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly System.Windows.Controls.Image preview = new() { Stretch = Stretch.Uniform, MaxHeight = 320, HorizontalAlignment = HorizontalAlignment.Left };

    // ---- manette : stick gauche = pointeur, A = clic, X = clic droit, stick droit = défilement (souris manette de Sanctuary) ; B = fermer
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct XS { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [System.Runtime.InteropServices.DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGet(uint user, out XS st);
    void StartPadClose()
    {
        bool was = true; int armed = 0;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        t.Tick += (_, _) =>
        {
            try
            {
                if (!IsActive) return;
                bool b = false;
                for (uint u = 0; u < 4 && !b; u++) if (XGet(u, out var st) == 0 && (st.Buttons & 0x2000) != 0) b = true;
                if (armed < 5) { armed++; was = b; return; }          // on ignore l'appui qui a ouvert la fenêtre
                if (b && !was) { t.Stop(); Close(); return; }
                was = b;
            }
            catch { }
        };
        Loaded += (_, _) => t.Start();
        Closed += (_, _) => t.Stop();
    }

    public EditMetaWindow(Window owner, MainWindow main, Game game, string currentDescription, Action<MetaEdit> onSave)
    {
        this.game = game; this.onSave = onSave; this.main = main;
        Owner = owner; Title = "Éditer — " + game.Name;
        Width = 900; Height = 660; MinWidth = 720; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        FontFamily = new FontFamily("Segoe UI");

        name.Text = game.Name; released.Text = game.Released ?? "";
        genres.Text = string.Join(", ", game.Genres); platforms.Text = string.Join(", ", game.Platforms);
        target.Text = MetaOverrides.Get(game.Id)?.Target ?? "";
        try { if (main.Cfg.Ps3TrophyLinks != null && main.Cfg.Ps3TrophyLinks.TryGetValue(TrophyKey(), out var tl)) trophy.Text = tl == "none" ? "aucun" : tl; else if (main.Ps3EntryOf(game) != null) trophy.Text = main.Sources.Rpcs3DirFor(main.Ps3TrophyName(game)) ?? ""; trophyInit = trophy.Text; } catch { }
        try { if (main.Cfg.PlayManual != null && main.Cfg.PlayManual.ContainsKey(game.Id.ToString())) { var tm = main.PlayMinutesTotal(game); playTime.Text = playTimeInit = ((int)(tm / 60)) + "h" + ((int)(tm % 60)).ToString("00"); } } catch { }
        image.Text = game.Image ?? ""; desc.Text = IsPlaceholderDesc(currentDescription) ? "" : currentDescription;          // les messages « Pas de description… » ne sont pas une vraie description : champ vide
        desc.AcceptsReturn = true; desc.TextWrapping = TextWrapping.Wrap; desc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        desc.VerticalContentAlignment = VerticalAlignment.Top; desc.Padding = new Thickness(8); desc.MinHeight = 340; desc.AcceptsTab = false; desc.IsReadOnly = false; desc.IsEnabled = true;          // grand champ de saisie, même vide
        status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        // ---------- helpers de mise en page
        StackPanel NewPage(string title)
        {
            var p = new StackPanel { Margin = new Thickness(28, 22, 28, 22), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
            p.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            return p;
        }
        void Field(StackPanel p, string label, TextBox box, string hint = null)
        {
            var lb = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 5) };
            lb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            p.Children.Add(lb);
            box.Padding = new Thickness(10, 8, 10, 8);
            p.Children.Add(box);
            if (hint != null)
            {
                var t = new TextBlock { Text = hint, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
                t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                p.Children.Add(t);
            }
        }
        Button Btn(string text, Action click, bool accent = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 6, 12, 6) };
            if (accent) b.SetResourceReference(StyleProperty, "AccentButton");
            b.Click += (_, _) => click();
            return b;
        }
        string GName() => name.Text.Trim().Length > 0 ? name.Text.Trim() : game.Name;

        // ---------- Général
        var general = NewPage("Général");
        Field(general, "Nom", name);
        Field(general, "Date de sortie", released, "Format AAAA-MM-JJ (vide = inconnue)");
        Field(general, "Genres", genres, "Séparés par des virgules");
        Field(general, "Plateformes", platforms, "Séparées par des virgules");
        Field(general, "Succès / trophées (dossier)", trophy, "Chemin exact du dossier de trophées du jeu, par exemple C:\\Users\\toi\\Emulateurs\\RPCS3\\dev_hdd0\\home\\00000001\\trophy\\NPWR00661_00. Écris « aucun » si le jeu n'a pas de trophées. Vide = automatique.");
        string curPlay = ""; try { curPlay = main.PlayTimeInfo(game).Total; } catch { }
        Field(general, "Temps de jeu", playTime, "Par exemple 3h19, 45 min ou 199 (minutes). Actuellement : " + curPlay + ". Vide = temps automatique. Ce qui sera joué ensuite s'ajoutera.");

        // ---------- Description
        var descPage = new DockPanel { Margin = new Thickness(28, 22, 28, 22) };
        var dt = new TextBlock { Text = "Description", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(dt, Dock.Top); descPage.Children.Add(dt);
        descPage.Children.Add(desc);

        // ---------- Images
        var media = NewPage("Images");
        Field(media, "Jaquette (adresse https://…)", image);
        var mrow = new WrapPanel { Margin = new Thickness(0, 10, 0, 10) };
        mrow.Children.Add(Btn("Jaquettes SteamGridDB", () =>
        {
            var w = new SgdbPickerWindow(this, main, GName());
            if (w.ShowDialog() == true && !string.IsNullOrEmpty(w.Picked)) image.Text = w.Picked;
        }));
        mrow.Children.Add(Btn("Chercher sur le web", () =>
        {
            var w = new ImageSearchWindow(this, GName());
            if (w.ShowDialog() == true && !string.IsNullOrEmpty(w.Picked)) image.Text = w.Picked;
        }));
        media.Children.Add(mrow);
        var pb = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, Child = preview };
        pb.SetResourceReference(Border.BackgroundProperty, "CardBrush"); pb.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        media.Children.Add(pb);
        void UpdatePreview()
        {
            try
            {
                var u = image.Text.Trim();
                if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { preview.Source = null; return; }
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.UriSource = new Uri(u); bi.DecodePixelHeight = 320; bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit();
                preview.Source = bi;
            }
            catch { preview.Source = null; }
        }
        image.LostFocus += (_, _) => UpdatePreview();
        image.TextChanged += (_, _) => { if (image.IsFocused == false) UpdatePreview(); };
        UpdatePreview();

        // ---------- Lancement
        var launch = NewPage("Lancement");
        Field(launch, "Cible du jeu sur ce PC (.exe, .iso ou lien)", target, "Programme ou lien lancé par « Jouer » : C:\\Jeux\\jeu.exe, steam://rungameid/…, uplay://launch/…, ou un ISO PS3 (lancé par RPCS3).");
        var lrow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        lrow.Children.Add(Btn("Parcourir…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir le programme du jeu", Filter = "Programmes, raccourcis et ISO|*.exe;*.lnk;*.bat;*.url;*.iso|Tous les fichiers|*.*" };
            if (dlg.ShowDialog(this) == true) target.Text = dlg.FileName;
        }));
        launch.Children.Add(lrow);

        // ---------- Sites
        var sites = NewPage("Sites de métadonnées");
        sites.Children.Add(new TextBlock { Text = "Ouvre la fiche du jeu sur un site pour copier ce qui t'intéresse.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var srow = new WrapPanel();
        void Site(string label, Func<string, string> url) => srow.Children.Add(Btn(label, () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url(Uri.EscapeDataString(GName()))) { UseShellExecute = true }); } catch { }
        }));
        Site("Steam", q => "https://store.steampowered.com/search/?term=" + q);
        Site("IGDB", q => "https://www.igdb.com/search?type=1&q=" + q);
        Site("Wikipédia", q => "https://fr.wikipedia.org/w/index.php?search=" + q + "+jeu+vid%C3%A9o");
        Site("MobyGames", q => "https://www.mobygames.com/search/?q=" + q);
        Site("HowLongToBeat", q => "https://howlongtobeat.com/?q=" + q);
        Site("PCGamingWiki", q => "https://www.pcgamingwiki.com/w/index.php?search=" + q);
        sites.Children.Add(srow);

        // ---------- Doublons
        var dup = NewPage("Doublons");
        dup.Children.Add(new TextBlock { Text = "Ce jeu apparaît en double ? Coche les autres fiches : elles sont fusionnées dans celle-ci (plateformes, statut, note, temps de jeu) puis retirée de la bibliothèque et des collections.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var dupSearch = new TextBox { Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 6, 0, 8) };
        dup.Children.Add(new TextBlock { Text = "Chercher un autre jeu par son nom (vide = fiches qui ressemblent à celle-ci)", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        dup.Children.Add(dupSearch);
        var dupList = new StackPanel();
        var dupChecks = new List<(CheckBox Box, Game G)>();
        var dupBar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        dup.Children.Add(dupBar);
        dup.Children.Add(dupList);
        void FillDups()
        {
            dupList.Children.Clear(); dupChecks.Clear(); dupBar.Children.Clear();
            var found = main.DupCandidates(game, dupSearch.Text);
            if (found.Count == 0) dupList.Children.Add(new TextBlock { Text = "Aucune fiche ne ressemble à celle-ci. Tape un nom pour chercher.", FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });
            foreach (var other in found)
            {
                var cb = new CheckBox { Margin = new Thickness(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center,
                    Content = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Text = other.Name + "  ·  " + string.Join(", ", (other.Platforms ?? new()).Take(3)) } };
                cb.SetResourceReference(ForegroundProperty, "TextBrush");
                dupChecks.Add((cb, other)); dupList.Children.Add(cb);
            }
            if (found.Count == 0) return;
            dupBar.Children.Add(Btn("Tout cocher", () => { foreach (var (bx, _) in dupChecks) bx.IsChecked = true; }));
            dupBar.Children.Add(Btn("Tout décocher", () => { foreach (var (bx, _) in dupChecks) bx.IsChecked = false; }));
            dupBar.Children.Add(Btn("Fusionner la sélection dans ce jeu", () =>
            {
                var sel = dupChecks.Where(x => x.Box.IsChecked == true).Select(x => x.G).ToList();
                if (sel.Count == 0) { status.Text = "Coche d'abord les fiches à fusionner."; return; }
                if (MessageBox.Show(this, "Fusionner " + sel.Count + " fiche(s) dans « " + game.Name + " » ?\n\n" + string.Join("\n", sel.Take(12).Select(x => "• " + x.Name)) + "\n\nElles seront retirées de la bibliothèque et des collections.", "Doublons", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                foreach (var s in sel) main.MergeDuplicate(game, s);
                status.Text = "✔ " + sel.Count + " fiche(s) fusionnée(s) dans ce jeu.";
                FillDups();
            }, true));
        }
        dupSearch.TextChanged += (_, _) => FillDups();
        FillDups();

        // ---------- navigation à gauche (onglets sobres, sans liste Windows par défaut)
        var pages = new (string Label, UIElement Page)[]
        {
            ("Général", general), ("Description", descPage), ("Images", media), ("Lancement", launch), ("Doublons", dup), ("Sites web", sites),
        };
        var host = new ContentControl();
        var navPanel = new StackPanel { Margin = new Thickness(10, 14, 10, 10) };
        var navItems = new List<Border>();
        void Select(int idx)
        {
            for (int k = 0; k < navItems.Count; k++)
            {
                bool on = k == idx;
                navItems[k].Background = on ? (Brush)FindResource("CardBrush") : Brushes.Transparent;
                navItems[k].BorderBrush = on ? (Brush)FindResource("AccentBrush") : Brushes.Transparent;
                ((TextBlock)navItems[k].Child).Foreground = on ? (Brush)FindResource("TextBrush") : (Brush)FindResource("MutedBrush");
            }
            host.Content = pages[idx].Page;
        }
        for (int k = 0; k < pages.Length; k++)
        {
            int idx = k;
            var item = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                Child = new TextBlock { Text = pages[k].Label, FontSize = 14, FontWeight = FontWeights.SemiBold } };
            item.MouseLeftButtonUp += (_, _) => Select(idx);
            navItems.Add(item); navPanel.Children.Add(item);
        }
        var nav = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = navPanel };
        nav.SetResourceReference(Border.BackgroundProperty, "PanelBrush"); nav.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Select(0);

        // ---------- en-tête : jaquette + nom du jeu
        var headImg = new Image { Width = 44, Height = 60, Stretch = Stretch.UniformToFill };
        try
        {
            if (!string.IsNullOrEmpty(game.Image) && game.Image.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.UriSource = new Uri(game.Image); bi.DecodePixelHeight = 120; bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit();
                headImg.Source = bi;
            }
        }
        catch { }
        var headCover = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = headImg, Margin = new Thickness(0, 0, 14, 0) };
        headCover.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        var headText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        headText.Children.Add(new TextBlock { Text = game.Name, FontSize = 20, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        var headSub = new TextBlock { Text = "Éditer les métadonnées · les changements restent sur ce PC", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        headSub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        headText.Children.Add(headSub);
        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 14, 20, 14) };
        headRow.Children.Add(headCover); headRow.Children.Add(headText);
        var header = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = headRow };
        header.SetResourceReference(Border.BackgroundProperty, "PanelBrush"); header.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

        // ---------- barre du bas (télécharger à gauche, valider à droite)
        var fill = Btn("Remplir automatiquement", async () => await AutoFill(GName()));
        var pick = Btn("Chercher par nom…", async () => await PickByName(GName()), true);
        var save = new Button { Content = "Enregistrer", Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(8, 0, 0, 0) };
        save.SetResourceReference(StyleProperty, "AccentButton");
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "Annuler", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        StartPadClose();
        var reset = new Button { Content = "Rétablir IGDB", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0) };
        reset.Click += (_, _) => Done(null);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(reset); right.Children.Add(cancel); right.Children.Add(save);
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        pick.Margin = new Thickness(0, 0, 8, 0); fill.Margin = new Thickness(0, 0, 8, 0);
        var kb = Btn("⌨  Clavier à l'écran", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("osk.exe") { UseShellExecute = true }); } catch { } });
        kb.Margin = new Thickness(0, 0, 8, 0);
        left.Children.Add(pick); left.Children.Add(fill); left.Children.Add(kb);
        var bar = new Grid { Margin = new Thickness(16, 10, 16, 10) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(left);
        Grid.SetColumn(status, 1); status.Margin = new Thickness(12, 0, 12, 0); bar.Children.Add(status);
        Grid.SetColumn(right, 2); bar.Children.Add(right);
        var barBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
        barBorder.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        barBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(nav);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = host };
        Grid.SetColumn(sv, 1); body.Children.Add(sv);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(barBorder, Dock.Bottom); root.Children.Add(barBorder);
        root.Children.Add(body);
        Content = root;
    }

    static bool IsPlaceholderDesc(string t)
    {
        t = (t ?? "").TrimStart();
        return t.Length == 0 || t.StartsWith("Chargement") || t.StartsWith("Pas de description") || t.StartsWith("Description indisponible");
    }

    async Task AutoFill(string title)
    {
        status.Text = "Recherche en cours…";
        try
        {
            MetaSources.Forget(title);
            var probe = new Game { Id = game.Id, Name = title, SteamApp = game.SteamApp };
            var wm = await MetaSources.FetchAsync(main.Igdb.Http, probe, main.LogAdd, main.Cfg.IgdbId, main.Cfg.IgdbSecret);
            if (wm == null) { status.Text = "Rien trouvé pour « " + title + " » : essaie « Chercher par nom »."; return; }
            await Apply(wm, null);
        }
        catch (Exception ex) { status.Text = "Erreur : " + ex.Message; }
    }

    async Task PickByName(string title)
    {
        var w = new MetaPickerWindow(this, main, title);
        if (w.ShowDialog() != true || w.Picked == null) return;
        status.Text = "Récupération de la fiche…";
        try
        {
            var wm = await MetaSources.ResolveAsync(main.Igdb.Http, w.Picked, main.Cfg.RawgKey);
            if (wm == null) { status.Text = "Fiche introuvable pour ce résultat."; return; }
            try          // la description est toujours cherchée sur un site en français (Steam en français, puis Wikipédia)
            {
                status.Text = "Recherche de la description en français…";
                var fr = await MetaSources.FrenchDescAsync(main.Igdb.Http, w.Picked.Title, w.Picked.SteamApp);
                if (!string.IsNullOrWhiteSpace(fr)) { wm.Description = fr; wm.English = false; }
            }
            catch { }
            if (string.IsNullOrWhiteSpace(wm.Description))          // rien en français : on prend celle de la fiche, ou une autre source (traduite ensuite)
            {
                try
                {
                    MetaSources.Forget(w.Picked.Title);
                    var alt = await MetaSources.FetchAsync(main.Igdb.Http, new Game { Id = game.Id, Name = w.Picked.Title, SteamApp = w.Picked.SteamApp > 0 ? w.Picked.SteamApp : game.SteamApp }, main.LogAdd, main.Cfg.IgdbId, main.Cfg.IgdbSecret);
                    if (alt != null && !string.IsNullOrWhiteSpace(alt.Description)) { wm.Description = alt.Description; wm.English = alt.English; }
                }
                catch { }
            }
            await Apply(wm, w.Picked);
        }
        catch (Exception ex) { status.Text = "Erreur : " + ex.Message; }
    }

    async Task Apply(WebMeta wm, MetaHit hit)
    {
        var d = wm.Description;
        bool notTranslated = false;
        if (wm.English && !string.IsNullOrWhiteSpace(d))          // description anglaise : toujours traduite en français ici
            try { var tr = await main.Translator.TranslateAsync(game.Id, d, CancellationToken.None); if (!string.IsNullOrWhiteSpace(tr)) d = tr; else notTranslated = true; } catch { notTranslated = true; }
        if (!string.IsNullOrWhiteSpace(d)) desc.Text = d;
        if (wm.Genres.Count > 0) genres.Text = string.Join(", ", wm.Genres);
        if (wm.Platforms.Count > 0 && string.IsNullOrWhiteSpace(platforms.Text)) platforms.Text = string.Join(", ", wm.Platforms);
        if (!string.IsNullOrWhiteSpace(wm.Released) && DateTime.TryParse(wm.Released, new System.Globalization.CultureInfo("fr-FR"), System.Globalization.DateTimeStyles.None, out var dt)) released.Text = dt.ToString("yyyy-MM-dd");
        var img = !string.IsNullOrEmpty(wm.Image) ? wm.Image : hit?.Image;
        if (!string.IsNullOrEmpty(img) && img.StartsWith("http", StringComparison.OrdinalIgnoreCase) && (hit != null || string.IsNullOrWhiteSpace(image.Text))) image.Text = img;
        status.Text = "✔ Rempli depuis " + wm.Source + (string.IsNullOrEmpty(wm.Developer) ? "" : " · développeur : " + wm.Developer) + ". Vérifie puis enregistre." + (notTranslated ? " (Traduction en français indisponible : description laissée en anglais.)" : "");
    }

    static List<string> Split(string s) =>
        s.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

    void Save()
    {
        var date = released.Text.Trim();
        if (date.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(date, @"^\d{4}(-\d{2}-\d{2})?$"))
        {
            MessageBox.Show(this, "Date invalide : utilisez AAAA-MM-JJ (par exemple 2005-11-01).", "Éditer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(name.Text))
        {
            MessageBox.Show(this, "Le nom ne peut pas être vide.", "Éditer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        {
            var tv = trophy.Text.Trim().Trim('"');
            main.Cfg.Ps3TrophyLinks ??= new();
            if (tv == trophyInit.Trim()) { }          // inchangé : on garde le choix actuel (ou l'attribution automatique)
            else if (tv.Length == 0) main.Cfg.Ps3TrophyLinks.Remove(TrophyKey());
            else if (tv.Equals("aucun", StringComparison.OrdinalIgnoreCase) || tv.Equals("none", StringComparison.OrdinalIgnoreCase)) main.Cfg.Ps3TrophyLinks[TrophyKey()] = "none";
            else
            {
                if ((tv.Contains('\\') || tv.Contains(':')) && !System.IO.File.Exists(System.IO.Path.Combine(tv, "TROPCONF.SFM")))
                { MessageBox.Show(this, "Dossier de trophées introuvable : il doit contenir le fichier TROPCONF.SFM (ex. …\\trophy\\NPWR00661_00).", "Éditer", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                var folder = System.IO.Path.GetFileName(tv.TrimEnd('\\', '/'));
                var other = main.Cfg.Ps3TrophyLinks.FirstOrDefault(kv => kv.Key != TrophyKey() && kv.Value != "none" && string.Equals(System.IO.Path.GetFileName((kv.Value ?? "").TrimEnd('\\', '/')), folder, StringComparison.OrdinalIgnoreCase));
                if (other.Key != null)
                {
                    if (MessageBox.Show(this, "Ce dossier de trophées est déjà attribué à un autre jeu (« " + other.Key + " »).\n\nUn dossier ne peut servir qu'à un seul jeu. Le reprendre pour celui-ci ?", "Éditer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    main.Cfg.Ps3TrophyLinks.Remove(other.Key);
                }
                main.Cfg.Ps3TrophyLinks[TrophyKey()] = tv;
            }
            try { main.Cfg.Save(); } catch { }
        }
        var ptxt = playTime.Text.Trim();
        double? pmin = null;
        if (ptxt.Length > 0) { pmin = MainWindow.ParsePlayText(ptxt); if (pmin == null) { MessageBox.Show(this, "Temps de jeu illisible : écris par exemple 3h19, 45 min ou 199.", "Éditer", MessageBoxButton.OK, MessageBoxImage.Warning); return; } }
        if (ptxt != playTimeInit) { try { main.SetManualPlay(game, pmin); } catch { } }
        var img = image.Text.Trim();
        if (img.Length > 0 && !img.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "L'image doit être une adresse commençant par http:// ou https://.", "Éditer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Done(new MetaEdit
        {
            Name = name.Text.Trim(), Released = date, Genres = Split(genres.Text), Platforms = Split(platforms.Text),
            Target = string.IsNullOrWhiteSpace(target.Text) ? null : target.Text.Trim(),
            Image = img.Length > 0 ? img : null, Description = string.IsNullOrWhiteSpace(desc.Text) ? null : desc.Text.Trim(),
        });
    }

    /// <summary>Ferme la fenêtre puis applique (la fiche du jeu est rouverte par l'appelant).</summary>
    void Done(MetaEdit m)
    {
        var cb = onSave;
        Close();
        Application.Current.Dispatcher.BeginInvoke(() => cb(m));
    }
}
