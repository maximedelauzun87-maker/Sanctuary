using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public partial class MainWindow
{
    static readonly HttpClient freeHttp = MakeFreeHttp();
    static HttpClient MakeFreeHttp() { var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) }; c.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0"); return c; }

    sealed record FreeGame(string Title, string Store, string Worth, string Image, string Url, string Ends, string Source);

    List<FreeGame> freeCache; DateTime freeAt = DateTime.MinValue; bool freeBusy;

    void OpenFreePage() { PrimeAutoRefresh(); if (freeCache == null || (DateTime.Now - freeAt).TotalMinutes > 30) _ = LoadFreeAsync(); else BuildFree(); }
    void FreeRefresh_Click(object sender, RoutedEventArgs e) => _ = LoadFreeAsync();

    async Task LoadFreeAsync()
    {
        if (freeBusy) return; freeBusy = true;
        FreeStatus.Text = "Recherche des jeux gratuits sur internet…"; FreeList.Children.Clear();
        try
        {
            var all = new List<FreeGame>(PrimeFromAccount());          // jeux Prime Gaming lus sur le compte Amazon (prioritaires)
            var tEpic = FreeFromEpicAsync(); var tGp = FreeFromGamerPowerAsync();
            try { all.AddRange(await tEpic); } catch { }
            try { all.AddRange(await tGp); } catch { }
            // un même jeu n'apparaît qu'une fois (Epic officiel prioritaire)
            var seen = new HashSet<string>(); var res = new List<FreeGame>();
            static bool IsLuna(FreeGame f) => System.Text.RegularExpressions.Regex.IsMatch((f.Title ?? "") + " " + (f.Url ?? "") + " " + (f.Store ?? "") + " " + (f.Source ?? ""), @"\bluna\b|luna\.amazon", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            bool primeScanned = false; try { primeScanned = System.IO.File.Exists(PrimeFile) && System.IO.File.ReadAllText(PrimeFile).Contains("\"v\":2"); } catch { }
            if (primeScanned) all.RemoveAll(f => f.Source != "prime" && string.Equals(f.Store, "Prime Gaming", StringComparison.OrdinalIgnoreCase));      // Prime Gaming : seule la liste lue sur ton compte compte (pas les jeux « Jouer » du flux public)
            foreach (var f in all) if ((f.Source == "prime" ? !System.Text.RegularExpressions.Regex.IsMatch((f.Title ?? "") + " " + (f.Store ?? ""), @"\bluna\b|\b(jouer|play)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) : !IsLuna(f)) && seen.Add(NormName(f.Title))) res.Add(f);        // les jeux lus sur la page « Récupérez des jeux » (hébergée sur luna.amazon) ne sont pas du streaming          // toutes les boutiques (Epic, Steam, GOG, Prime Gaming…) sauf Luna (streaming)
            for (int k = 0; k < res.Count; k++)          // jaquette manquante (jeux Prime Gaming lus sur la page) : récupérée sur IGDB
            {
                var fg = res[k];
                if (fg.Source != "prime" || (!string.IsNullOrEmpty(fg.Image) && !fg.Image.StartsWith("data:"))) continue;
                try
                {
                    var (gl, _, _) = await igdb.SearchAsync(fg.Title, 1, null, null, null);
                    var hit = gl.FirstOrDefault(x => NormName(x.Name) == NormName(fg.Title)) ?? gl.FirstOrDefault();
                    if (hit != null && !string.IsNullOrEmpty(hit.Image)) res[k] = fg with { Image = hit.Image };
                }
                catch { }
            }
            freeCache = res; freeAt = DateTime.Now;
        }
        catch { }
        finally { freeBusy = false; }
        BuildFree();
    }

    static async Task<List<FreeGame>> FreeFromEpicAsync()
    {
        var res = new List<FreeGame>();
        var js = JsonNode.Parse(await freeHttp.GetStringAsync("https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=fr&country=FR&allowCountries=FR"));
        foreach (var el in js?["data"]?["Catalog"]?["searchStore"]?["elements"] as JsonArray ?? new())
        {
            try
            {
                var offers = el?["promotions"]?["promotionalOffers"] as JsonArray;
                var first = (offers != null && offers.Count > 0) ? offers[0]?["promotionalOffers"]?[0] : null;
                if (first == null) continue;      // pas offert en ce moment (simple « bientôt »)
                var price = el["price"]?["totalPrice"];
                if ((long?)price?["discountPrice"] != 0 || (long?)price?["originalPrice"] is not > 0) continue;
                var slug = el["offerMappings"]?[0]?["pageSlug"]?.ToString() ?? el["productSlug"]?.ToString() ?? el["urlSlug"]?.ToString();
                if (string.IsNullOrEmpty(slug) || slug == "[]") continue;
                string img = null;
                foreach (var ki in el["keyImages"] as JsonArray ?? new()) { var ty = ki?["type"]?.ToString(); if (ty == "OfferImageWide" || ty == "DieselStoreFrontWide") { img = ki["url"]?.ToString(); break; } }
                img ??= (el["keyImages"] as JsonArray)?.FirstOrDefault()?["url"]?.ToString();
                var worth = price?["fmtPrice"]?["originalPrice"]?.ToString();
                var end = first["endDate"]?.ToString();
                res.Add(new FreeGame(el["title"]?.ToString() ?? "?", "Epic Games", worth, img, "https://store.epicgames.com/fr/p/" + slug, end, "epic"));
            }
            catch { }
        }
        return res;
    }

    static async Task<List<FreeGame>> FreeFromGamerPowerAsync()
    {
        var res = new List<FreeGame>();
        var js = JsonNode.Parse(await freeHttp.GetStringAsync("https://www.gamerpower.com/api/giveaways?type=game&sort-by=date")) as JsonArray ?? new JsonArray();
        // seconde requête, tous types confondus : ne garde que les jeux Prime Gaming que la première liste a pu manquer
        var list = js.ToList();
        try
        {
            var all = JsonNode.Parse(await freeHttp.GetStringAsync("https://www.gamerpower.com/api/giveaways?sort-by=date")) as JsonArray ?? new JsonArray();
            foreach (var x in all)
            {
                var ty = x?["type"]?.ToString() ?? "";
                var blob = (x?["platforms"]?.ToString() ?? "") + " " + (x?["title"]?.ToString() ?? "") + " " + (x?["description"]?.ToString() ?? "") + " " + (x?["instructions"]?.ToString() ?? "");
                if (!ty.Equals("Game", StringComparison.OrdinalIgnoreCase) && !ty.Contains("Early", StringComparison.OrdinalIgnoreCase)) continue;      // pas de butin / DLC
                if (!System.Text.RegularExpressions.Regex.IsMatch(blob, @"prime\s*gaming|amazon\s*prime|gaming\.amazon", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                var id = x?["id"]?.ToString();
                if (list.Any(l => l?["id"]?.ToString() == id)) continue;
                list.Add(x);
            }
        }
        catch { }
        foreach (var it in list)
        {
            try
            {
                if ((it?["status"]?.ToString() ?? "Active") != "Active") continue;
                var plats = it["platforms"]?.ToString() ?? "PC";
                var ttl = it["title"]?.ToString() ?? "";
                if (System.Text.RegularExpressions.Regex.IsMatch(plats + " " + ttl + " " + (it["description"]?.ToString() ?? "") + " " + (it["instructions"]?.ToString() ?? ""), @"\bluna\b|cloud\s*gaming|stream(ing|ed)?\b|play\s*now|jouer\s*maintenant|in\s*the\s*cloud", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;          // pas de jeux en streaming (Amazon Luna, cloud, « jouer maintenant »)
                bool prime = System.Text.RegularExpressions.Regex.IsMatch(plats + " " + ttl + " " + (it["description"]?.ToString() ?? "") + " " + (it["instructions"]?.ToString() ?? ""), @"prime\s*gaming|amazon\s*prime|amazon\s*games|gaming\.amazon", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                // PC uniquement (pas de consoles / mobile), Prime Gaming inclus
                if (!prime && !System.Text.RegularExpressions.Regex.IsMatch(plats, @"\bPC\b|Steam|Epic|GOG|Ubisoft|Itch|DRM|Battle\.net|Origin|EA", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                var store = prime ? "Prime Gaming" : plats.Contains("Epic", StringComparison.OrdinalIgnoreCase) ? "Epic Games" : plats.Contains("Steam", StringComparison.OrdinalIgnoreCase) ? "Steam"
                    : plats.Contains("GOG", StringComparison.OrdinalIgnoreCase) ? "GOG" : plats.Contains("Ubisoft", StringComparison.OrdinalIgnoreCase) ? "Ubisoft Connect"
                    : plats.Contains("Itch", StringComparison.OrdinalIgnoreCase) ? "itch.io" : plats.Contains("Amazon", StringComparison.OrdinalIgnoreCase) || plats.Contains("Prime", StringComparison.OrdinalIgnoreCase) ? "Amazon Games" : plats.Split(',')[0].Trim();
                var title = (it["title"]?.ToString() ?? "?");
                title = System.Text.RegularExpressions.Regex.Replace(title, @"\s*\((Steam|Epic Games|GOG|Ubisoft|itch\.io|Prime Gaming|Amazon Prime|Amazon Luna|Luna|PC)[^)]*\)|\s*Giveaway\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                var worth = it["worth"]?.ToString(); if (worth == "N/A") worth = null;
                var end = it["end_date"]?.ToString(); if (end == "N/A") end = null;
                res.Add(new FreeGame(title, store, worth, it["image"]?.ToString() ?? it["thumbnail"]?.ToString(), it["open_giveaway_url"]?.ToString() ?? it["gamerpower_url"]?.ToString(), end, "gp"));
            }
            catch { }
        }
        return res;
    }

    string freeFilter = null;

    static Color StoreColor(string st)
    {
        var n = (st ?? "").ToLowerInvariant();
        if (n.Contains("epic")) return Color.FromRgb(0x2f, 0x2f, 0x36);
        if (n.Contains("steam")) return Color.FromRgb(0x1b, 0x6a, 0xa5);
        if (n.Contains("gog")) return Color.FromRgb(0x86, 0x32, 0x8a);
        if (n.Contains("ubisoft")) return Color.FromRgb(0x00, 0x70, 0xff);
        if (n.Contains("prime") || n.Contains("amazon") || n.Contains("luna")) return Color.FromRgb(0x00, 0x8f, 0xc7);
        if (n.Contains("itch")) return Color.FromRgb(0xe0, 0x4e, 0x4e);
        return Color.FromRgb(0x5b, 0x5f, 0x8a);
    }

    static string FreeRemaining(string ends, out bool urgent)
    {
        urgent = false;
        if (!DateTime.TryParse(ends, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d)) return null;
        var left = d.ToLocalTime() - DateTime.Now;
        if (left.TotalSeconds <= 0) return "Terminé";
        urgent = left.TotalHours < 24;
        if (left.TotalHours < 1) return $"⏳ {Math.Max(1, (int)left.TotalMinutes)} min";
        if (left.TotalHours < 24) return $"⏳ {(int)left.TotalHours} h {left.Minutes:00} min";
        return $"⏳ {(int)left.TotalDays} j {left.Hours} h";
    }

    FrameworkElement FreeBadge(string text, Color bg, Color? fg = null, double size = 12)
        => new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 3), Background = new SolidColorBrush(bg),
            Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(fg ?? Colors.White) } };

    void BuildFree()
    {
        FreeList.Children.Clear(); FreeFilter.Children.Clear();
        if (freeCache == null || freeCache.Count == 0) { FreeStatus.Text = "Aucun jeu gratuit trouvé pour le moment. ↻ Actualiser pour réessayer."; return; }
        cfg.FreeClaimed ??= new();
        bool Got(FreeGame x) => cfg.FreeClaimed.Contains(NormName(x.Title));
        int todoAll = freeCache.Count(x => !Got(x));
        FreeStatus.Text = todoAll == 0 ? $"Tout est récupéré — {freeCache.Count} jeu(x) gratuit(s) en ce moment 🎉" : $"{todoAll} jeu(x) à récupérer sur {freeCache.Count} gratuit(s) en ce moment";

        // filtres par boutique
        var stores = freeCache.GroupBy(x => x.Store).OrderByDescending(g => g.Count()).ToList();
        if (freeFilter != null && !stores.Any(g => g.Key == freeFilter)) freeFilter = null;
        void Chip(string label, string key, int n)
        {
            bool on = freeFilter == key;
            var b = new Button { Margin = new Thickness(4, 0, 4, 6), Padding = new Thickness(14, 6, 14, 6), Cursor = Cursors.Hand, Content = $"{label}  {n}" };
            if (on) b.Style = (Style)FindResource("AccentButton");
            b.Click += (_, _) => { freeFilter = key; BuildFree(); };
            FreeFilter.Children.Add(b);
        }
        Chip("Tous", null, freeCache.Count);
        foreach (var g in stores) Chip(g.Key, g.Key, g.Count());


        var shown = freeCache.Where(x => freeFilter == null || x.Store == freeFilter).ToList();
        void Section(string title, List<FreeGame> list)
        {
            if (list.Count == 0) return;
            FreeList.Children.Add(new TextBlock { Text = $"{title}  ·  {list.Count}", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush"), Margin = new Thickness(6, 6, 0, 12), HorizontalAlignment = HorizontalAlignment.Center });
            var wp = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            foreach (var f in list) wp.Children.Add(FreeCard(f));
            FreeList.Children.Add(wp);
        }
        Section("🎁  À récupérer", shown.Where(x => !Got(x)).OrderBy(x => DateTime.TryParse(x.Ends, out var d) ? d : DateTime.MaxValue).ToList());
        Section("✔  Déjà obtenus", shown.Where(Got).ToList());
    }

    /// <summary>Un jeu gratuit récupéré rejoint tout de suite la bibliothèque (et la collection de sa boutique), sans attendre une synchro.</summary>
    void AddFreeToSanctuary(FreeGame f)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(f.Title) || IsJunkName(f.Title)) return;
            var n = NormName(f.Title); Game g; bool isNew = false;
            lock (lib.Lock)
            {
                g = lib.Games.Values.FirstOrDefault(x => NormName(x.Name) == n);
                if (g == null)
                {
                    var id = LocalId(f.Title);
                    g = new Game { Id = id, Name = f.Title.Trim(), Slug = "loc-" + Math.Abs(id), Image = f.Image, Status = "owned", Added = Fr.Now, Platforms = new List<string> { "PC" } };
                    lib.Games[id.ToString()] = g; isNew = true;
                }
            }
            if (isNew) lib.Save();
            var st = (f.Store ?? "").ToLowerInvariant();
            string col = st.Contains("epic") ? "Epic Games (Legendary)" : st.Contains("steam") ? "Steam" : st.Contains("gog") ? "GOG" : st.Contains("ubisoft") ? "Ubisoft Connect"
                : st.Contains("prime") || st.Contains("amazon") ? "Amazon Games (Nile)" : null;
            if (col != null) { var c = NewCollection(col); if (c != null) BulkAddToCollection(c, new[] { g }); }
            SetStatus((isNew ? "🎁 « " + g.Name + " » ajouté à Sanctuary" : "🎁 « " + g.Name + " » est déjà dans Sanctuary") + (col != null ? " (" + col + ")" : ""));
            if (isNew) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
        }
        catch (Exception ex) { LogAdd("Jeu gratuit → Sanctuary : " + ex.Message); }
    }

    /// <summary>Retire du titre le texte des boutons Amazon (« Récupérer le jeu », « Récupéré », « Comment jouer »…), où qu'il soit.</summary>
    internal static string CleanFreeTitle(string t)
    {
        if (string.IsNullOrEmpty(t)) return "";
        var r = System.Text.RegularExpressions.Regex.Replace(t, @"r[ée]cup[ée]rer\s+le\s+jeu|r[ée]cup[ée]r[ée]|comment\s+jouer|claim\s+game|claimed|how\s+to\s+play", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(r, @"\s{2,}", " ").Trim();
    }

    FrameworkElement FreeCard(FreeGame f)
    {
        var key = NormName(f.Title); bool got = cfg.FreeClaimed.Contains(key); var url = f.Url;
        var card = new Border { Width = 320, Margin = new Thickness(10), CornerRadius = new CornerRadius(14), Background = Res("CardBrush"), ClipToBounds = true, Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.35 } };
        var sp = new StackPanel();

        // image + badges superposés
        var g = new Grid { Height = 170, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x1a, 0x2b)) };
        var img = new Image { Stretch = Stretch.UniformToFill };
        try { if (!string.IsNullOrEmpty(f.Image)) { var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(f.Image); bi.DecodePixelWidth = 640; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); img.Source = bi; } } catch { }
        g.Children.Add(img);
        g.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 70, IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 0), 90) });
        var store = FreeBadge(f.Store, StoreColor(f.Store)); store.HorizontalAlignment = HorizontalAlignment.Left; store.VerticalAlignment = VerticalAlignment.Top; store.Margin = new Thickness(10, 10, 0, 0);
        g.Children.Add(store);
        var rem = FreeRemaining(f.Ends, out bool urgent);
        if (rem != null && !got)
        {
            var r = FreeBadge(rem, urgent ? Color.FromRgb(0xdc, 0x26, 0x26) : Color.FromArgb(200, 0, 0, 0)); r.HorizontalAlignment = HorizontalAlignment.Right; r.VerticalAlignment = VerticalAlignment.Top; r.Margin = new Thickness(0, 10, 10, 0);
            g.Children.Add(r);
        }
        var price = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 10) };
        price.Children.Add(FreeBadge("GRATUIT", Color.FromRgb(0x22, 0xc5, 0x5e), Colors.Black, 13));
        if (!string.IsNullOrEmpty(f.Worth)) price.Children.Add(new TextBlock { Text = f.Worth, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Opacity = 0.85, TextDecorations = TextDecorations.Strikethrough, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        g.Children.Add(price);
        if (got) g.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false,
            Child = new TextBlock { Text = "✔  Obtenu", FontSize = 22, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        sp.Children.Add(g);

        var body = new StackPanel { Margin = new Thickness(14, 12, 14, 14) };
        body.Children.Add(new TextBlock { Text = CleanFreeTitle(f.Title), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = f.Title, Margin = new Thickness(0, 0, 0, 4) });
        if (DateTime.TryParse(f.Ends, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d))
            body.Children.Add(new TextBlock { Text = "Jusqu'au " + d.ToLocalTime().ToString("dd/MM/yyyy à HH:mm"), FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 0, 0, 10) });
        else body.Children.Add(new TextBlock { Text = "Durée non précisée", FontSize = 12, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 0, 0, 10) });
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ob = new Button { Content = got ? "↩  Annuler" : "☐  Obtenu", Padding = new Thickness(12, 8, 12, 8), ToolTip = got ? "Remettre dans « À récupérer »" : "Marquer ce jeu comme déjà récupéré" };
        ob.Click += (_, _) => { cfg.FreeClaimed ??= new(); if (!cfg.FreeClaimed.Remove(key)) { cfg.FreeClaimed.Add(key); AddFreeToSanctuary(f); } cfg.Save(); BuildFree(); };
        var btn = new Button { Content = "🎁  Récupérer", Style = (Style)FindResource("AccentButton"), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 0) };
        btn.Click += (_, _) => { AddFreeToSanctuary(f); if (!string.IsNullOrEmpty(url)) OpenUrl(url); };          // récupéré : le jeu entre aussitôt dans Sanctuary
        Grid.SetColumn(ob, 1); grid.Children.Add(btn); grid.Children.Add(ob);
        body.Children.Add(grid);
        sp.Children.Add(body);
        card.Child = sp;
        card.MouseEnter += (_, _) => card.BorderBrush = Res("AccentBrush");
        card.MouseLeave += (_, _) => card.BorderBrush = Brushes.Transparent;
        card.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase && !string.IsNullOrEmpty(url)) OpenUrl(url); };
        return card;
    }

    /// <summary>Ouvre archive.org dans le navigateur intégré de Sanctuary.</summary>
    void FreeArchive_Click(object sender, RoutedEventArgs e) => new WebPageWindow(this, "archive.org", "https://archive.org").Show();
    void FreeHomebrew_Click(object sender, RoutedEventArgs e) => OpenUrl("https://itch.io/games/free/tag-homebrew");
}
