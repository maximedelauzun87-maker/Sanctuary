using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Liste des succès / trophées d'un jeu, présentée comme sur Steam : icône, nom, description, rareté, date de déblocage.</summary>
public class TrophyListWindow : Window
{
    readonly MainWindow main;
    readonly AchGame game;
    readonly CancellationTokenSource cts = new();
    readonly TextBlock info = new(), headline = new();
    readonly StackPanel list = new();
    readonly ProgressBar bar = new();
    List<AchItem> items = new();
    static readonly object fileGate = new();
    static string ItemsFile => System.IO.Path.Combine(Paths.Data, "ach_items.json");

    // palette « Steam »
    static Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    static readonly Brush Bg = B("#1b2838"), Panel = B("#16202d"), Text = B("#c7d5e0"), Muted = B("#8f98a0"), Blue = B("#66c0f4"), Green = B("#a4d007");

    public TrophyListWindow(Window owner, MainWindow main, AchGame game)
    {
        this.main = main; this.game = game;
        Owner = owner; Title = "Succès — " + game.Name;
        Width = 900; Height = 820; MinWidth = 620; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI");
        Background = Bg; Foreground = Text;
        Closed += (_, _) => cts.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };

        var title = new TextBlock { Text = game.Name, FontSize = 24, FontWeight = FontWeights.Light, Foreground = Text, TextWrapping = TextWrapping.Wrap };
        headline.FontSize = 13; headline.Foreground = Muted; headline.Margin = new Thickness(0, 8, 0, 6);
        bar.Minimum = 0; bar.Maximum = 100; bar.Value = game.Percent; bar.Height = 8; bar.BorderThickness = new Thickness(0);
        bar.Foreground = Blue; bar.Background = B("#0e141b");
        info.FontSize = 12; info.Foreground = Muted; info.TextWrapping = TextWrapping.Wrap; info.Margin = new Thickness(0, 8, 0, 0);

        var pageBtn = new Button { Content = "Ouvrir la page du jeu", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 10, 8, 0) };
        pageBtn.Click += (_, _) => _ = main.OpenGameForAchAsync(game);
        var closeBtn = new Button { Content = "Fermer", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 10, 0, 0) };
        closeBtn.Click += (_, _) => Close();
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        btns.Children.Add(pageBtn); btns.Children.Add(closeBtn);

        var head = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        head.Children.Add(title); head.Children.Add(headline); head.Children.Add(bar); head.Children.Add(info); head.Children.Add(btns);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(24, 0, 24, 24), Child = list } };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(head);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = root;
        headline.Text = game.Sub;
        Loaded += (_, _) => _ = LoadAsync();
    }

    async Task LoadAsync()
    {
        var key = MainWindow.NormName(game.Name) + "|" + MainWindow.NormName(game.Detail ?? "");
        Dictionary<string, List<AchItem>> cache;
        lock (fileGate) cache = Json.Read<Dictionary<string, List<AchItem>>>(ItemsFile) ?? new();
        if (cache.TryGetValue(key, out var cached) && cached.Count > 0) { items = cached; Render("mise à jour…"); }
        else info.Text = "Lecture de vos succès…";
        try
        {
            var fresh = await main.LoadAchItemsAsync(game);
            if (!IsLoaded) return;
            items = fresh; cache[key] = fresh;
            lock (fileGate) Json.Write(ItemsFile, cache);
            Render(main.AchNote);
        }
        catch (Exception ex)
        {
            main.LogAdd($"Succès {game.Name} : {ex.Message}");
            if (!IsLoaded) return;
            if (items.Count > 0) Render("(mise à jour impossible : " + ex.Message + ")");
            else info.Text = "✖ " + ex.Message;
        }
    }

    static string Fr(double ts)
    {
        var d = DateTimeOffset.FromUnixTimeSeconds((long)ts).LocalDateTime;
        var fr = new System.Globalization.CultureInfo("fr-FR");
        return "✔ Débloqué le " + d.ToString("dddd d MMMM yyyy", fr) + " à " + d.ToString("HH:mm", fr);
    }

    void Render(string note)
    {
        int got = items.Count(x => x.Earned == true), known = items.Count(x => x.Earned != null);
        if (known > 0)
        {
            int pct = items.Count > 0 ? (int)Math.Round(100.0 * got / items.Count) : 0;
            headline.Text = $"Succès : {got} sur {items.Count} ({pct} %)";
            bar.Value = pct;
        }
        else headline.Text = $"{items.Count} succès";
        var dated = items.Where(x => x.Earned == true && x.Date > 0).OrderBy(x => x.Date).ToList();
        var stat = new List<string>();
        if (known > 0) stat.Add($"{got} débloqué(s) · {items.Count - got} verrouillé(s)");
        if (dated.Count > 0)
        {
            string F(double ts) => DateTimeOffset.FromUnixTimeSeconds((long)ts).LocalDateTime.ToString("d MMM yyyy à HH:mm", new System.Globalization.CultureInfo("fr-FR"));
            stat.Add("premier : " + F(dated.First().Date));
            stat.Add("dernier : " + F(dated.Last().Date));
        }
        if (note != null) stat.Add(note);
        info.Text = string.Join("  ·  ", stat);

        list.Children.Clear();
        var rows = new List<(AchItem Item, TextBlock Title, TextBlock Body)>();

        void Section(string label, IEnumerable<AchItem> src)
        {
            var arr = src.ToList();
            if (arr.Count == 0) return;
            list.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Blue, Margin = new Thickness(0, 14, 0, 6) });
            foreach (var it in arr) list.Children.Add(Row(it, rows));
        }
        if (known > 0)
        {
            Section($"Débloqués ({got})", items.Where(x => x.Earned == true).OrderByDescending(x => x.Date));
            Section($"Verrouillés ({items.Count - got})", items.Where(x => x.Earned != true));
        }
        else Section("Succès (état débloqué / verrouillé inconnu)", items);
        if (main.Cfg.Translate) _ = TranslateAsync(rows);
    }

    UIElement Row(AchItem it, List<(AchItem, TextBlock, TextBlock)> rows)
    {
        bool locked = it.Earned != true;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var img = new Image { Width = 64, Height = 64, Stretch = Stretch.UniformToFill, Opacity = locked && it.Earned != null ? 0.75 : 1 };
        var imgBox = new Border { Width = 64, Height = 64, Background = B("#0e141b"), VerticalAlignment = VerticalAlignment.Top, Child = img };
        _ = LoadIconAsync(img, it.Icon);

        var t = new TextBlock { Text = it.Title, FontSize = 15, Foreground = locked ? Muted : Brushes.White, TextWrapping = TextWrapping.Wrap };
        var d = new TextBlock { Text = it.Desc, FontSize = 12.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var col = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(t);
        if (!string.IsNullOrWhiteSpace(it.Desc)) col.Children.Add(d);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 150 };
        if (it.Rarity is double r)
        {
            right.Children.Add(new TextBlock { Text = r.ToString("0.0", new System.Globalization.CultureInfo("fr-FR")) + " %", FontSize = 18, Foreground = Blue, HorizontalAlignment = HorizontalAlignment.Right });
            right.Children.Add(new TextBlock { Text = "des joueurs", FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Right });
        }
        if (it.Earned == true)
            right.Children.Add(new TextBlock
            {
                Text = it.Date > 0 ? Fr(it.Date) : "✔ Débloqué", FontSize = 11, Foreground = Green, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 4, 0, 0),
            });
        else if (it.Earned == false)
            right.Children.Add(new TextBlock { Text = "🔒 Non débloqué", FontSize = 11, Foreground = Muted, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 4, 0, 0) });

        Grid.SetColumn(col, 1); Grid.SetColumn(right, 2);
        grid.Children.Add(imgBox); grid.Children.Add(col); grid.Children.Add(right);
        rows.Add((it, t, d));
        return new Border { Background = Panel, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 4), Child = grid };
    }

    async Task LoadIconAsync(Image img, string url)
    {
        if (string.IsNullOrEmpty(url)) return;
        try
        {
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.UriSource = new Uri(url); bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze();
                img.Source = bi;
            }
            else
            {
                var bs = await main.Covers.ThumbAsync(url, 128);
                if (bs != null && IsLoaded) img.Source = bs;
            }
        }
        catch { }
    }

    async Task TranslateAsync(List<(AchItem Item, TextBlock Title, TextBlock Body)> rows)
    {
        var gate = new SemaphoreSlim(3);
        await Task.WhenAll(rows.Where(r => r.Item.Lang != "fr").Select(async r =>
        {
            await gate.WaitAsync();
            try
            {
                if (!IsLoaded) return;
                var src = (r.Item.Title + "\n" + r.Item.Desc).Trim();
                int id = -Math.Abs(Hash(src) % 2000000000) - 1;        // identifiant négatif : jamais confondu avec un jeu
                var fr = await main.Translator.TranslateAsync(id, src, cts.Token);
                if (!IsLoaded || string.IsNullOrWhiteSpace(fr)) return;
                var parts = fr.Split(new[] { '\n' }, 2, StringSplitOptions.RemoveEmptyEntries);
                r.Title.Text = parts[0].Trim();
                if (parts.Length > 1) r.Body.Text = parts[1].Trim();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { main.LogAdd("Traduction d'un succès : " + ex.Message); }
            finally { gate.Release(); }
        }));
    }

    static int Hash(string s) { unchecked { int h = 23; foreach (var c in s) h = h * 31 + c; return h == int.MinValue ? 0 : h; } }
}
