using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IndieGalaLibrary;

/// <summary>
/// Extrait les jeux depuis les réponses JSON que la page IndieGala charge en arrière-plan
/// (c'est la source la plus complète : pas de dépendance au HTML affiché).
/// </summary>
internal static class JsonGames
{
    static readonly string[] NameKeys =
    {
        "prod_name", "game_name", "product_name", "prod_title", "gamename", "game_title", "title", "name"
    };

    static readonly Regex Signal = new(
        @"steam|appid|app_id|prod|slug|image|img|cover|key|bundle|dev|publisher|sub_id|game",
        RegexOptions.IgnoreCase);

    static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "library", "my library", "bundles", "store", "download", "redeem", "steam",
        "key", "show key", "copy", "gift", "details", "more", "home", "login", "logout"
    };

    /// <summary>Parcourt le JSON ; <paramref name="keys"/> reçoit uniquement les NOMS de champs (diagnostic).</summary>
    public static void Walk(JsonElement el, Dictionary<string, IndieGalaGame> into, HashSet<string> keys, int depth = 0)
    {
        if (depth > 14) return;

        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var props = el.EnumerateObject().ToList();
                foreach (var p in props) keys.Add(p.Name);

                string? name = null;
                foreach (var nk in NameKeys)
                {
                    var hit = props.FirstOrDefault(p =>
                        p.Value.ValueKind == JsonValueKind.String &&
                        string.Equals(p.Name, nk, StringComparison.OrdinalIgnoreCase));
                    if (hit.Value.ValueKind == JsonValueKind.String) { name = hit.Value.GetString(); break; }
                }

                if (name != null)
                {
                    name = Regex.Replace(name, @"\s+", " ").Trim();
                    bool otherSignal = props.Any(p => !NameKeys.Contains(p.Name.ToLowerInvariant()) && Signal.IsMatch(p.Name));
                    if (otherSignal && name.Length is >= 2 and <= 120 && !name.Contains('<') && !Noise.Contains(name))
                    {
                        string url = "";
                        var u = props.FirstOrDefault(p => p.Value.ValueKind == JsonValueKind.String &&
                            Regex.IsMatch(p.Name, @"url|link|href", RegexOptions.IgnoreCase));
                        if (u.Value.ValueKind == JsonValueKind.String) url = u.Value.GetString() ?? "";
                        into.TryAdd(name.ToLowerInvariant(), new IndieGalaGame(name, url));
                    }
                }

                foreach (var p in props) Walk(p.Value, into, keys, depth + 1);
                break;
            }
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray()) Walk(item, into, keys, depth + 1);
                break;
            case JsonValueKind.String:
            {
                // Beaucoup d'AJAX renvoient du HTML dans une chaîne JSON : on l'analyse aussi.
                string s = el.GetString() ?? "";
                if (s.Length > 50 && s.Contains('<') && s.Contains('>'))
                    foreach (var kv in LibraryScanner.ParseGames(s)) into.TryAdd(kv.Key, kv.Value);
                break;
            }
        }
    }
}
