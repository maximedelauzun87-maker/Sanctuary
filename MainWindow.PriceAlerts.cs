using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RAWGame;

public partial class MainWindow
{
    record PriceDeal(string Name, string Sale, string Normal, int Savings, string Store, string DealId);

    bool priceBusy;
    static string PriceFile => Path.Combine(Paths.Data, "price_alerts.json");

    static int PriceMinSavings()
    {
        try { var f = Path.Combine(Paths.Data, "price_alert_min.txt"); if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out var n) && n is >= 5 and <= 95) return n; } catch { }
        return 50;          // alerte à partir de -50 % (modifiable : un nombre dans price_alert_min.txt)
    }

    List<(string Name, string Sale, string Normal, int Savings, string Store, string DealId)> dealList = new();

    /// <summary>Relit les bons plans gardés et met à jour le bouton 🔔 de la barre du haut (nombre d'offres).</summary>
    /// <summary>Promotion en cours pour ce jeu de la liste de souhaits (null s'il n'y en a pas).</summary>
    internal (string Sale, int Savings)? DealFor(Game g)
    {
        try { var k = NormName(g.Name); foreach (var d in dealList) if (NormName(d.Name) == k) return (d.Sale, d.Savings); } catch { }
        return null;
    }

    /// <summary>Jeux de la liste de souhaits qui sont en promotion (onglet « Bons plans » du Big Picture).</summary>
    internal List<Game> DealGames()
    {
        List<Game> wish; lock (lib.Lock) wish = lib.Games.Values.Where(g => g.Status == "toplay" && !g.Hidden).ToList();
        var res = wish.Where(g => DealFor(g) != null).OrderByDescending(g => DealFor(g).Value.Savings).ToList();
        foreach (var g in res) { try { ApplyLibStatus(g); } catch { } }
        return res;
    }

    internal void ShowCachedDeals()
    {
        try
        {
            dealList.Clear();
            var js = File.Exists(PriceFile) ? JsonNode.Parse(File.ReadAllText(PriceFile)) : null;
            foreach (var d in js?["deals"]?.AsArray() ?? new JsonArray())
                dealList.Add((d?["name"]?.GetValue<string>() ?? "", d?["sale"]?.GetValue<string>() ?? "?", d?["normal"]?.GetValue<string>() ?? "?", d?["savings"]?.GetValue<int>() ?? 0, d?["store"]?.GetValue<string>() ?? "", d?["dealId"]?.GetValue<string>() ?? ""));
            dealList = dealList.OrderByDescending(x => x.Savings).ToList();
            if (DealsBtn != null)
            {
                DealsBtn.Content = dealList.Count > 0 ? "🔔 " + dealList.Count : "🔔";
                DealsBtn.ToolTip = dealList.Count > 0 ? "Bons plans sur ta liste de souhaits" : "Aucun bon plan pour l'instant (liste de souhaits)";
                DealsBtn.Foreground = dealList.Count > 0 ? new SolidColorBrush(Color.FromRgb(0x5B, 0xE3, 0x9A)) : Res("TextBrush");
            }
        }
        catch { }
    }

    System.Windows.Controls.Primitives.Popup dealsPopup;

    internal int DealCount => dealList.Count;

    internal void TopDeals_Click(object sender, RoutedEventArgs e)
    {
        ShowCachedDeals();
        if (dealsPopup == null)
            dealsPopup = new System.Windows.Controls.Primitives.Popup { StaysOpen = false, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        if (dealsPopup.IsOpen) { dealsPopup.IsOpen = false; return; }
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = "💸  Bons plans (liste de souhaits)", FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 8) });
        if (dealList.Count == 0)
            list.Children.Add(new TextBlock { Text = "Aucune promotion à " + PriceMinSavings() + " % ou plus pour l'instant. Sanctuary vérifie quand tu ouvres l'Accueil (au plus toutes les 12 h).", TextWrapping = TextWrapping.Wrap, Foreground = Res("MutedBrush"), FontSize = 12 });
        foreach (var d in dealList)
        {
            var url = "https://www.cheapshark.com/redirect?dealID=" + d.DealId;
            var row = new Border { Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 2) };
            var st = new StackPanel();
            st.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            st.Children.Add(new TextBlock { Text = "$" + d.Sale + "  (au lieu de $" + d.Normal + ")  ·  −" + d.Savings + " %" + (d.Store.Length > 0 ? "  ·  " + d.Store : ""), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0xE3, 0x9A)) });
            row.Child = st;
            row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => { dealsPopup.IsOpen = false; OpenInBrowser(url); };
            list.Children.Add(row);
        }
        list.Children.Add(new TextBlock { Text = "Prix en dollars (CheapShark) · un clic ouvre l'offre.", FontSize = 11, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) });
        dealsPopup.Child = new Border { Width = 380, Background = Res("PanelBrush"), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5 }, Child = new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        dealsPopup.PlacementTarget = sender as UIElement; dealsPopup.IsOpen = true;
    }

    /// <summary>Vérifie les prix des jeux de la liste de souhaits (CheapShark, sans clé), au plus toutes les 12 h, à l'ouverture de l'accueil.</summary>
    async Task CheckPriceAlertsAsync()
    {
        ShowCachedDeals();
        if (priceBusy) return;
        try
        {
            JsonNode old = null; try { if (File.Exists(PriceFile)) old = JsonNode.Parse(File.ReadAllText(PriceFile)); } catch { }
            if (old?["last"] != null && DateTime.TryParse(old["last"].GetValue<string>(), out var last) && (DateTime.Now - last).TotalHours < 12) return;
            List<Game> wish; lock (lib.Lock) wish = lib.Games.Values.Where(g => g.Status == "toplay" && !g.Hidden).Take(80).ToList();
            if (wish.Count == 0) return;
            priceBusy = true;
            int min = PriceMinSavings();
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0");
            var stores = new Dictionary<string, string>();
            try { foreach (var s in JsonNode.Parse(await http.GetStringAsync("https://www.cheapshark.com/api/1.0/stores"))?.AsArray() ?? new JsonArray()) stores[s?["storeID"]?.GetValue<string>() ?? ""] = s?["storeName"]?.GetValue<string>() ?? ""; } catch { }
            var found = new List<PriceDeal>();
            foreach (var g in wish)
            {
                try
                {
                    var url = g.SteamApp > 0
                        ? "https://www.cheapshark.com/api/1.0/deals?onSale=1&pageSize=1&sortBy=Price&steamAppID=" + g.SteamApp
                        : "https://www.cheapshark.com/api/1.0/deals?onSale=1&pageSize=1&sortBy=Price&exact=1&title=" + Uri.EscapeDataString(g.Name);
                    var arr = JsonNode.Parse(await http.GetStringAsync(url))?.AsArray();
                    var d = arr != null && arr.Count > 0 ? arr[0] : null;
                    if (d == null) continue;
                    if (g.SteamApp <= 0 && NormName(d["title"]?.GetValue<string>() ?? "") != NormName(g.Name)) continue;
                    int sav = (int)Math.Round(double.Parse(d["savings"]?.GetValue<string>() ?? "0", System.Globalization.CultureInfo.InvariantCulture));
                    if (sav < min) continue;
                    stores.TryGetValue(d["storeID"]?.GetValue<string>() ?? "", out var sn);
                    found.Add(new PriceDeal(g.Name, d["salePrice"]?.GetValue<string>() ?? "?", d["normalPrice"]?.GetValue<string>() ?? "?", sav, sn ?? "", d["dealID"]?.GetValue<string>() ?? ""));
                }
                catch { }
                await Task.Delay(250);
            }
            var oldIds = new HashSet<string>((old?["notified"]?.AsArray() ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
            var fresh = found.Where(f => !oldIds.Contains(f.Name + "|" + f.Sale)).ToList();
            var o = new JsonObject { ["last"] = DateTime.Now.ToString("s") };
            var da = new JsonArray(); foreach (var f in found) da.Add(new JsonObject { ["name"] = f.Name, ["sale"] = f.Sale, ["normal"] = f.Normal, ["savings"] = f.Savings, ["store"] = f.Store, ["dealId"] = f.DealId });
            o["deals"] = da;
            var na = new JsonArray(); foreach (var id in oldIds.Where(x => x.Length > 0)) na.Add(id); foreach (var f in fresh) na.Add(f.Name + "|" + f.Sale);
            o["notified"] = na;
            File.WriteAllText(PriceFile, o.ToJsonString());
            ShowCachedDeals();
            if (fresh.Count > 0)
            {
                var b = fresh.OrderByDescending(f => f.Savings).First();
                LogAdd("Bon plan : " + b.Name + " à $" + b.Sale + " (−" + b.Savings + " %)" + (fresh.Count > 1 ? " et " + (fresh.Count - 1) + " autre(s)" : ""));
                try { tray?.ShowBalloonTip(8000, "Bon plan sur ta liste de souhaits", b.Name + " à $" + b.Sale + " (−" + b.Savings + " %)" + (fresh.Count > 1 ? "  +" + (fresh.Count - 1) + " autre(s)" : ""), System.Windows.Forms.ToolTipIcon.Info); } catch { }
            }
        }
        catch { }
        finally { priceBusy = false; }
    }
}
