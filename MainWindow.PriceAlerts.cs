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
        return 1;          // alerte dès qu'un jeu est en réduction (modifiable : un nombre de % dans price_alert_min.txt)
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
            bool v2 = (js?["v"]?.GetValue<int>() ?? 0) >= 3;          // anciennes données (dollars) ignorées : elles sont refaites en euros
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

    /// <summary>Bons plans pour le menu du Big Picture (nom, prix, prix normal, économie en %, boutique, lien, plus bas jamais vu).</summary>
    internal List<(string Name, string Sale, string Normal, int Savings, string Store, string Url, bool Low)> DealsForPad() => dealList.Select(d => (d.Name, d.Sale, d.Normal, d.Savings, d.Store, d.Url, d.Low)).ToList();

    internal void TopDeals_Click(object sender, RoutedEventArgs e)
    {
        ShowCachedDeals();
        if (dealsPopup == null)
            dealsPopup = new System.Windows.Controls.Primitives.Popup { StaysOpen = false, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        if (dealsPopup.IsOpen) { dealsPopup.IsOpen = false; return; }
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = "💸  Prix bas (liste de souhaits)", FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 8) });
        if (dealList.Count == 0)
            list.Children.Add(new TextBlock { Text = "Aucun jeu de ta liste n'a baissé de prix ni atteint ton prix pour l'instant. Sanctuary vérifie quand tu ouvres l'Accueil (au plus toutes les 12 h) et retient les prix : les baisses apparaissent à partir de la 2e vérification.", TextWrapping = TextWrapping.Wrap, Foreground = Res("MutedBrush"), FontSize = 12 });
        foreach (var d in dealList)
        {
            var url = d.Url;
            var row = new Border { Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 2) };
            var st = new StackPanel();
            st.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            st.Children.Add(new TextBlock { Text = (d.Low ? "🏆 " : "") + d.Sale + (d.Normal.Length > 0 ? "  (au lieu de " + d.Normal + ")" : "") + (d.Savings > 0 ? "  ·  −" + d.Savings + " %" : "") + (d.Low ? "  ·  plus bas jamais vu" : ""), FontSize = 12, Foreground = Res("MutedBrush") });
            if (!string.IsNullOrEmpty(d.Url))          // site au prix le plus bas : pastille avec sa lettre et son nom (couleur propre à chaque site), un clic ouvre l'offre
            {
                var siteName = d.Store.Length > 0 ? d.Store : "Voir l'offre";
                int hue = 0; foreach (var ch in siteName.ToLowerInvariant()) hue = (hue * 31 + ch) % 360;
                Color Hsv(double h, double sat, double val)
                {
                    double c = val * sat, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = val - c; double r = 0, g2 = 0, b2 = 0;
                    if (h < 60) { r = c; g2 = x; } else if (h < 120) { r = x; g2 = c; } else if (h < 180) { g2 = c; b2 = x; } else if (h < 240) { g2 = x; b2 = c; } else if (h < 300) { r = x; b2 = c; } else { r = c; b2 = x; }
                    return Color.FromRgb((byte)((r + m) * 255), (byte)((g2 + m) * 255), (byte)((b2 + m) * 255));
                }
                var siteCol = Hsv(hue, 0.65, 0.85);
                var pill = new StackPanel { Orientation = Orientation.Horizontal };
                pill.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(siteCol), Margin = new Thickness(0, 0, 6, 0),
                    Child = new TextBlock { Text = siteName.Substring(0, 1).ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                pill.Children.Add(new TextBlock { Text = siteName + "  ➜", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(siteCol), VerticalAlignment = VerticalAlignment.Center });
                st.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 3, 10, 3), CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromArgb(0x30, siteCol.R, siteCol.G, siteCol.B)), Child = pill, ToolTip = "Ouvrir l'offre la moins chère" });
            }
            row.Child = st;
            row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => { dealsPopup.IsOpen = false; if (!string.IsNullOrEmpty(url)) OpenInBrowser(url); };
            list.Children.Add(row);
        }
        list.Children.Add(new TextBlock { Text = false ? "" : "Prix en euros · DLCompare · un jeu est listé s'il est sous le prix que tu as fixé, s'il a baissé de 10 % ou plus depuis la dernière lecture, ou s'il atteint son prix le plus bas relevé (🏆).", TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 8, 0, 0) });
        var refresh = new TextBlock { Text = "↻ Vérifier maintenant", FontSize = 12, Cursor = Cursors.Hand, Foreground = Res("AccentBrush"), Margin = new Thickness(0, 6, 0, 0) };
        refresh.MouseLeftButtonUp += (_, _) => { dealsPopup.IsOpen = false; var chk = CheckPriceAlertsAsync(true); };
        list.Children.Add(refresh);
        dealsPopup.Child = new Border { Width = 380, Background = Res("PanelBrush"), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5 }, Child = new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        dealsPopup.PlacementTarget = sender as UIElement; dealsPopup.IsOpen = true;
    }

    static string EurText(double amount) => amount <= 0 ? "Gratuit" : amount.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " €";

    /// <summary>Vérifie les prix des jeux de la liste de souhaits, en euros : GG.deals (boutiques officielles et clés, plus bas historique), clé gratuite requise. Au plus toutes les 12 h, à l'ouverture de l'accueil.</summary>
    async Task CheckPriceAlertsAsync(bool force = false)
    {
        ShowCachedDeals();
        if (priceBusy) return;
        try
        {
            JsonNode old = null; try { if (File.Exists(PriceFile)) old = JsonNode.Parse(File.ReadAllText(PriceFile)); } catch { }
            bool v2 = (old?["v"]?.GetValue<int>() ?? 0) >= 5;
            if (!force && v2 && old?["last"] != null && DateTime.TryParse(old["last"].GetValue<string>(), out var last) && (DateTime.Now - last).TotalHours < 12) return;
            List<Game> wish; lock (lib.Lock) wish = lib.Games.Values.Where(g => g.Status == "toplay" && !g.Hidden).Take(80).ToList();
            if (wish.Count == 0) return;
            priceBusy = true;
            int min = PriceMinSavings();
            var found = new List<PriceDeal>();
            try { found = await MergeDlCompareAsync(wish, found); }
            catch (Exception ex) { LogAdd("Prix : DLCompare indisponible (" + ex.Message + ")"); }

            var oldIds = new HashSet<string>((old?["notified"]?.AsArray() ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
            var fresh = found.Where(f => !oldIds.Contains(f.Name + "|" + f.Sale)).ToList();
            var o = new JsonObject { ["v"] = 5, ["last"] = DateTime.Now.ToString("s") };
            var da = new JsonArray(); foreach (var f in found) da.Add(new JsonObject { ["name"] = f.Name, ["sale"] = f.Sale, ["normal"] = f.Normal, ["savings"] = f.Savings, ["store"] = f.Store, ["url"] = f.Url, ["low"] = f.Low });
            o["deals"] = da;
            var na = new JsonArray(); foreach (var id in oldIds.Where(x => x.Length > 0)) na.Add(id); foreach (var f in fresh) na.Add(f.Name + "|" + f.Sale);
            o["notified"] = na;
            File.WriteAllText(PriceFile, o.ToJsonString());
            ShowCachedDeals();
            LogAdd("Prix : " + wish.Count + " jeu(x) de la liste de souhaits vérifié(s) (DLCompare), " + found.Count + " prix bas, " + fresh.Count + " nouveau(x).");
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
            var mxg = MaxFor(g); if (!(cut >= min || isLow || (mxg > 0 && best.V <= mxg))) continue;          // en réduction, au plus bas historique, ou sous le prix voulu
            int idx = res.FindIndex(f => NormName(f.Name) == NormName(g.Name));
            if (idx >= 0 && (res[idx].Num <= 0 || best.V >= res[idx].Num - 0.005)) continue;          // l'offre déjà trouvée est aussi bonne : on la garde
            var deal = new PriceDeal(g.Name, GgDealsClient.Money(best.V, p.Currency), regular > best.V ? GgDealsClient.Money(regular, p.Currency) : "", cut, best.Key ? "boutique de clés (GG.deals)" : "boutique officielle (GG.deals)", p.Url, isLow, best.V);
            if (idx >= 0) res[idx] = deal; else res.Add(deal);
        }
        return res;
    }

    static string PriceHistFile => Path.Combine(Paths.Data, "price_hist.json");

    /// <summary>
    /// DLCompare : prix « dès » lu pour chaque jeu de la liste de souhaits. Un jeu est signalé dans trois cas :
    /// 1) il passe sous le prix fixé sur sa fiche ; 2) son prix baisse d'au moins 10 % depuis la dernière lecture (ou DLCompare affiche une remise) ;
    /// 3) il atteint le prix le plus bas relevé par Sanctuary (après 14 jours d'historique). L'historique est gardé dans price_hist.json.
    /// </summary>
    async Task<List<PriceDeal>> MergeDlCompareAsync(List<Game> wish, List<PriceDeal> found)
    {
        var res = found.ToList(); int n = 0;
        JsonObject hist = null;
        try { if (File.Exists(PriceHistFile)) hist = JsonNode.Parse(File.ReadAllText(PriceHistFile)) as JsonObject; } catch { }
        hist ??= new JsonObject();
        foreach (var g in wish)
        {
            try
            {
                var r = await DlCompareClient.FindAsync(g.Name);
                if (r == null || r.Price <= 0) continue;
                n++;
                var key = NormName(g.Name);
                var hk = g.Id.ToString();
                var h = hist[hk] as JsonObject;
                double last = h?["last"]?.GetValue<double>() ?? 0, minSeen = h?["min"]?.GetValue<double>() ?? 0;
                DateTime first = DateTime.TryParse(h?["first"]?.GetValue<string>(), out var fd) ? fd : DateTime.Now;
                int cut = r.Cut > 0 ? r.Cut : (r.Old > r.Price ? (int)Math.Round((1 - r.Price / r.Old) * 100) : 0);
                double normal = r.Old > r.Price ? r.Old : 0;
                bool low = false;
                if (last > 0 && r.Price < last - 0.095 && (last - r.Price) / last >= 0.10)     // 2) baisse depuis la dernière lecture
                {
                    int dropPct = (int)Math.Round((1 - r.Price / last) * 100);
                    if (dropPct > cut) { cut = dropPct; normal = last; }
                }
                if (minSeen > 0 && r.Price < minSeen - 0.005 && (DateTime.Now - first).TotalDays >= 14) low = true;   // 3) plus bas relevé
                // mise à jour de l'historique
                hist[hk] = new JsonObject { ["name"] = g.Name, ["first"] = first.ToString("s"), ["last"] = r.Price, ["min"] = minSeen > 0 ? Math.Min(minSeen, r.Price) : r.Price };
                double mxd = MaxFor(g);
                if (!(cut >= Math.Max(PriceMinSavings(), 1) || low || (mxd > 0 && r.Price <= mxd))) continue;   // 1) sous le prix voulu
                int idx = res.FindIndex(f => NormName(f.Name) == key);
                if (idx >= 0 && res[idx].Num > 0 && res[idx].Num <= r.Price + 0.005) continue;          // une offre au moins aussi bonne est déjà signalée
                var deal = new PriceDeal(g.Name, EurText(r.Price), normal > r.Price ? EurText(normal) : "", cut, "DLCompare", r.Url, low, r.Price);
                if (idx >= 0) res[idx] = deal; else res.Add(deal);
            }
            catch { }
            await Task.Delay(300);
        }
        try { File.WriteAllText(PriceHistFile, hist.ToJsonString()); } catch { }
        LogAdd("Prix : DLCompare, " + n + " prix lu(s) sur " + wish.Count + " jeu(x).");
        return res;
    }

    double MaxFor(Game g) => cfg.PriceMax != null && cfg.PriceMax.TryGetValue(g.Id.ToString(), out var v) ? v : 0;

    /// <summary>IsThereAnyDeal : meilleure offre en euros parmi toutes les boutiques ; retenue si elle est sous le prix maximum voulu, ou (sans prix maximum) au plus bas historique ou à la remise voulue.</summary>
    async Task<List<PriceDeal>> CheckWithItadAsync(List<Game> wish, int min)
    {
        var byId = new Dictionary<string, Game>();
        foreach (var g in wish)
        {
            try { var id = await ItadClient.IdAsync(cfg, g); if (!string.IsNullOrEmpty(id)) byId[id] = g; }
            catch (Exception ex) when (ex.Message.Contains("401") || ex.Message.Contains("403")) { throw; }
            catch { }
        }
        var res = new List<PriceDeal>(); var ids = byId.Keys.ToList();
        for (int i = 0; i < ids.Count; i += 40)
        {
            foreach (var e in await ItadClient.PricesManyAsync(cfg, ids.Skip(i).Take(40)))
            {
                var id = e["id"]?.ToString(); if (id == null || !byId.TryGetValue(id, out var g)) continue;
                var best = (e["deals"] as JsonArray ?? new JsonArray()).Where(d => d?["price"]?["amount"] != null).OrderBy(d => d["price"]["amount"].GetValue<double>()).FirstOrDefault();
                if (best == null) continue;
                double price = best["price"]["amount"].GetValue<double>(); string cur = best["price"]["currency"]?.ToString();
                double reg = best["regular"]?["amount"]?.GetValue<double>() ?? 0;
                double low = e["historyLow"]?["all"]?["amount"]?.GetValue<double>() ?? 0;
                int cut = best["cut"]?.GetValue<int>() ?? 0;
                bool isLow = low > 0 && price <= low + 0.005;
                double mx = MaxFor(g);
                if (!(cut >= min || isLow || (mx > 0 && price <= mx))) continue;          // en réduction, au plus bas historique, ou sous le prix voulu
                res.Add(new PriceDeal(g.Name, ItadClient.Money(price, cur), reg > price ? ItadClient.Money(reg, best["regular"]?["currency"]?.ToString()) : "", cut, best["shop"]?["name"]?.ToString() ?? "", best["url"]?.ToString() ?? "", isLow, price));
            }
        }
        return res;
    }
}
