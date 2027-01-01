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

    /// <summary>Raison du dernier échec (affichée dans la fiche du jeu et le Journal).</summary>
    public static string Note = "";

    static bool Num(string t, out double v) => double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    public static async Task<Found> FindAsync(string title)
    {
        Note = "";
        var t = Regex.Replace(title ?? "", @"\s*[\(\[].*?[\)\]]", "").Trim();
        var html = await http.GetStringAsync("https://www.dlcompare.fr/search?q=" + Uri.EscapeDataString(t));
        var n = MainWindow.NormName(t);
        // un même jeu peut apparaître dans plusieurs liens (image, titre, prix) : on regroupe par adresse
        var cands = new Dictionary<string, (int Score, double Price, int Cut, double Old)>();
        int links = 0;
        foreach (Match m in Regex.Matches(html, "<a[^>]+href=\"((?:https://www\\.dlcompare\\.fr)?/jeux/\\d+/acheter-[^\"#?]+)[^\"]*\"[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            links++;
            var href = m.Groups[1].Value.Replace("https://www.dlcompare.fr", "");
            var text = System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", " "));
            var slug = MainWindow.NormName(Regex.Replace(href, @"^/jeux/\d+/acheter-", "").Replace("-steam-key", "").Replace("-key", ""));
            int score = slug == n ? 100 : (slug.StartsWith(n) || MainWindow.NormName(text).StartsWith(n)) ? 50 : -1;
            if (score < 0) continue;
            double price = 0, old = 0; int cut = 0;
            // le prix est souvent dans une autre balise de la même ligne (colonne de droite) : on lit la suite jusqu'au jeu suivant
            if (!Regex.IsMatch(text, @"\d\s*€"))
            {
                var after = html.Substring(m.Index + m.Length, Math.Min(900, html.Length - m.Index - m.Length));
                var nx = after.IndexOf("/jeux/", StringComparison.Ordinal); if (nx > 0) after = after.Substring(0, nx);
                text += " " + System.Net.WebUtility.HtmlDecode(Regex.Replace(after, "<[^>]+>", " "));
            }
            var pm = Regex.Match(text, @"(\d+(?:[.,]\d{1,2})?)\s*€");
            if (pm.Success && Num(pm.Groups[1].Value, out var pv) && pv > 0)
            {
                price = pv;
                var cm = Regex.Match(text, @"-\s*(\d{1,2})\s*%"); if (cm.Success) int.TryParse(cm.Groups[1].Value, out cut);
                foreach (Match am in Regex.Matches(text, @"(\d+(?:[.,]\d{1,2})?)\s*€"))
                    if (Num(am.Groups[1].Value, out var a2) && a2 > price && a2 > old) old = a2;
            }
            if (!cands.TryGetValue(href, out var cur) || score > cur.Score || (score == cur.Score && cur.Price <= 0 && price > 0)) cands[href] = (score, price, cut, old);
        }
        if (cands.Count == 0) { Note = links == 0 ? "aucun résultat lisible sur la page de recherche" : "aucun résultat ne correspond au titre « " + t + " »"; return null; }
        var top = cands.OrderByDescending(c => c.Value.Score).ThenBy(c => c.Value.Price <= 0 ? 1 : 0).First();
        var best = new Found(top.Value.Price, "https://www.dlcompare.fr" + top.Key, top.Value.Cut, top.Value.Old);
        // page du jeu : la liste des offres est chargée par script, mais sa description donne le prix le plus bas (« 62 offres à partir de 0.87€ »)
        try
        {
            var page = await http.GetStringAsync(best.Url);
            var lm = Regex.Match(page, @"à partir de\s*(\d+(?:[.,]\d{1,2})?)\s*€", RegexOptions.IgnoreCase);
            if (lm.Success && Num(lm.Groups[1].Value, out var low) && low > 0 && (best.Price <= 0 || low <= best.Price + 0.005))
                best = new Found(low, best.Url, 0, best.Old > low ? best.Old : 0);
            var txt = System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(page, "<(script|style)[^>]*>.*?</\\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase), "<[^>]+>", " "));
            foreach (Match pm2 in Regex.Matches(txt, @"(\d+(?:[.,]\d{1,2})?)\s*€\s+(\d+(?:[.,]\d{1,2})?)\s*€"))
            {
                if (!Num(pm2.Groups[1].Value, out var o1) || !Num(pm2.Groups[2].Value, out var p1)) continue;
                if (best.Price > 0 && Math.Abs(p1 - best.Price) < 0.006 && o1 > p1)
                    return new Found(best.Price, best.Url, (int)Math.Round((1 - p1 / o1) * 100), o1);
            }
        }
        catch (Exception ex) { Note = "page du jeu illisible (" + ex.Message + ")"; }
        if (best.Price <= 0) { if (Note.Length == 0) Note = "jeu trouvé mais prix introuvable sur sa page"; return null; }
        return best;
    }
}
