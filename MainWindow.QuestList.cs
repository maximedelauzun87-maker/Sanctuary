using System.IO;

namespace RAWGame;

public partial class MainWindow
{
    bool questSyncStarted;

    /// <summary>Retire les faux jeux « 🥽 Meta Store ↗ » / « Game Page → » (boutons de la page lus à tort comme des titres par une version précédente).</summary>
    void CleanMetaJunk()
    {
        bool Junk(string n) => !string.IsNullOrEmpty(n) && (!n.Any(char.IsLetterOrDigit) || n.Contains("Meta Store") || n.Contains("Game Page") || n.Contains('↗') || n.Contains('→'));
        bool lc = false, cc = false;
        lock (lib.Lock)
        {
            foreach (var k in lib.Games.Where(kv => Junk(kv.Value.Name)).Select(kv => kv.Key).ToList()) { lib.Games.Remove(k); lc = true; }
            foreach (var c in colStore.Collections) if (c.Games.RemoveAll(x => Junk(x.Name)) > 0) cc = true;
        }
        if (achStore.Meta != null && achStore.Meta.RemoveAll(x => Junk(x.Name)) > 0) { achStore.Combine(); achStore.Save(); }
        if (lc) lib.Save();
        if (cc) { colStore.Updated = Fr.Now; colStore.Save(); platKeyMap = null; }
    }
    const string QuestColName = "Meta Quest 3";

    /// <summary>Jeux du casque : un titre par ligne dans jeux_quest.txt (dossier de données de Sanctuary). Ils vont dans la bibliothèque (Pas joué) et dans la collection « Meta Quest 3 », marqués VR.</summary>
    void EnsureQuestList(IEnumerable<string> extra = null)
    {
        var p = Path.Combine(Paths.Data, "jeux_quest.txt");
        var names = new List<string>();
        if (!File.Exists(p))
        {
            try { File.WriteAllText(p, "# Écris ici les jeux de ton casque Meta Quest, un titre par ligne (les lignes qui commencent par # sont ignorées).\r\n", new System.Text.UTF8Encoding(true)); } catch { }
        }
        else
        {
            try { names = File.ReadAllLines(p).Where(x => !x.TrimStart().StartsWith("#")).Select(x => x.Contains('=') ? x.Substring(0, x.IndexOf('=')).Trim() : x.Trim()).Where(x => x.Length > 1).ToList(); } catch { return; }
        }
        if (extra != null) names.AddRange(extra.Where(x => !string.IsNullOrWhiteSpace(x) && x.Trim().Length > 1).Select(x => x.Trim()));
        CleanMetaJunk();
        if (names.Count == 0) return;
        if (!questSyncStarted)
        {
            questSyncStarted = true;
            QuestAdb.Status = s => Dispatcher.BeginInvoke(new Action(() => SetStatusText(s)));
            var nl = names.ToList();
            _ = Task.Run(async () => { try { await Task.Delay(20000); await QuestAdb.SyncAsync(nl, LogAdd); await ScanLaunchers(true); Dispatcher.Invoke(RefreshInstalled); } catch { } });
        }
        bool libChanged = false, colChanged = false, cfgChanged = false;
        CollectionData col = null;
        lock (lib.Lock)
        {
            foreach (var nm in names.GroupBy(NormName).Select(x => x.First()))
            {
                var k = NormName(nm); if (k.Length < 2) continue;
                if (cfg.Excluded.RemoveAll(x => NormName(x) == k) > 0) cfgChanged = true;
                var g = lib.Games.Values.FirstOrDefault(x => NormName(x.Name) == k);
                if (g == null)
                {
                    int id = LocalId(nm + "|quest3");
                    g = new Game { Id = id, Name = nm, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { QuestColName }, Status = "owned", Added = Fr.Now, Vr = true, VrChecked = true };
                    lib.Games[id.ToString()] = g; libChanged = true;
                }
                else
                {
                    if (!g.Vr) { g.Vr = true; g.VrChecked = true; libChanged = true; }
                    g.Platforms ??= new List<string>();
                    if (!g.Platforms.Any(pl => FamilyOf(pl) == "Réalité virtuelle")) { g.Platforms.Add(QuestColName); libChanged = true; }          // compte dans la famille « Réalité virtuelle » (liste des consoles)
                }
                col ??= colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals(QuestColName, StringComparison.OrdinalIgnoreCase));
                if (col == null) { col = new CollectionData { Id = -Math.Abs(Guid.NewGuid().GetHashCode()) - 1, Name = QuestColName, Slug = "loc-" + Guid.NewGuid().ToString("N").Substring(0, 8) }; colStore.Collections.Add(col); colChanged = true; }
                if (!col.Games.Any(x => x.Id == g.Id || NormName(x.Name) == k)) { col.Games.Add(g.CloneForLibrary()); col.GamesCount = Math.Max(col.GamesCount + 1, col.Games.Count); colChanged = true; }
            }
        }
        if (cfgChanged) cfg.Save();
        if (libChanged) lib.Save();
        if (colChanged) { colStore.Updated = Fr.Now; colStore.Save(); platKeyMap = null; LogAdd("Meta Quest 3 : jeux de jeux_quest.txt ajoutés à la collection."); }
    }
}
