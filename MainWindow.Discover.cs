using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>« File de découverte » façon Steam : un jeu à la fois, choisi d'après les genres que tu joues, parmi ceux que tu n'as pas.</summary>
public partial class MainWindow
{
    sealed class DiscItem { public Game G; public string Summary; public List<IgdbClient.MediaItem> Media = new(); }

    bool discInit, discLoading;
    readonly List<DiscItem> discQueue = new();
    int discPos, discTotal;
    Grid discBody; TextBlock discInfo; Button discPrevH, discNextH;
    static string DiscSkipFile => Path.Combine(Paths.Data, "discover_skip.json");
    HashSet<int> discSkip;

    void DiscSave() { try { Json.Write(DiscSkipFile, discSkip.ToList()); } catch { } }

    void OpenDiscoverPage()
    {
        if (!discInit)
        {
            discInit = true;
            try { discSkip = new HashSet<int>(Json.Read<List<int>>(DiscSkipFile) ?? new List<int>()); } catch { discSkip = new(); }
            var g = new Grid(); DiscHost.Child = g;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var titleRow = new DockPanel { LastChildFill = true };
            discPrevH = new Button { Content = "◀  Précédent", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), FontWeight = FontWeights.SemiBold };
            discNextH = new Button { Content = "Suivant  ▶", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), FontWeight = FontWeights.SemiBold };
            discPrevH.Click += (_, _) => { if (discPos > 0) { discPos--; DiscShow(); } };
            discNextH.Click += (_, _) => DiscNext();
            DockPanel.SetDock(discNextH, Dock.Right); DockPanel.SetDock(discPrevH, Dock.Right);
            titleRow.Children.Add(discNextH); titleRow.Children.Add(discPrevH);
            titleRow.Children.Add(new TextBlock { Text = "🔭  File de découverte", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(titleRow);
            discInfo = new TextBlock { Foreground = Res("MutedBrush"), Margin = new Thickness(0, 4, 0, 0), Text = "Des jeux au hasard que tu n'as pas dans ta collection." };
            head.Children.Add(discInfo);
            Grid.SetRow(head, 0); g.Children.Add(head);
            discBody = new Grid { MinHeight = 400 };
            Grid.SetRow(discBody, 1); g.Children.Add(discBody);
        }
        if (discLoading) return;
        if (discQueue.Count == 0 || discPos >= discQueue.Count) _ = DiscLoadAsync(); else if (discBody.Children.Count == 0) DiscShow();
    }

    async Task DiscLoadAsync()
    {
        if (discLoading) return; discLoading = true;
        try
        {
            discBody.Children.Clear();
            discBody.Children.Add(new TextBlock { Text = "Recherche de jeux pour toi…", Foreground = Res("MutedBrush"), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (!igdb.HasIgdb) { discBody.Children.Clear(); discBody.Children.Add(new TextBlock { Text = "Renseigne tes identifiants IGDB dans Paramètres.", Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); return; }

            List<Game> mine; HashSet<string> have; HashSet<int> haveIds;
            lock (lib.Lock)
            {
                mine = lib.Games.Values.Where(g => g.Status != "toplay").ToList();
                have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
                haveIds = new HashSet<int>(lib.Games.Values.Select(g => g.Id));
            }
            // jeux totalement aléatoires (hors ma bibliothèque) : page au hasard dans un large lot de jeux PC bien notés
            var rnd = new Random();
            var where = "cover != null & total_rating >= 70 & total_rating_count >= 15 & version_parent = null & platforms = (6)";
            var items = new List<DiscItem>();
            foreach (var maxOff in new[] { 3000, 800, 0 })
            {
                var body = $"fields id,name,slug,summary,first_release_date,cover.image_id,screenshots.image_id,videos.video_id,videos.name,genres.name,platforms.name,total_rating; where {where}; sort id asc; limit 150; offset {rnd.Next(0, maxOff + 1)};";
                var js = await MetaSources.IgdbPostAsync(igdb.Http, "games", body, cfg.IgdbId.Trim(), cfg.IgdbSecret.Trim());
                if (js is JsonArray arr)
                    foreach (var x in arr)
                    {
                        var name = x?["name"]?.ToString(); if (string.IsNullOrWhiteSpace(name)) continue;
                        int rid = x["id"].GetValue<int>(); int gid = IgdbClient.IgdbBase + rid;
                        if (haveIds.Contains(gid) || have.Contains(NormName(name)) || discSkip.Contains(gid)) continue;
                        var g = new Game
                        {
                            Id = gid, Name = name, Slug = x["slug"]?.ToString() ?? "",
                            Released = x["first_release_date"] != null ? DateTimeOffset.FromUnixTimeSeconds(x["first_release_date"].GetValue<long>()).UtcDateTime.ToString("yyyy-MM-dd") : null,
                            Image = x["cover"]?["image_id"] != null ? $"https://images.igdb.com/igdb/image/upload/t_cover_big/{x["cover"]["image_id"]}.jpg" : null,
                            Rating = x["total_rating"] != null ? Math.Round(x["total_rating"].GetValue<double>() / 20, 1) : null,
                        };
                        if (x["genres"] is JsonArray ga) foreach (var q in ga) { var t = q?["name"]?.ToString(); if (!string.IsNullOrEmpty(t)) g.Genres.Add(t); }
                        g.Platforms.Add("PC");
                        var it = new DiscItem { G = g, Summary = x["summary"]?.ToString() };
                        if (x["videos"] is JsonArray va) foreach (var q in va.Take(2)) { var vid = q?["video_id"]?.ToString(); if (vid != null) it.Media.Add(new IgdbClient.MediaItem(true, $"https://i.ytimg.com/vi/{vid}/hqdefault.jpg", "https://www.youtube.com/watch?v=" + vid, q["name"]?.ToString() ?? "Bande-annonce")); }
                        if (x["screenshots"] is JsonArray sa) foreach (var q in sa.Take(8)) { var id = q?["image_id"]?.ToString(); if (id != null) it.Media.Add(new IgdbClient.MediaItem(false, $"https://images.igdb.com/igdb/image/upload/t_screenshot_med/{id}.jpg", $"https://images.igdb.com/igdb/image/upload/t_1080p/{id}.jpg", "Capture d'écran")); }
                        items.Add(it);
                    }
                if (items.Count > 0) break;
            }
            discQueue.Clear(); discPos = 0;
            discQueue.AddRange(items.OrderBy(_ => rnd.Next()).Take(20));
            discTotal = discQueue.Count;
        }
        catch (Exception ex) { LogAdd("Découverte : " + ex.Message); discBody.Children.Clear(); discBody.Children.Add(new TextBlock { Text = "Impossible de charger les suggestions : " + ex.Message, Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }); discLoading = false; return; }
        discLoading = false;
        DiscShow();
    }

    void DiscNext() { discPos++; if (discPos >= discQueue.Count) _ = DiscLoadAsync(); else DiscShow(); }

    void DiscShow()
    {
        discBody.Children.Clear();
        if (discQueue.Count == 0) { discBody.Children.Add(new TextBlock { Text = "Plus de suggestions pour le moment.", Foreground = Res("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); return; }
        var it = discQueue[discPos]; var g = it.G;
        discPrevH.IsEnabled = discPos > 0;
        discInfo.Text = $"Suggestion {discPos + 1} / {discTotal}  ·  jeu au hasard, absent de ta collection.";

        var root = new Grid(); root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        BitmapImage Img(string u) { var b = new BitmapImage(); b.BeginInit(); b.UriSource = new Uri(u); b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); return b; }
        var cover = new Border { Width = 270, Height = 380, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = Res("CardBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 26, 0), Cursor = Cursors.Hand };
        if (g.Image != null) { try { cover.Child = new Image { Source = Img(g.Image), Stretch = Stretch.UniformToFill }; } catch { } }
        cover.MouseLeftButtonUp += (_, _) => OpenDetail(g);
        Grid.SetColumn(cover, 0); root.Children.Add(cover);

        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = g.Name, FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap });
        var meta = new List<string>();
        if (!string.IsNullOrEmpty(g.Released) && g.Released.Length >= 4) meta.Add(g.Released.Substring(0, 4));
        if (g.Genres.Count > 0) meta.Add(string.Join(", ", g.Genres.Select(Fr.Genre)));
        if (g.Rating.HasValue) meta.Add("IGDB " + (g.Rating.Value * 20).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " / 100");
        right.Children.Add(new TextBlock { Text = string.Join("  ·  ", meta), Foreground = Res("MutedBrush"), Margin = new Thickness(0, 6, 0, 12), TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(it.Summary))
            right.Children.Add(new TextBlock { Text = it.Summary, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap, MaxHeight = 120, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 14) });
        if (it.Media.Count > 0)
        {
            var strip = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
            for (int mi = 0; mi < it.Media.Count; mi++)
            {
                int idx = mi; var m = it.Media[mi];
                var b = new Border { Width = 230, Height = 130, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 10, 10), Background = Res("CardBrush"), Cursor = Cursors.Hand };
                var cell = new Grid();
                try { cell.Children.Add(new Image { Source = Img(m.Thumb), Stretch = Stretch.UniformToFill }); } catch { }
                if (m.IsVideo)
                    cell.Children.Add(new TextBlock { Text = "▶", FontSize = 38, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 } });
                b.Child = cell;
                b.MouseLeftButtonUp += (_, _) => { try { new MediaWindow(this, g.Name, it.Media, idx) { ForceFull = m.IsVideo }.Show(); } catch (Exception ex) { LogAdd("Découverte (média) : " + ex.Message); } };
                strip.Children.Add(b);
            }
            right.Children.Add(strip);
        }
        Button Btn(string text, Action a, bool accent = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 10, 10), FontWeight = FontWeights.SemiBold };
            b.Click += (_, _) => a();
            return b;
        }
        var btns = new WrapPanel();
        btns.Children.Add(Btn("💙  Liste de souhaits", () => DiscAdd(g, "toplay")));
        btns.Children.Add(Btn("📖  Voir la fiche", () => OpenDetail(g)));
        btns.Children.Add(Btn("✖  Pas intéressé", () => { discSkip.Add(g.Id); DiscSave(); DiscNext(); }));
        right.Children.Add(btns);
        Grid.SetColumn(right, 1); root.Children.Add(right);
        discBody.Children.Add(root);
    }

    void DiscAdd(Game g, string status)
    {
        SetGameStatus(g, status); lib.Save();
        SetStatus($"✔ « {g.Name} » ajouté ({Statuts.Label(status)}).");
        DiscNext();
    }
}
