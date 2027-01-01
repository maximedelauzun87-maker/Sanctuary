using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Lit le prix le plus bas affiché par DLCompare pour un jeu (page du jeu : « à partir de X € », sinon page de recherche).</summary>
public static class DlCompareClient
{
    public record Found(double Price, string Url, int Cut = 0, double Old = 0);

    static readonly HttpClient http = Make();

    static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr-FR,fr;q=0.9");
        return h;
    }

    public static async Task<Found> FindAsync(string title)
    {
        var t = Regex.Replace(title ?? "", @"\s*[\(\[].*?[\)\]]", "").Trim();
        var html = await http.GetStringAsync("https://www.dlcompare.fr/search?q=" + Uri.EscapeDataString(t));
        var n = MainWindow.NormName(t);
        Found best = null; int bestScore = -1;
        foreach (Match m in Regex.Matches(html, "<a[^>]+href=\"(/jeux/\\d+/acheter-[^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var href = m.Groups[1].Value;
            var text = System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", " "));
            var pm = Regex.Match(text, @"(\d+(?:[.,]\d{1,2})?)\s*€");
            if (!pm.Success) continue;
            if (!double.TryParse(pm.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var price) || price <= 0) continue;
            var slug = MainWindow.NormName(Regex.Replace(href, @"^/jeux/\d+/acheter-", "").Replace("-steam-key", "").Replace("-key", ""));
            int score = slug == n ? 100 : MainWindow.NormName(text).StartsWith(n) ? 50 : -1;
            if (score > bestScore)
            {
                // réduction éventuellement affichée sur la carte : « -45 % » et/ou ancien prix barré (le plus grand montant lu)
                int cut = 0; var cm = Regex.Match(text, @"-\s*(\d{1,2})\s*%"); if (cm.Success) int.TryParse(cm.Groups[1].Value, out cut);
                double old = 0;
                foreach (Match am in Regex.Matches(text, @"(\d+(?:[.,]\d{1,2})?)\s*€"))
                    if (double.TryParse(am.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var a2) && a2 > price && a2 > old) old = a2;
                bestScore = score; best = new Found(price, "https://www.dlcompare.fr" + href, cut, old);
            }
        }
        if (bestScore < 50) return null;          // pas de correspondance sûre : on n'affiche pas un autre jeu
        // page du jeu : chaque offre montre « ancien prix barré puis prix » (ex. 1.15€ 0.87€) ; on cherche l'offre au prix retenu pour en tirer la remise
        try
        {
            var page = await http.GetStringAsync(best.Url);
            // la liste des offres est chargée par script, mais la description de la page donne le prix le plus bas : « 62 offres à partir de 0.87€ »
            var lm = Regex.Match(page, @"à partir de\s*(\d+(?:[.,]\d{1,2})?)\s*€", RegexOptions.IgnoreCase);
            if (lm.Success && double.TryParse(lm.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var low) && low > 0 && low <= best.Price + 0.005)
                best = new Found(low, best.Url, 0, best.Old > low ? best.Old : 0);
            var txt = System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(page, "<(script|style)[^>]*>.*?</\\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase), "<[^>]+>", " "));
            foreach (Match pm2 in Regex.Matches(txt, @"(\d+(?:[.,]\d{1,2})?)\s*€\s+(\d+(?:[.,]\d{1,2})?)\s*€"))
            {
                if (!double.TryParse(pm2.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var o1) ||
                    !double.TryParse(pm2.Groups[2].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p1)) continue;
                if (Math.Abs(p1 - best.Price) < 0.006 && o1 > p1)
                    return new Found(best.Price, best.Url, (int)Math.Round((1 - p1 / o1) * 100), o1);
            }
        }
        catch { }
        return best;
    }
}
