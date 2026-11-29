using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Liste de tous les succès d'un jeu (plein écran, en français) : icône, titre, description, état, et un bouton « Guide » pour savoir comment le débloquer.</summary>
public class AchGridWindow : Window
{
    static readonly Color Neon = Color.FromRgb(0x00, 0xf0, 0xff), Green = Color.FromRgb(0x4a, 0xde, 0x80);
    static readonly object FileGate = new();
    static string ItemsFile => System.IO.Path.Combine(Paths.Data, "ach_items.json");

    readonly MainWindow main;
    readonly AchGame game;
    readonly StackPanel rows = new() { Margin = new Thickness(28, 6, 28, 24) };
    readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 0, 0, 10) };
    readonly TextBlock info = new() { Foreground = new SolidColorBrush(Color.FromRgb(0x8f, 0x98, 0xa0)), FontSize = 14, Margin = new Thickness(28, 0, 0, 10) };
    List<AchItem> items = new();
    string filter = "all";
    string pending;       // message affiché pendant la mise à jour en arrière-plan

    public AchGridWindow(MainWindow main, Window owner, AchGame g)
    {
        this.main = main; game = g; Owner = owner;
        Title = "Succès — " + g.Name;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized;
        Background = new LinearGradientBrush(Color.FromRgb(0x0b, 0x0f, 0x1e), Color.FromRgb(0x1a, 0x0b, 0x2e), 45);

        var close = new Button { Content = "✕", Width = 46, Height = 40, FontSize = 18, Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
        close.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var head = new StackPanel { Margin = new Thickness(28, 22, 70, 8) };
        head.Children.Add(new TextBlock { Text = "🏆 " + g.Name.ToUpperInvariant(), FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 30, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Neon),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Neon, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.8 } });
        head.Children.Add(new TextBlock { Text = g.Detail, Foreground = new SolidColorBrush(Color.FromRgb(0xb3, 0x6b, 0xff)), FontSize = 14, Margin = new Thickness(2, 2, 0, 0) });

        var top = new StackPanel();
        top.Children.Add(head); top.Children.Add(info); top.Children.Add(chips);
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rows });

        var root = new Grid();
        root.Children.Add(body); root.Children.Add(close);
        Content = root;
        Loaded += async (_, _) => await LoadAsync();
    }

    static string CacheKey(AchGame g) => MainWindow.NormName(g.Name) + "|" + MainWindow.NormName(g.Detail ?? "");

    async Task LoadAsync()
    {
        // 1) affichage immédiat depuis la mémoire locale
        Dictionary<string, List<AchItem>> cache;
        lock (FileGate) cache = Json.Read<Dictionary<string, List<AchItem>>>(ItemsFile) ?? new();
        var key = CacheKey(game);
        if (cache.TryGetValue(key, out var cached) && cached.Count > 0)
        {
            items = cached; pending = "mise à jour…"; Render();
        }
        else { pending = "lecture des succès…"; Render(); }

        // 2) mise à jour en arrière-plan, sans écran de chargement
        try
        {
            var fresh = await main.LoadAchItemsAsync(game);
            if (!IsLoaded) return;
            items = fresh; pending = null;
            lock (FileGate) { cache = Json.Read<Dictionary<string, List<AchItem>>>(ItemsFile) ?? new(); cache[key] = fresh; Json.Write(ItemsFile, cache); }
            Render(main.AchNote);
        }
        catch (Exception ex)
        {
            if (!IsLoaded) return;
            main.LogAdd($"Succès {game.Name} : {ex.Message}");
            pending = null;
            if (items.Count > 0) Render("mise à jour impossible");
            else { info.Text = "✖ " + ex.Message; info.Foreground = new SolidColorBrush(Color.FromRgb(0xff, 0x6b, 0x6b)); }
        }
    }

    void Render(string note = null)
    {
        int got = items.Count(x => x.Earned == true), known = items.Count(x => x.Earned != null);
        info.Text = (items.Count > 0 ? $"{items.Count} succès" : "")
            + (known > 0 ? $"  ·  {got} débloqué(s)  ·  {known - got} à débloquer" : "")
            + (pending != null ? "  ·  " + pending : "") + (note != null ? "  ·  " + note : "");

        chips.Children.Clear();
        void Chip(string key, string label)
        {
            var b = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(filter == key ? Color.FromRgb(0x00, 0x8f, 0x99) : Color.FromRgb(0x24, 0x34, 0x4a)),
                Child = new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 13 } };
            b.MouseLeftButtonUp += (_, _) => { filter = key; Render(note); };
            chips.Children.Add(b);
        }
        Chip("all", "Tous"); Chip("yes", "✔ Débloqués"); Chip("no", "🔒 À débloquer");

        rows.Children.Clear();
        var toTranslate = new List<(AchItem Item, TextBlock Title, TextBlock Body)>();
        var muted = new SolidColorBrush(Color.FromRgb(0x8f, 0x98, 0xa0));
        foreach (var it in items.Where(x => filter == "all" || (filter == "yes" ? x.Earned == true : x.Earned != true)))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(12, 10, 14, 10), BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromRgb(0x0b, 0x12, 0x20)), BorderBrush = new SolidColorBrush(it.Earned == true ? Green : Color.FromRgb(0x2a, 0x3a, 0x52)) };
            if (!string.IsNullOrWhiteSpace(it.Icon))
            {
                var img = new Image { Stretch = Stretch.UniformToFill };
                try { var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(it.Icon); bi.DecodePixelWidth = 128; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); img.Source = bi; } catch { }
                icon.Child = img;
            }
            else icon.Child = new TextBlock { Text = "🏆", FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (it.Earned == false) icon.Opacity = 0.45;

            var t = new TextBlock { Text = it.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Opacity = it.Earned == false ? 0.8 : 1 };
            var d = new TextBlock { Text = it.Desc, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xb8, 0xc4, 0xd0)), Margin = new Thickness(0, 3, 0, 0) };
            var meta = new List<string>();
            if (it.Rarity is double rr) meta.Add($"{rr:0.#} % des joueurs");
            if (it.Points > 0) meta.Add(it.Points + " pts");
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
            col.Children.Add(t);
            if (!string.IsNullOrWhiteSpace(it.Desc)) col.Children.Add(d);
            if (meta.Count > 0) col.Children.Add(new TextBlock { Text = string.Join("  ·  ", meta), FontSize = 12, Foreground = muted, Margin = new Thickness(0, 4, 0, 0) });
            col.Children.Add(new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0),
                Text = it.Date > 0 ? "✔ Débloqué le " + DateTimeOffset.FromUnixTimeSeconds((long)it.Date).LocalDateTime.ToString("dddd d MMMM yyyy 'à' HH:mm", new System.Globalization.CultureInfo("fr-FR"))
                     : it.Earned == true ? "✔ Débloqué" : it.Earned == false ? "🔒 Non débloqué" : "",
                Foreground = it.Earned == true ? new SolidColorBrush(Green) : muted });
            Grid.SetColumn(col, 1);

            var guide = new Button { Content = "📖  Guide", Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0x00, 0x6f, 0x78)), Foreground = Brushes.White, BorderThickness = new Thickness(0), ToolTip = "Comment débloquer ce succès" };
            var itemRef = it;
            guide.Click += (_, _) => new AchGuideWindow(this, game.Name, itemRef.Title, itemRef.Url, MainWindow.AchKind(game.Detail)).Show();
            Grid.SetColumn(guide, 2);

            row.Children.Add(icon); row.Children.Add(col); row.Children.Add(guide);
            rows.Children.Add(new Border { Child = row, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x16, 0x20, 0x2d)),
                BorderBrush = new SolidColorBrush(it.Earned == true ? Color.FromArgb(0x70, Green.R, Green.G, Green.B) : Color.FromRgb(0x24, 0x34, 0x4a)), BorderThickness = new Thickness(1) });
            if (it.Lang != "fr") toTranslate.Add((it, t, d));
        }
        if (main.Cfg.Translate) _ = TranslateAsync(toTranslate);
    }

    async Task TranslateAsync(List<(AchItem Item, TextBlock Title, TextBlock Body)> rowsList)
    {
        var gate = new SemaphoreSlim(3);
        await Task.WhenAll(rowsList.Select(async r =>
        {
            await gate.WaitAsync();
            try
            {
                if (!IsLoaded) return;
                var src = (r.Item.Title + "\n" + r.Item.Desc).Trim();
                int h; unchecked { h = 23; foreach (var c in src) h = h * 31 + c; if (h == int.MinValue) h = 0; }
                var fr = await main.Translator.TranslateAsync(-Math.Abs(h % 2000000000) - 1, src, CancellationToken.None);
                if (!IsLoaded || string.IsNullOrWhiteSpace(fr)) return;
                var parts = fr.Split(new[] { '\n' }, 2, StringSplitOptions.RemoveEmptyEntries);
                r.Title.Text = parts[0].Trim();
                if (parts.Length > 1) r.Body.Text = parts[1].Trim();
            }
            catch { }
            finally { gate.Release(); }
        }));
    }
}
