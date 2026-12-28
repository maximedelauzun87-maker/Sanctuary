using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RAWGame;

/// <summary>Nombre maximum de joueurs quand IGDB n'en donne pas : Wikidata (propriété « nombre maximal de joueurs »), puis, pour les jeux d'émulateur, la base libretro (champ users). Renvoie 0 si inconnu ; les réponses sont gardées dans players_cache.json.</summary>
public static class PlayersLookup
{
    static readonly HttpClient http = Make();
    static HttpClient Make() { var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/1.0 (game library)"); return h; }

    static readonly object gate = new();
    static readonly HashSet<string> missed = new();
    static Dictionary<string, int> cache;
    static string CacheFile => Path.Combine(Paths.Data, "players_cache.json");

    static void LoadCache()
    {
        if (cache != null) return;
        cache = new Dictionary<string, int>();
        try { var j = JsonNode.Parse(File.ReadAllText(CacheFile))?.AsObject(); if (j != null) foreach (var kv in j) cache[kv.Key] = kv.Value?.GetValue<int>() ?? 0; } catch { }
    }

    static void SaveCache()
    {
        try { var o = new JsonObject(); foreach (var kv in cache) o[kv.Key] = kv.Value; File.WriteAllText(CacheFile, o.ToJsonString()); } catch { }
    }

    static string Clean(string s) => MainWindow.NormName(Regex.Replace(s ?? "", @"\s*[\(\[][^\)\]]*[\)\]]", ""));

    static readonly Dictionary<string, string> libretroFile = new()
    {
        ["ps1"] = "Sony - PlayStation", ["ps2"] = "Sony - PlayStation 2", ["psp"] = "Sony - PlayStation Portable",
        ["snes"] = "Nintendo - Super Nintendo Entertainment System", ["nes"] = "Nintendo - Nintendo Entertainment System",
        ["n64"] = "Nintendo - Nintendo 64", ["gc"] = "Nintendo - GameCube", ["wii"] = "Nintendo - Wii", ["wiiu"] = "Nintendo - Wii U",
        ["md"] = "Sega - Mega Drive - Genesis", ["sms"] = "Sega - Master System - Mark III", ["saturn"] = "Sega - Saturn", ["dc"] = "Sega - Dreamcast",
        ["neo"] = "SNK - Neo Geo", ["pce"] = "NEC - PC Engine - TurboGrafx 16",
    };

    static readonly Dictionary<string, Dictionary<string, int>> datCache = new();

    static async Task<Dictionary<string, int>> LoadDatAsync(string console)
    {
        if (!libretroFile.TryGetValue(console ?? "", out var fn)) return null;
        lock (datCache) if (datCache.TryGetValue(fn, out var c)) return c;
        string text = null;
        var local = Path.Combine(Paths.Data, "players", fn + ".dat");
        try { if (File.Exists(local)) text = File.ReadAllText(local); } catch { }
        if (text == null)
        {
            foreach (var folder in new[] { "max-users", "maxusers" })
            {
                try
                {
                    text = await http.GetStringAsync("https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/" + folder + "/" + Uri.EscapeDataString(fn) + ".dat");
                    Directory.CreateDirectory(Path.GetDirectoryName(local)); File.WriteAllText(local, text);
                    break;
                }
                catch { text = null; }
            }
        }
        var map = new Dictionary<string, int>();
        if (text != null)
        {
            foreach (var blk in Regex.Split(text, @"(?m)^\s*game\s*\(").Skip(1))
            {
                var nm = Regex.Match(blk, "name\\s+\"([^\"]+)\""); var us = Regex.Match(blk, @"users\s+(\d+)");
                if (!nm.Success || !us.Success) continue;
                int n = int.Parse(us.Groups[1].Value); string k = Clean(nm.Groups[1].Value);
                if (k.Length > 1 && n > 0 && (!map.TryGetValue(k, out var old) || n > old)) map[k] = n;
            }
        }
        lock (datCache) datCache[fn] = map;
        return map;
    }

    static async Task<int> WikidataAsync(string name)
    {
        try
        {
            var s = JsonNode.Parse(await http.GetStringAsync("https://www.wikidata.org/w/api.php?action=wbsearchentities&type=item&language=en&limit=6&format=json&search=" + Uri.EscapeDataString(name)));
            var ids = s?["search"]?.AsArray().Where(x => (x?["description"]?.GetValue<string>() ?? "").Contains("video game", StringComparison.OrdinalIgnoreCase)
                && Clean(x?["label"]?.GetValue<string>() ?? "") == Clean(name)).Select(x => x["id"]?.GetValue<string>()).Where(x => x != null).ToList();
            if (ids == null || ids.Count == 0) return 0;
            var e = JsonNode.Parse(await http.GetStringAsync("https://www.wikidata.org/w/api.php?action=wbgetentities&props=claims&format=json&ids=" + string.Join("|", ids)));
            foreach (var id in ids)
            {
                var cl = e?["entities"]?[id]?["claims"]?["P1873"]?.AsArray();
                if (cl == null) continue;
                foreach (var c in cl)
                {
                    var amt = c?["mainsnak"]?["datavalue"]?["value"]?["amount"]?.GetValue<string>();
                    if (amt != null && double.TryParse(amt.TrimStart('+'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d >= 1 && d <= 64) return (int)d;
                }
            }
        }
        catch { }
        return 0;
    }

    static int Num(string w)
    {
        w = w.ToLowerInvariant();
        string[] names = { "", "one", "two", "three", "four", "five", "six", "seven", "eight" };
        int i = Array.IndexOf(names, w); if (i > 0) return i;
        return int.TryParse(w, out var n) ? n : 0;
    }

    /// <summary>Recherche poussée : article Wikipédia du jeu (anglais), dont le texte dit souvent « up to four players », « two-player »…</summary>
    static async Task<int> WikipediaAsync(string name)
    {
        try
        {
            var s = JsonNode.Parse(await http.GetStringAsync("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=5&srsearch=" + Uri.EscapeDataString(name + " video game")));
            var titles = s?["query"]?["search"]?.AsArray().Select(x => x?["title"]?.GetValue<string>()).Where(t => t != null && Clean(t).StartsWith(Clean(name))).Take(2).ToList();
            if (titles == null || titles.Count == 0) return 0;
            foreach (var t in titles)
            {
                var e = JsonNode.Parse(await http.GetStringAsync("https://en.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&format=json&redirects=1&titles=" + Uri.EscapeDataString(t)));
                string text = null;
                foreach (var kv in e?["query"]?["pages"]?.AsObject() ?? new JsonObject()) text = kv.Value?["extract"]?.GetValue<string>();
                if (string.IsNullOrEmpty(text) || !text.Contains("video game", StringComparison.OrdinalIgnoreCase)) continue;
                if (text.Length > 30000) text = text.Substring(0, 30000);
                const string w = @"(one|two|three|four|five|six|seven|eight|[1-8])";
                int best = 0;
                foreach (Match m in Regex.Matches(text, @"\b(?:up to |as many as |maximum of |max of )" + w + @"\s+(?:local |simultaneous |human |online |offline )?players", RegexOptions.IgnoreCase)) best = Math.Max(best, Num(m.Groups[1].Value));
                foreach (Match m in Regex.Matches(text, @"\b" + w + @"\s*(?:to|-|–)\s*" + w + @"[\s-]+players?", RegexOptions.IgnoreCase)) best = Math.Max(best, Num(m.Groups[2].Value));
                foreach (Match m in Regex.Matches(text, @"\b" + w + @"[\s-]+player\b", RegexOptions.IgnoreCase)) { int k = Num(m.Groups[1].Value); if (k > 1) best = Math.Max(best, k); }
                foreach (Match m in Regex.Matches(text, @"\b" + w + @"\s+players\b", RegexOptions.IgnoreCase)) { int k = Num(m.Groups[1].Value); if (k > 1) best = Math.Max(best, k); }
                if (best > 1 && best <= 8) return best;
                if (best == 0 && Regex.IsMatch(text, @"single[- ]player", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"multi[- ]?player|co-?op|two-player|versus|split[- ]screen", RegexOptions.IgnoreCase)) return 1;
            }
        }
        catch { }
        return 0;
    }

    /// <summary>Nombre maximum de joueurs (0 = inconnu). console : clé d'émulateur ou null ; romPath : fichier du jeu émulé ou null.</summary>
    public static async Task<int> MaxAsync(string name, string console, string romPath)
    {
        try
        {
            string key = (console ?? "") + "|" + Clean(name);
            lock (gate) { LoadCache(); if (cache.TryGetValue(key, out var hit)) return hit; if (missed.Contains(key)) return 0; }
            int n = 0;
            if (console != null)
            {
                var dat = await LoadDatAsync(console);
                if (dat != null)
                {
                    if (dat.TryGetValue(Clean(name), out var a)) n = a;
                    else if (!string.IsNullOrEmpty(romPath) && dat.TryGetValue(Clean(Path.GetFileNameWithoutExtension(romPath)), out var b)) n = b;
                }
            }
            if (n == 0) n = await WikidataAsync(name);
            if (n == 0) n = await WikipediaAsync(name);
            lock (gate) { if (n > 0) { cache[key] = n; SaveCache(); } else missed.Add(key); }
            return n;
        }
        catch { return 0; }
    }
}
