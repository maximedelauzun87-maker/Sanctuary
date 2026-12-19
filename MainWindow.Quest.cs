using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Meta Quest 3 : les jeux de ton compte Meta (ou d'une liste collée) sont rangés dans la collection « Meta Quest 3 ».</summary>
public partial class MainWindow
{
    void QuestSay(string text) { try { if (FindName("QuestLabel") is TextBlock tb) tb.Text = text; } catch { } }

    void QuestOpenMeta_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.meta.com/my/orders/?order_type=digital_products&timeFilter=ALL_TIME");

    /// <summary>Ajoute les jeux à la bibliothèque (« Pas joué », sauf jeux retirés à la main) et à la collection « Meta Quest 3 » ; renvoie le nombre ajouté à la bibliothèque.</summary>
    int QuestAddToLibrary(List<Game> games)
    {
        var uniq = games.GroupBy(g => g.Id).Select(x => x.First()).ToList(); games.Clear(); games.AddRange(uniq);
        int added = 0;
        lock (lib.Lock)
        {
            var libByName = new Dictionary<string, Game>(); foreach (var lg in lib.Games.Values) libByName.TryAdd(NormName(lg.Name), lg);
            var excl = ExcludedSet();
            for (int i = 0; i < games.Count; i++)
            {
                var qg = games[i];
                if (lib.Games.ContainsKey(qg.Id.ToString())) continue;
                if (libByName.TryGetValue(NormName(qg.Name), out var same)) { games[i] = same; continue; }
                if (excl.Contains(NormName(qg.Name))) continue;
                var ng = qg.CloneForLibrary(); ng.Status = "owned"; ng.Added = Fr.Now + added; lib.Games[ng.Id.ToString()] = ng; libByName[NormName(ng.Name)] = ng; added++;
            }
        }
        if (added > 0) lib.Save();
        if (games.Count > 0)
        {
            var col = NewCollection("Meta Quest 3");
            if (col != null) { BulkAddToCollection(col, games); platKeyMap = null; BuildColList(); RefreshLibrary(); }
        }
        return added;
    }

    /// <summary>Titres de jeux d'un texte collé : une simple liste (un titre par ligne), ou la page « Mes achats » de Meta copiée en entier (le titre est la ligne juste avant « Acheté »).</summary>
    internal static List<string> QuestParseNames(string text)
    {
        var rawLines = (text ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim().TrimStart('-', '•', '*', ' ')).Where(x => x.Length >= 1).ToList();
        var statusWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Acheté", "Remboursé", "Annulé", "Bought", "Purchased", "Refunded" };
        List<string> picked;
        if (rawLines.Any(statusWords.Contains))
        {
            picked = new List<string>();
            for (int li = 1; li < rawLines.Count; li++) if (statusWords.Contains(rawLines[li]) && !statusWords.Contains(rawLines[li - 1]) && !rawLines[li].Equals("Remboursé", StringComparison.OrdinalIgnoreCase) && !rawLines[li].Equals("Annulé", StringComparison.OrdinalIgnoreCase) && !rawLines[li].Equals("Refunded", StringComparison.OrdinalIgnoreCase)) picked.Add(rawLines[li - 1]);
        }
        else picked = rawLines;
        return picked.Where(x => x.Length >= 2 && !x.Contains('€')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Cherche chaque titre chez IGDB (version Quest de préférence) puis l'ajoute à la bibliothèque et à « Meta Quest 3 ». Renvoie (jeux dans la collection, ajoutés à la bibliothèque).</summary>
    internal async Task<(int Total, int Added)> QuestAddNamesAsync(List<string> names, string origin)
    {
        var found = new Game[names.Count];
        if (igdb.HasIgdb)
        {
            var gate = new SemaphoreSlim(3);
            await Task.WhenAll(names.Select(async (title, i) =>
            {
                await gate.WaitAsync();
                try
                {
                    var (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "");
                    var n = NormName(title);
                    bool Quest(Game g) => (g.Platforms ?? new()).Any(p => p != null && (p.Contains("Quest", StringComparison.OrdinalIgnoreCase) || p.Contains("Oculus", StringComparison.OrdinalIgnoreCase)));
                    found[i] = res.FirstOrDefault(g => NormName(g.Name) == n && Quest(g)) ?? res.FirstOrDefault(g => NormName(g.Name) == n) ?? res.FirstOrDefault(g => { var gn = NormName(g.Name); return gn.Length >= 4 && n.Length >= 4 && (gn.Contains(n) || n.Contains(gn)) && Quest(g); });
                }
                catch { }
                finally { gate.Release(); }
            }));
        }
        var games = new List<Game>(); var miss = new List<string>();
        for (int i = 0; i < names.Count; i++)
        {
            if (found[i] != null) games.Add(found[i]);
            else { var id = LocalId(names[i] + "|quest"); games.Add(new Game { Id = id, Name = names[i], Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "Meta Quest 3" } }); miss.Add(names[i]); }          // inconnu d'IGDB : fiche locale sans jaquette
        }
        int added = QuestAddToLibrary(games);
        LogAdd($"Quest ({origin}) : {games.Count} jeux, {added} ajoutés à la bibliothèque" + (miss.Count > 0 ? " ; sans fiche IGDB : " + string.Join(", ", miss) : "") + " : " + string.Join(", ", games.Select(g => g.Name).Take(80)));
        return (games.Count, added);
    }

    /// <summary>Liste collée par l'utilisateur.</summary>
    async void QuestPaste_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (FindName("QuestPasteBox") is not TextBox tb) return;
            var names = QuestParseNames(tb.Text);
            if (names.Count == 0) { QuestSay("Colle d'abord ta liste (un jeu par ligne)."); return; }
            if (!igdb.HasIgdb) { QuestSay("✖ Les identifiants IGDB sont nécessaires pour trouver les jaquettes."); return; }
            QuestSay($"Recherche de {names.Count} jeux…");
            var (total, added) = await QuestAddNamesAsync(names, "liste collée");
            QuestSay($"✔ {total} jeux dans « Meta Quest 3 » ({added} nouveau(x) dans la bibliothèque).");
        }
        catch (Exception ex) { LogAdd("Quest (liste collée) : " + ex.Message); QuestSay("✖ " + ex.Message); }
    }

}
