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
    record PriceDeal(string Name, string Sale, string Normal, int Savings, string Store, string Url, bool Low, double Num = 0);

    bool priceBusy;
    static string PriceFile => Path.Combine(Paths.Data, "price_alerts.json");

    static int PriceMinSavings()
    {
        try { var f = Path.Combine(Paths.Data, "price_alert_min.txt"); if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out var n) && n is >= 5 and <= 95) return n; } catch { }
        return 50;          // alerte à partir de -50 % (modifiable : un nombre dans price_alert_min.txt)
    }

    List<PriceDeal> dealList = new();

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
            bool v2 = (js?["v"]?.GetValue<int>() ?? 0) >= 2;          // anciennes données (dollars) ignorées : elles sont refaites en euros
            if (v2)
                foreach (var d in js?["deals"]?.AsArray() ?? new JsonArray())
                    dealList.Add(new PriceDeal(d?["name"]?.GetValue<string>() ?? "", d?["sale"]?.GetValue<string>() ?? "?", d?["normal"]?.GetValue<string>() ?? "", d?["savings"]?.GetValue<int>() ?? 0,
                        d?["store"]?.GetValue<string>() ?? "", d?["url"]?.GetValue<string>() ?? "", d?["low"]?.GetValue<bool>() ?? false));
            dealList = dealList.OrderByDescending(x => x.Low).ThenByDescending(x => x.Savings).ToList();
            if (DealsBtn != null)
            {
                DealsBtn.Content = dealList.Count > 0 ? "🔔 " + dealList.Count : "🔔";
                DealsBtn.ToolTip = dealList.Count > 0 ? "Prix bas sur ta liste de souhaits" : "Aucun prix bas pour l'instant (liste de souhaits)";
                DealsBtn.Foreground = Res("TextBrush");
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
        list.Children.Add(new TextBlock { Text = "💸  Prix bas (liste de souhaits)", FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 8) });
        if (dealList.Count == 0)
            list.Children.Add(new TextBlock { Text = "Aucun jeu de ta liste n'est au plus bas ni à −" + PriceMinSavings() + " % ou plus pour l'instant. Sanctuary vérifie quand tu ouvres l'Accueil (au plus toutes les 12 h).", TextWrapping = TextWrapping.Wrap, Foreground = Res("MutedBrush"), FontSize = 12 });
        foreach (var d in dealList)
        {
            var url = d.Url;
            var row = new Border { Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 2) };
            var st = new StackPanel();
            st.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            st.Children.Add(new TextBlock { Text = (d.Low ? "🏆 " : "") + d.Sale + (d.Normal.Length > 0 ? "  (au lieu de " + d.Normal + ")" : "") + (d.Savings > 0 ? "  ·  −" + d.Savings + " %" : "") + (d.Store.Length > 0 ? "  ·  " + d.Store : "") + (d.Low ? "  ·  plus bas jamais vu" : ""), FontSize = 12, Foreground = Res("MutedBrush") });
            var cmp = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var (cn, cu) in new[] { ("DLCompare", "https://www.dlcompare.fr/search?q=" + Uri.EscapeDataString(d.Name)), ("AllKeyShop", "https://www.allkeyshop.com/blog/catalogue/search-" + Uri.EscapeDataString(d.Name).Replace("%20", "+") + "/") })
            {
                var cl = new TextBlock { Text = cn, FontSize = 11, Foreground = Res("AccentBrush"), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 10, 0), ToolTip = "Comparer « " + d.Name + " » sur " + cn };
                var cuu = cu; cl.MouseLeftButtonUp += (s2, e2) => { e2.Handled = true; dealsPopup.IsOpen = false; OpenInBrowser(cuu); };
                cmp.Children.Add(cl);
            }
            st.Children.Add(cmp);
            row.Child = st;
            row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => { dealsPopup.IsOpen = false; if (!string.IsNullOrEmpty(url)) OpenInBrowser(url); };
            list.Children.Add(row);
        }
        list.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(cfg.ItadKey)
                ? "Prix en euros, converti depuis CheapShark (une vingtaine de boutiques PC). Pour comparer beaucoup plus de boutiques et voir le plus bas historique, mets ta clé IsThereAnyDeal (gratuite) sur la fiche d'un jeu de ta liste de souhaits."
                : "Prix en euros · IsThereAnyDeal (toutes les boutiques)" + (string.IsNullOrWhiteSpace(cfg.GgKey) ? "" : " + GG.deals (boutiques officielles et clés)") + " · 🏆 = au plus bas jamais vu · un clic ouvre l'offre.", TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) });
        var refresh = new TextBlock { Text = "↻ Vérifier maintenant", FontSize = 12, Cursor = Cursors.Hand, Foreground = Res("AccentBrush"), Margin = new Thickness(0, 6, 0, 0) };
        refresh.MouseLeftButtonUp += (_, _) => { dealsPopup.IsOpen = false; var chk = CheckPriceAlertsAsync(true); };
        list.Children.Add(refresh);
        dealsPopup.Child = new Border { Width = 380, Background = Res("PanelBrush"), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5 }, Child = new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        dealsPopup.PlacementTarget = sender as UIElement; dealsPopup.IsOpen = true;
    }

    /// <summary>Taux dollar → euro (Banque centrale européenne via Frankfurter), gardé 12 h ; 0 si indisponible.</summary>
    static double usdEur; static DateTime usdEurAt = DateTime.MinValue;
    static async Task<double> UsdEurAsync(HttpClient http)
    {
        if (usdEur > 0 && (DateTime.Now - usdEurAt).TotalHours < 12) return usdEur;
        try
        {
            var js = JsonNode.Parse(await http.GetStringAsync("https://api.frankfurter.app/latest?from=USD&to=EUR"));
            var r = js?["rates"]?["EUR"]?.GetValue<double>() ?? 0;
            if (r > 0) { usdEur = r; usdEurAt = DateTime.Now; }
        }
        catch { }
        return usdEur;
    }

    static string EurText(double amount) => amount <= 0 ? "Gratuit" : amount.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " €";

    /// <summary>Vérifie les prix des jeux de la liste de souhaits, en euros : IsThereAnyDeal (toutes les boutiques, plus bas historique) si une clé est saisie, sinon CheapShark converti. Au plus toutes les 12 h, à l'ouverture de l'accueil.</summary>
    async Task CheckPriceAlertsAsync(bool force = false)
    {
        ShowCachedDeals();
        if (priceBusy) return;
        try
        {
            JsonNode old = null; try { if (File.Exists(PriceFile)) old = JsonNode.Parse(File.ReadAllText(PriceFile)); } catch { }
            bool v2 = (old?["v"]?.GetValue<int>() ?? 0) >= 2;
            if (!force && v2 && old?["last"] != null && DateTime.TryParse(old["last"].GetValue<string>(), out var last) && (DateTime.Now - last).TotalHours < 12) return;
            List<Game> wish; lock (lib.Lock) wish = lib.Games.Values.Where(g => g.Status == "toplay" && !g.Hidden).Take(80).ToList();
            if (wish.Count == 0) return;
            priceBusy = true;
            int min = PriceMinSavings();
            var found = new List<PriceDeal>();
            bool itad = !string.IsNullOrWhiteSpace(cfg.ItadKey);
            if (itad)
            {
                try { found = await CheckWithItadAsync(wish, min); }
                catch (Exception ex) { LogAdd("Prix : IsThereAnyDeal indisponible (" + ex.Message + "), repli sur CheapShark."); itad = false; }
            }
            if (!itad) found = await CheckWithCheapSharkAsync(wish, min);
            if (!string.IsNullOrWhiteSpace(cfg.GgKey))
            {
                try { found = await MergeGgDealsAsync(wish, found, min); }
                catch (Exception ex) { LogAdd("Prix : GG.deals indisponible (" + ex.Message + ")"); }
            }

            var oldIds = new HashSet<string>((old?["notified"]?.AsArray() ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
            var fresh = found.Where(f => !oldIds.Contains(f.Name + "|" + f.Sale)).ToList();
            var o = new JsonObject { ["v"] = 2, ["last"] = DateTime.Now.ToString("s") };
            var da = new JsonArray(); foreach (var f in found) da.Add(new JsonObject { ["name"] = f.Name, ["sale"] = f.Sale, ["normal"] = f.Normal, ["savings"] = f.Savings, ["store"] = f.Store, ["url"] = f.Url, ["low"] = f.Low });
            o["deals"] = da;
            var na = new JsonArray(); foreach (var id in oldIds.Where(x => x.Length > 0)) na.Add(id); foreach (var f in fresh) na.Add(f.Name + "|" + f.Sale);
            o["notified"] = na;
            File.WriteAllText(PriceFile, o.ToJsonString());
            ShowCachedDeals();
            LogAdd("Prix : " + wish.Count + " jeu(x) de la liste de souhaits vérifié(s) (" + (itad ? "IsThereAnyDeal" : "CheapShark") + "), " + found.Count + " prix bas, " + fresh.Count + " nouveau(x).");
            if (fresh.Count > 0)
            {
                var b = fresh.OrderByDescending(f => f.Low).ThenByDescending(f => f.Savings).First();
                var txt = b.Name + " à " + b.Sale + (b.Savings > 0 ? " (−" + b.Savings + " %)" : "") + (b.Low ? " · plus bas jamais vu" : "") + (b.Store.Length > 0 ? " chez " + b.Store : "");
                LogAdd("Bon plan : " + txt + (fresh.Count > 1 ? " et " + (fresh.Count - 1) + " autre(s)" : ""));
                try { tray?.ShowBalloonTip(8000, b.Low ? "Prix au plus bas sur ta liste de souhaits" : "Bon plan sur ta liste de souhaits", txt + (fresh.Count > 1 ? "  +" + (fresh.Count - 1) + " autre(s)" : ""), System.Windows.Forms.ToolTipIcon.Info); } catch { }
            }
        }
        catch (Exception ex) { LogAdd("Prix : vérification impossible (" + ex.Message + ")"); }
        finally { priceBusy = false; }
    }

    /// <summary>GG.deals (comparateur officiel, clé gratuite) : ajoute ou remplace l'offre d'un jeu quand son meilleur prix (boutique officielle ou clé) est plus bas ou au plus bas historique.</summary>
    async Task<List<PriceDeal>> MergeGgDealsAsync(List<Game> wish, List<PriceDeal> found, int min)
    {
        var withSteam = wish.Where(g => g.SteamApp > 0).ToList();
        if (withSteam.Count == 0) return found;
        var map = await GgDealsClient.PricesAsync(cfg.GgKey, withSteam.Select(g => g.SteamApp));
        var res = found.ToList();
        foreach (var g in withSteam)
        {
            if (!map.TryGetValue(g.SteamApp, out var p)) continue;
            var cands = new List<(double V, bool Key)>();
            if (p.Retail is double r0) cands.Add((r0, false));
            if (p.Keyshops is double k0) cands.Add((k0, true));
            if (cands.Count == 0) continue;
            var best = cands.OrderBy(c => c.V).First();
            double hist = new[] { p.HistRetail, p.HistKeyshops }.Where(x => x.HasValue).Select(x => x.Value).DefaultIfEmpty(0).Min();
            bool isLow = hist > 0 && best.V <= hist + 0.005;
            double regular = p.Retail ?? 0;
            int cut = regular > best.V ? (int)Math.Round((1 - best.V / regular) * 100) : 0;
            if (!isLow && cut < min) continue;
            int idx = res.FindIndex(f => NormName(f.Name) == NormName(g.Name));
            if (idx >= 0 && (res[idx].Num <= 0 || best.V >= res[idx].Num - 0.005)) continue;          // l'offre déjà trouvée est aussi bonne : on la garde
            var deal = new PriceDeal(g.Name, GgDealsClient.Money(best.V, p.Currency), regular > best.V ? GgDealsClient.Money(regular, p.Currency) : "", cut, best.Key ? "boutique de clés (GG.deals)" : "boutique officielle (GG.deals)", p.Url, isLow, best.V);
            if (idx >= 0) res[idx] = deal; else res.Add(deal);
        }
        return res;
    }

    /// <summary>IsThereAnyDeal : meilleure offre en euros parmi toutes les boutiques ; retenue si elle est au plus bas historique ou si la réduction atteint le seuil.</summary>
    async Task<List<PriceDeal>> CheckWithItadAsync(List<Game> wish, int min)
    {
        var byId = new Dictionary<string, Game>();
        foreach (var g in wish)
        {
            try { var id = await ItadClient.IdAsync(cfg, g); if (!string.IsNullOrEmpty(id)) byId[id] = g; }
            catch (Exception ex) when (ex.Message.Contains("401") || ex.Message.Contains("403")) { throw; }          // clé refusée : repli sur CheapShark
            catch { }
        }
        var res = new List<PriceDeal>();
        var ids = byId.Keys.ToList();
        for (int i = 0; i < ids.Count; i += 40)
        {
            foreach (var e in await ItadClient.PricesManyAsync(cfg, ids.Skip(i).Take(40)))
            {
                try
                {
                    var id = e["id"]?.ToString(); if (id == null || !byId.TryGetValue(id, out var g)) continue;
                    var best = (e["deals"] as JsonArray ?? new JsonArray()).Where(d => d?["price"]?["amount"] != null).OrderBy(d => d["price"]["amount"].GetValue<double>()).FirstOrDefault();
                    if (best == null) continue;
                    double price = best["price"]["amount"].GetValue<double>(), reg = best["regular"]?["amount"]?.GetValue<double>() ?? 0;
                    double low = e["historyLow"]?["all"]?["amount"]?.GetValue<double>() ?? 0;
                    int cut = best["cut"]?.GetValue<int>() ?? 0;
                    bool isLow = low > 0 && price <= low + 0.005;
                    if (!isLow && cut < min) continue;
                    var cur = best["price"]["currency"]?.ToString();
                    res.Add(new PriceDeal(g.Name, ItadClient.Money(price, cur), reg > price ? ItadClient.Money(reg, best["regular"]?["currency"]?.ToString()) : "", cut, best["shop"]?["name"]?.ToString() ?? "", best["url"]?.ToString() ?? "", isLow, price));
                }
                catch { }
            }
        }
        return res;
    }

    /// <summary>Repli sans clé : CheapShark (boutiques PC), prix convertis en euros au taux du jour. Si le taux est indisponible, les prix restent en dollars et sont marqués comme tels.</summary>
    async Task<List<PriceDeal>> CheckWithCheapSharkAsync(List<Game> wish, int min)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0");
        double rate = await UsdEurAsync(http);
        string Money(string usd)
        {
            if (!double.TryParse(usd, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return "?";
            return rate > 0 ? EurText(v * rate) : v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " $";
        }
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
                found.Add(new PriceDeal(g.Name, Money(d["salePrice"]?.GetValue<string>()), Money(d["normalPrice"]?.GetValue<string>()), sav, sn ?? "", "https://www.cheapshark.com/redirect?dealID=" + (d["dealID"]?.GetValue<string>() ?? ""), false));
            }
            catch { }
            await Task.Delay(250);
        }
        return found;
    }
}
