using System.IO;
using System.Windows;
using System.Text.Json.Nodes;

namespace RAWGame;

/// <summary>Catalogue Xbox Game Pass (PC) : la liste officielle des jeux est lue chez Microsoft, reliée à IGDB et rangée dans la collection « Xbox Game Pass ».</summary>
public partial class MainWindow
{
    const string GamePassPcList = "fdd9e2a7-0fee-49f6-ad69-4354098401ff";      // « PC Game Pass » (liste publique du catalogue Microsoft)

    /// <summary>Jeux Xbox de console de ta bibliothèque qui figurent au catalogue Game Pass : ajoutés aussi à la collection « Xbox Game Pass » (ils restent dans Xbox One / Series).</summary>
    void TagGamePassConsole()
    {
        var gp = colStore.Collections.FirstOrDefault(k => k.Name.Trim().Equals("Xbox Game Pass", StringComparison.OrdinalIgnoreCase));
        if (gp == null || gp.Games.Count == 0) return;
        var inGp = new HashSet<string>(gp.Games.Select(x => NormName(x.Name)));
        List<Game> hit;
        lock (lib.Lock)
            hit = lib.Games.Values.Where(g => (g.Platforms ?? new()).Any(p => PlatformIcons.KeyOf(p ?? "") == "xbox") && inGp.Contains(NormName(g.Name)) && !gp.Games.Any(x => x.Id == g.Id)).ToList();
        if (hit.Count == 0) return;
        BulkAddToCollection(gp, hit); BuildColList();
        LogAdd("Xbox Game Pass : " + hit.Count + " jeu(x) Xbox de ta bibliothèque aussi rangé(s) dans la collection : " + string.Join(", ", hit.Select(g => g.Name).Take(15)));
    }

    /// <summary>Titres du catalogue Game Pass PC ; vide si Microsoft ne répond pas.</summary>
    static async Task<List<(string Title, string Pub)>> GamePassEntriesAsync()
    {
        using var http = EmuHttp();
        http.Timeout = TimeSpan.FromSeconds(40);
        var json = JsonNode.Parse(await http.GetStringAsync($"https://catalog.gamepass.com/sigls/v2?id={GamePassPcList}&language=fr-FR&market=FR"));
        var ids = new List<string>();
        foreach (var it in json?.AsArray() ?? new JsonArray())
        {
            var id = it?["id"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(id)) ids.Add(id);
        }
        var titles = new List<(string Title, string Pub)>();
        for (int i = 0; i < ids.Count; i += 20)
        {
            try
            {
                var url = "https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=" + string.Join(",", ids.Skip(i).Take(20)) + "&market=FR&languages=fr-FR,en-US&MS-CV=DGU1mcuYo0WMMp+F.1";
                var doc = JsonNode.Parse(await http.GetStringAsync(url));
                foreach (var p in doc?["Products"]?.AsArray() ?? new JsonArray())
                {
                    var lp = p?["LocalizedProperties"]?[0];
                    var t = lp?["ProductTitle"]?.GetValue<string>();
                    var pub = lp?["PublisherName"]?.GetValue<string>() ?? "";
                    if (!string.IsNullOrWhiteSpace(t)) titles.Add((CleanGamePassTitle(t), pub));
                }
            }
            catch { }
        }
        return titles.Where(t => t.Title.Length > 1).GroupBy(t => t.Title, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    static async Task<List<string>> GamePassTitlesAsync() => (await GamePassEntriesAsync()).Select(x => x.Title).ToList();

    static string CleanGamePassTitle(string t)
    {
        t = t.Replace("™", "").Replace("®", "").Replace("©", "");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s*[\(\[](?:Windows|PC|Game Preview|Aperçu|Preview|Xbox One|Xbox Series[^\)\]]*)[\)\]]", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s*[-–]\s*(?:Game Preview|Windows|PC Edition)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>Abonnement d'une collection (Xbox Game Pass, EA Play, Ubisoft+) : boutique pour le style du bouton, nom, page pour s'abonner.</summary>
    internal static (string Store, string Label, string Url)? SubscriptionInfo(string collection)
    {
        var n = (collection ?? "").ToLowerInvariant();
        if (n.Contains("game pass")) return ("Xbox", "Xbox Game Pass", "https://www.xbox.com/fr-FR/xbox-game-pass/pc-game-pass");
        if (n.Contains("ea play")) return ("EA", "EA Play", "https://www.ea.com/fr-fr/ea-play");
        if (n.Contains("ubisoft+") || n.Contains("ubisoft plus")) return ("Ubisoft", "Ubisoft+", "https://www.ubisoft.com/fr-fr/ubisoft-plus");
        return null;
    }



    /// <summary>Collection « EA Play » : jeux PC édités par Electronic Arts / EA (IGDB). Approximation : EA ne publie pas la liste du catalogue.</summary>
    static readonly string[] EaPlayTitles = {
        "Battlefield 2042","Battlefield V","Battlefield 1","Battlefield 4","Battlefield 3","Battlefield Hardline","Battlefield Bad Company 2","Battlefield 6",
        "EA Sports FC 25","EA Sports FC 24","EA Sports FC 26","FIFA 23","FIFA 22","Madden NFL 25","Madden NFL 24","NHL 24","NHL 25","EA Sports WRC","F1 24","F1 23","EA Sports College Football 25",
        "Need for Speed Unbound","Need for Speed Heat","Need for Speed Payback","Need for Speed Most Wanted","Need for Speed Hot Pursuit Remastered","Need for Speed Rivals",
        "Star Wars Jedi: Survivor","Star Wars Jedi: Fallen Order","Star Wars Squadrons","Star Wars Battlefront II","Star Wars Battlefront",
        "Dead Space","Dead Space 2","Dead Space 3","Mass Effect Legendary Edition","Mass Effect Andromeda","Dragon Age: Inquisition","Dragon Age: The Veilguard",
        "It Takes Two","A Way Out","Unravel","Unravel Two","Titanfall 2","Apex Legends","Mirror's Edge Catalyst","Mirror's Edge",
        "The Sims 4","The Sims 3","Plants vs. Zombies: Garden Warfare 2","Plants vs. Zombies: Battle for Neighborville","Burnout Paradise Remastered",
        "Immortals of Aveum","Lost in Random","Crysis Remastered","Command & Conquer Remastered Collection","Medal of Honor: Above and Beyond","Skate","Sea of Solitude","Knockout City","Fe","Jedi Fallen Order","Anthem"
    };


    /// <summary>Les abonnements (Game Pass, EA Play, Ubisoft+) ne sont plus gérés : leurs collections sont retirées une seule fois, la bibliothèque et les jeux installés ne changent pas.</summary>
    void PurgeSubscriptionCollections()
    {
        try
        {
            var marker = System.IO.Path.Combine(Paths.Data, "abonnements_retires.ok");
            if (System.IO.File.Exists(marker)) return;
            int n = colStore.Collections.RemoveAll(c => FamilyOf(c.Name) == "Abonnement");
            if (n > 0) { colStore.Save(); LogAdd("Abonnements : " + n + " collection(s) retirée(s)."); Dispatcher.BeginInvoke(new Action(() => { try { BuildColList(); } catch { } })); }
            System.IO.File.WriteAllText(marker, "ok");
        }
        catch (Exception ex) { LogAdd("Abonnements : " + ex.Message); }
    }

}
