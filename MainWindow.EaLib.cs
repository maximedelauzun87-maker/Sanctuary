using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Microsoft.Win32;

namespace RAWGame;

/// <summary>Connexion EA (jeton lu dans les requêtes de ea.com vers l'API EA, comme l'extension Playnite) et lecture de tous les jeux possédés : Sanctuary les ajoute à la collection « EA App ».</summary>
public partial class MainWindow
{
    sealed record EaOwned(string Title, string OfferId, string Slug, string Source);

    const string EaGql = "https://service-aggregation-layer.juno.ea.com/graphql";
    const string EaOwnedHash = "779f1cd1355699752e20c0b3877847f4e3010ef5de131c248e98f8eff84f0718";

    /// <summary>Ouvre ea.com dans une fenêtre (visible pour se connecter, ou cachée pour renouveler la session) et renvoie la liste des jeux possédés, ou null.</summary>
    async Task<List<EaOwned>> EaConnectAsync(bool interactive)
    {
        var tcs = new TaskCompletionSource<List<EaOwned>>();
        Window win = null; string lastErr = null; int dealsNav = 0;
        var tried = new HashSet<string>();
        try
        {
            win = new Window { Title = "Connexion à EA", Width = 540, Height = 780, Owner = interactive ? this : null, WindowStartupLocation = interactive ? WindowStartupLocation.CenterOwner : WindowStartupLocation.Manual,
                ShowInTaskbar = interactive, ShowActivated = interactive, WindowStyle = interactive ? WindowStyle.SingleBorderWindow : WindowStyle.None, Left = interactive ? 0 : -10000, Top = interactive ? 0 : -10000, Opacity = interactive ? 1 : 0 };
            var info = new System.Windows.Controls.TextBlock { Text = "Connecte-toi à EA si on te le demande. Cette fenêtre se fermera toute seule une fois ta bibliothèque récupérée.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8), Foreground = System.Windows.Media.Brushes.White };
            var wv = new Microsoft.Web.WebView2.Wpf.WebView2();
            var grid = new System.Windows.Controls.Grid { Background = System.Windows.Media.Brushes.Black };
            grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            System.Windows.Controls.Grid.SetRow(wv, 1); grid.Children.Add(info); grid.Children.Add(wv);
            win.Content = grid;
            win.Closed += (_, _) => tcs.TrySetResult(null);
            win.Show();
            var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.Data, "ea_web"));
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.AddWebResourceRequestedFilter(EaGql + "*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
            wv.CoreWebView2.WebResourceRequested += (_, e) =>
            {
                try
                {
                    if (!e.Request.Headers.Contains("Authorization")) return;
                    var v = e.Request.Headers.GetHeader("Authorization");
                    if (v == null || !v.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return;
                    var tok = v.Substring(7).Trim();
                    if (!tried.Add(tok)) return;
                    info.Text = "Jeton trouvé, chargement de ta bibliothèque…";
                    _ = Task.Run(async () =>
                    {
                        try { var l = await EaOwnedAsync(tok); if (l.Count > 0) { await EaResolveInstalledAsync(l, tok); tcs.TrySetResult(l); } else lastErr = "liste vide (jeton anonyme ?)"; }
                        catch (Exception ex) { lastErr = ex.Message; }
                    });
                }
                catch { }
            };
            wv.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                try
                {
                    var src = (wv.CoreWebView2.Source ?? "").TrimEnd('/');
                    if (System.Text.RegularExpressions.Regex.IsMatch(src, @"^https://www\.ea\.com(/[a-z]{2}-[a-z]{2})?$") && dealsNav < 3) { dealsNav++; wv.CoreWebView2.Navigate("https://www.ea.com/sales/deals"); }          // la page des offres déclenche les appels API avec le jeton
                }
                catch { }
            };
            wv.CoreWebView2.Navigate("https://www.ea.com/login");
            var done = await Task.WhenAny(tcs.Task, Task.Delay(interactive ? 300000 : 40000));
            if (done != tcs.Task && lastErr != null) LogAdd("EA : " + lastErr);
            return done == tcs.Task ? tcs.Task.Result : null;
        }
        catch (Exception ex) { LogAdd("EA connexion : " + ex.Message); return null; }
        finally { try { win?.Close(); } catch { } }
    }

    /// <summary>Tous les jeux PC possédés (EA app, Steam, Epic liés à EA, EA Play), page par page.</summary>
    static async Task<List<EaOwned>> EaOwnedAsync(string token)
    {
        var result = new List<EaOwned>(); var seen = new HashSet<string>();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        string next = "0";
        for (int page = 0; page < 50; page++)
        {
            var vars = new JsonObject
            {
                ["isMac"] = false, ["addFieldsToPreloadGames"] = true, ["locale"] = "en", ["limit"] = 500, ["next"] = next,
                ["type"] = new JsonArray("DIGITAL_FULL_GAME", "PACKAGED_FULL_GAME"), ["entitlementEnabled"] = true,
                ["storefronts"] = new JsonArray("EA", "STEAM", "EPIC"),
                ["ownershipMethods"] = new JsonArray("UNKNOWN", "ASSOCIATION", "PURCHASE", "REDEMPTION", "GIFT_RECEIPT", "ENTITLEMENT_GRANT", "DIRECT_ENTITLEMENT", "PRE_ORDER_PURCHASE", "VAULT", "XGP_VAULT", "STEAM", "STEAM_VAULT", "STEAM_SUBSCRIPTION", "EPIC", "EPIC_VAULT", "EPIC_SUBSCRIPTION"),
                ["platforms"] = new JsonArray("PC"),
            };
            var ext = "{\"persistedQuery\":{\"version\":1,\"sha256Hash\":\"" + EaOwnedHash + "\"}}";
            var url = EaGql + "?operationName=getPreloadedOwnedGames&variables=" + Uri.EscapeDataString(vars.ToJsonString()) + "&extensions=" + Uri.EscapeDataString(ext);
            var json = await EaSendAsync(http, HttpMethod.Get, url, token, null);
            var root = JsonNode.Parse(json);
            var owned = FindNode(root, "ownedGameProducts") as JsonObject;
            if (owned == null) { if (FindNode(root, "errors") != null) throw new Exception("erreur API EA : " + json[..Math.Min(300, json.Length)]); break; }
            if (FindNode(owned, "items") is JsonArray items)
                foreach (var it in items)
                {
                    var prod = FindNode(it, "product") as JsonObject;
                    var title = (prod != null ? FindStr(prod, "name") : null) ?? FindStr(it, "name") ?? FindStr(it, "title");
                    var offer = FindStr(it, "originOfferId"); var slug = (prod != null ? FindStr(prod, "gameSlug") : null) ?? FindStr(it, "gameSlug");
                    if (string.IsNullOrEmpty(title)) continue;
                    title = title.Replace("\u2122", "").Replace("\u00AE", "").Trim();
                    if (!seen.Add((offer ?? slug ?? title).ToLowerInvariant())) continue;
                    result.Add(new EaOwned(title, offer, slug, null));
                }
            next = owned["next"]?.ToString();
            if (string.IsNullOrEmpty(next)) break;
        }
        return result.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Jeux installés d'après EA (installCheckOverride + registre) : ils sont journalisés ; le lancement vient du scan local.</summary>
    static async Task EaResolveInstalledAsync(List<EaOwned> games, string token)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            var ids = games.Where(g => !string.IsNullOrEmpty(g.OfferId)).Select(g => g.OfferId).Distinct().ToList();
            const string q = "query getLegacyCatalogDefs($offerIds: [String!]!, $locale: Locale) { legacyOffers(offerIds: $offerIds, locale: $locale) { offerId: id installCheckOverride displayName } }";
            for (int i = 0; i < ids.Count; i += 50)
            {
                var body = new JsonObject { ["query"] = q, ["operationName"] = "getLegacyCatalogDefs", ["variables"] = new JsonObject { ["offerIds"] = new JsonArray(ids.Skip(i).Take(50).Select(x => (JsonNode)x).ToArray()), ["locale"] = "DEFAULT" } };
                await EaSendAsync(http, HttpMethod.Post, EaGql, token, body.ToJsonString());
            }
        }
        catch { }
    }

    static async Task<string> EaSendAsync(HttpClient http, HttpMethod m, string url, string token, string body)
    {
        var req = new HttpRequestMessage(m, url);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var r = await http.SendAsync(req);
        var txt = await r.Content.ReadAsStringAsync();
        if (r.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) throw new Exception($"jeton refusé ou expiré (HTTP {(int)r.StatusCode})");
        return txt;
    }

    static JsonNode FindNode(JsonNode o, string key)
    {
        if (o is JsonObject d)
        {
            if (d.TryGetPropertyValue(key, out var v) && v != null) return v;
            foreach (var kv in d) { var r = FindNode(kv.Value, key); if (r != null) return r; }
        }
        else if (o is JsonArray a) foreach (var x in a) { var r = FindNode(x, key); if (r != null) return r; }
        return null;
    }

    static string FindStr(JsonNode o, string key) { var v = FindNode(o, key); return v is JsonValue jv && jv.TryGetValue<string>(out var s) && !string.IsNullOrEmpty(s) ? s : null; }
}
