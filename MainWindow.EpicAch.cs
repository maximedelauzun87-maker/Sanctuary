using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Succès Epic lus directement par Legendary (« legendary achievements ») : état débloqué / verrouillé, XP, rareté, date.</summary>
public partial class MainWindow
{
    async Task<List<AchItem>> EpicAchievementsAsync(AchGame ag)
    {
        try
        {
            if (FindLegendary() == null) return null;
            var g = await ResolveAchAsync(ag);
            if (g == null || string.IsNullOrEmpty(g.EpicLaunchUri)) return null;
            var m = Regex.Match(Uri.UnescapeDataString(g.EpicLaunchUri), @"apps/([^?&/]+)");
            if (!m.Success) return null;
            var (code, output) = await RunLegendary("achievements " + m.Groups[1].Value + " --json", 120000);
            int i = output?.IndexOf('{') ?? -1;
            if (code != 0 || i < 0) { LogAdd("Succès Epic (Legendary) : pas de liste (code " + code + ") — legendary.exe trop ancien ou pas connecté ?"); return null; }
            if (JsonNode.Parse(output.Substring(i)) is not JsonObject o) return null;
            var res = new List<AchItem>();
            foreach (var key in new[] { "completed", "in_progress", "uninitiated", "hidden" })
                foreach (var a in o[key] as JsonArray ?? new JsonArray())
                {
                    double rar = 0; var r = a?["rarity"];
                    if (r is JsonObject ro) double.TryParse(ro["percent"]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out rar);
                    else if (r != null) double.TryParse(r.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out rar);
                    double date = 0;
                    if (DateTimeOffset.TryParse(a?["unlock_date"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)) date = dt.ToUnixTimeSeconds();
                    int xp = 0; int.TryParse(a?["xp"]?.ToString(), out xp);
                    bool un = a?["unlocked"]?.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) == true;
                    res.Add(new AchItem { Title = a?["display_name"]?.ToString() ?? "", Desc = a?["description"]?.ToString() ?? "", Earned = un, Icon = a?["icon_link"]?.ToString(), Points = xp, Rarity = rar > 0 ? rar : null, Date = date });
                }
            LogAdd("Succès Epic (Legendary) : " + res.Count + " succès lus pour « " + g.Name + " ».");
            return res;
        }
        catch (Exception ex) { LogAdd("Succès Epic (Legendary) : " + ex.Message); return null; }
    }
}
