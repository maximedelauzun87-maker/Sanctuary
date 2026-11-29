using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Temps de jeu Epic : service « playtime » d'Epic Games, lu avec la connexion de Legendary (le même compte que la bibliothèque Epic de Sanctuary).</summary>
public partial class MainWindow
{
    static string EpicPlayFile => Path.Combine(Paths.Data, "epic_playtime.json");
    Dictionary<string, double> epicPlay; DateTime epicPlayAt = DateTime.MinValue; bool epicPlayBusy;

    double EpicMinutes(Game g)
    {
        try
        {
            if (string.IsNullOrEmpty(g.EpicLaunchUri)) return 0;
            var m = Regex.Match(Uri.UnescapeDataString(g.EpicLaunchUri), @"apps/([^?&/]+)");
            if (!m.Success) return 0;
            if (epicPlay == null) epicPlay = Json.Read<Dictionary<string, double>>(EpicPlayFile) ?? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (!epicPlayBusy && DateTime.Now - epicPlayAt > TimeSpan.FromMinutes(10)) { epicPlayAt = DateTime.Now; _ = RefreshEpicPlayAsync(); }
            return epicPlay.TryGetValue(m.Groups[1].Value, out var mins) ? mins : 0;
        }
        catch { return 0; }
    }

    async Task RefreshEpicPlayAsync()
    {
        if (epicPlayBusy || FindLegendary() == null) return;
        epicPlayBusy = true;
        try
        {
            await RunLegendary("status --json", 60000);          // renouvelle la connexion si besoin
            var dirs = new List<string>();
            var env = Environment.GetEnvironmentVariable("LEGENDARY_CONFIG_PATH"); if (!string.IsNullOrEmpty(env)) dirs.Add(env);
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "legendary"));
            var file = dirs.Select(d => Path.Combine(d, "user.json")).FirstOrDefault(File.Exists);
            if (file == null) return;
            var u = JsonNode.Parse(File.ReadAllText(file));
            string tok = u?["access_token"]?.ToString(), acc = u?["account_id"]?.ToString();
            if (string.IsNullOrEmpty(tok) || string.IsNullOrEmpty(acc)) return;
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(25);
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://library-service.live.use1a.on.epicgames.com/library/api/public/playtime/account/" + acc + "/all");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + tok);
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) { LogAdd("Epic (temps de jeu) : réponse " + (int)resp.StatusCode); return; }
            var arr = JsonNode.Parse(await resp.Content.ReadAsStringAsync()) as JsonArray;
            if (arr == null) return;
            var d2 = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in arr)
            {
                var id = it?["artifactId"]?.ToString(); double secs = 0; double.TryParse(it?["totalTime"]?.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out secs);
                if (!string.IsNullOrEmpty(id) && secs > 0) d2[id] = Math.Round(secs / 60.0);
            }
            epicPlay = d2; Json.Write(EpicPlayFile, d2);
            LogAdd("Epic : temps de jeu de " + d2.Count + " jeux récupéré.");
            _ = Dispatcher.BeginInvoke(new Action(() => { try { RefreshLibrary(); } catch { } }));
        }
        catch (Exception ex) { LogAdd("Epic (temps de jeu) : " + ex.Message); }
        finally { epicPlayBusy = false; }
    }
}
