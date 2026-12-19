using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

/// <summary>Mes jeux Xbox PC (installés ou non) : historique des titres du compte lu via OpenXBL, rangé dans la collection « Xbox PC ».</summary>
public partial class MainWindow
{
    /// <summary>Ma liste fixe ne s'applique qu'à mon compte Windows ou à ma clé OpenXBL (comparée par empreinte : la clé n'est pas dans le code).</summary>
    bool MyXboxList
    {
        get
        {
            if (string.Equals(Environment.UserName, "maxim", StringComparison.OrdinalIgnoreCase)) return true;
            try { var k = (cfg.XblKey ?? "").Trim(); if (k.Length == 0) return false; return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(k))).Equals("AADC4DF111554DD78AC1B507B337466A2CF5228255DA12B116B04E6088D00551", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }
    }

    /// <summary>Mes jeux Xbox PC (bibliothèque de l'app Xbox, état « Propriétaire »), y compris les jeux Xbox 360 / console.</summary>
    static readonly string[] XboxOwnedSeed = {
        "Assassin's Creed The Ezio Collection","XIII","Assassin's Creed III Remastered","Kona II: Brume","Need for Speed Heat","Need for Speed Heat Deluxe Edition","BLACKTAIL","Candy Crush Saga","Psychonauts 2",
        "Wolfenstein II: The New Colossus","Wolfenstein: The Old Blood","Shady Part of Me","Riptide GP: Renegade","SpongeBob SquarePants: Battle for Bikini Bottom - Rehydrated","LEGO Worlds",
        "ReCore Definitive Edition","Resident Evil Village","DOOM Eternal","Star Wars: Squadrons","RoboCop: Rogue City - Alex Murphy Edition","RoboCop: Rogue City","Unravel Two","Spirit of the North: Enhanced Edition","Bramble: The Mountain King",
        "The LEGO Movie 2 Videogame","DiRT 5","eFootball","Resident Evil 2","Assassin's Creed Valhalla","Fallout 76",
        "Metro Exodus","Metro Exodus Gold Edition","Sleeping Dogs: Definitive Edition","Assetto Corsa Ultimate Edition","Assetto Corsa","Ori and the Will of the Wisps","Just Cause 4","Assassin's Creed Rogue Remastered","ZOMBI","Assassin's Creed Odyssey","Saints Row IV: Re-Elected",
        "LEGO Batman 2: DC Super Heroes","LEGO Indiana Jones: The Original Adventures","Conker: Live & Reloaded","The Callisto Protocol","Lot Aventures nordiques","Retro Classics","Darwin's Paradox!"
    };

    /// <summary>Au démarrage : si la clé OpenXBL est renseignée, « Xbox PC » est mise à jour automatiquement (au plus une fois par jour).</summary>
    internal async Task XboxOwnedAutoAsync()
    {
        try
        {
            if (!MyXboxList) return;
            var mark = Path.Combine(Paths.Data, "xboxpc_seed8.ok");
            if (File.Exists(mark) && (MyXboxList || (DateTime.Now - File.GetLastWriteTime(mark)).TotalHours < 24)) return;
            await Dispatcher.InvokeAsync(() => XboxOwnedAsync());
        }
        catch { }
    }

    /// <summary>Un jeu de la collection « Xbox PC » absent de la bibliothèque est compté mais jamais affiché : on l'y ajoute (« Pas joué »), sauf s'il a été retiré à la main. Même nom déjà présent : la collection reprend cette fiche.</summary>
    readonly HashSet<string> xbLoggedExcl = new();

    /// <summary>Jeux « épinglés » dans Xbox PC : Darwin's Paradox! et les titres écrits dans xbox_force.txt. Ils sont toujours dans la bibliothèque et dans la collection « Xbox PC » (même retirés à la main avant : c'est un choix explicite), et rien ne les en enlève.</summary>
    void EnsureXboxPinned()
    {
        var names = new List<string> { "Darwin's Paradox!" };
        try { var p = Path.Combine(Paths.Data, "xbox_force.txt"); if (File.Exists(p)) names.AddRange(File.ReadAllLines(p).Select(x => x.Trim()).Where(x => x.Length > 1)); } catch { }
        bool libChanged = false, colChanged = false, cfgChanged = false;
        CollectionData col = null;
        lock (lib.Lock)
        {
            foreach (var nm in names.GroupBy(NormName).Select(x => x.First()))
            {
                var k = NormName(nm); if (k.Length < 3) continue;
                if (cfg.Excluded.RemoveAll(x => NormName(x) == k) > 0) cfgChanged = true;
                var g = lib.Games.Values.FirstOrDefault(x => NormName(x.Name) == k);
                if (g == null)
                {
                    int id = LocalId(nm + "|xboxpc");
                    g = new Game { Id = id, Name = nm, Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "PC" }, Status = "owned", Added = Fr.Now };
                    lib.Games[id.ToString()] = g; libChanged = true;
                }
                col ??= colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase));
                if (col == null) { col = new CollectionData { Id = -Math.Abs(Guid.NewGuid().GetHashCode()) - 1, Name = "Xbox PC", Slug = "loc-" + Guid.NewGuid().ToString("N").Substring(0, 8) }; colStore.Collections.Add(col); colChanged = true; }
                if (!col.Games.Any(x => x.Id == g.Id || NormName(x.Name) == k)) { col.Games.Add(g.CloneForLibrary()); col.GamesCount = Math.Max(col.GamesCount + 1, col.Games.Count); colChanged = true; }
            }
        }
        if (cfgChanged) cfg.Save();
        if (libChanged) lib.Save();
        if (colChanged) { colStore.Updated = Fr.Now; colStore.Save(); platKeyMap = null; LogAdd("Xbox PC : jeux épinglés ajoutés à la collection."); }
    }
    void SyncXboxColToLib()
    {
        var col = colStore.Collections.FirstOrDefault(c => c.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase));
        if (col == null || col.Games.Count == 0) return;
        bool libChanged = false, colChanged = false;
        lock (lib.Lock)
        {
            var libByName = new Dictionary<string, Game>(); foreach (var lg in lib.Games.Values) libByName.TryAdd(NormName(lg.Name), lg);
            var excl = ExcludedSet(); int k = 0;
            for (int i = 0; i < col.Games.Count; i++)
            {
                var cg = col.Games[i];
                if (lib.Games.ContainsKey(cg.Id.ToString())) continue;
                if (libByName.TryGetValue(NormName(cg.Name), out var same)) { col.Games[i] = same.CloneForLibrary(); colChanged = true; continue; }
                if (excl.Contains(NormName(cg.Name))) { if (xbLoggedExcl.Add(NormName(cg.Name))) LogAdd("Xbox PC : « " + cg.Name + " » est dans la liste des jeux retirés à la main : non affiché."); continue; }
                var ng = cg.CloneForLibrary(); ng.Status = "owned"; ng.Added = Fr.Now + k++;
                lib.Games[ng.Id.ToString()] = ng; libByName[NormName(ng.Name)] = ng; libChanged = true;
            }
        }
        if (libChanged) { lib.Save(); LogAdd("Xbox PC : jeux de la collection ajoutés à la bibliothèque."); }
        if (colChanged) { colStore.Save(); platKeyMap = null; }
    }

    async Task XboxOwnedAsync(List<string> forced = null)
    {
        XboxOwnedBtn.IsEnabled = false;
        try
        {
            List<string> names;
            if (forced != null) names = forced.ToList();          // liste lue dans l'app Xbox
            else if (MyXboxList)          // ma bibliothèque Xbox (app Xbox, « Propriétaire ») : liste fixe, sans clé
                names = XboxOwnedSeed.ToList();
            else return;          // plus d'import OpenXBL : seulement ma liste ou la lecture de l'app Xbox
            if (MyXboxList && forced != null) foreach (var sn in XboxOwnedSeed) if (!names.Any(nx => NormName(nx) == NormName(sn))) names.Add(sn);          // ma liste fixe est toujours complète, même avec la lecture de l'app Xbox
            if (names.Count == 0) { XboxOwnedLabel.Text = "✖ Aucun jeu PC trouvé dans ton historique Xbox (voir le Journal)."; return; }
            // seuls les jeux installables sur PC (version Windows chez Microsoft) ; console seulement = écartés
            XboxOwnedLabel.Text = $"{names.Count} jeux lus, tri des jeux installables sur PC…";
            var pcNames = new List<string>(); int consoleDropped = 0;
            var fk = XboxForceKeys(); fk.Add(NormName("Darwin's Paradox!")); foreach (var nm in names) { if (MyXboxList || fk.Contains(NormName(nm)) || await XboxPcTitleOkAsync(nm) != false) pcNames.Add(nm); else consoleDropped++; }          // écartés seulement si Microsoft dit « pas de version Windows »
            try { Json.Write(XboxPcOkFile, xboxPcOk); } catch { }
            if (consoleDropped > 0) LogAdd($"Xbox : {consoleDropped} jeux non Windows écartés (console seulement ou non confirmés).");
            try { var sc0 = await ScanLaunchers(); foreach (var xo in sc0.Other.Where(x0 => x0.Store == "Xbox" && !string.IsNullOrWhiteSpace(x0.Name))) if (!pcNames.Any(pn0 => NormName(pn0) == NormName(xo.Name))) pcNames.Add(xo.Name); } catch { }          // jeux Xbox installés : toujours dans la collection, même hors de la liste
            names = pcNames;
            if (names.Count == 0) { XboxOwnedLabel.Text = "✖ Aucun jeu installable sur PC trouvé."; return; }
            XboxOwnedLabel.Text = $"{names.Count} jeux PC trouvés, liaison avec IGDB…";
            var found = new Game[names.Count]; var consoleOnly = new bool[names.Count];
            var installedXb = new HashSet<string>();
            try { var sc = await ScanLaunchers(); foreach (var o in sc.Other.Where(o => o.Store == "Xbox")) { installedXb.Add(NormName(o.Name)); foreach (var al in o.Aliases ?? new List<string>()) installedXb.Add(NormName(al)); } } catch { }
            var gate = new SemaphoreSlim(3);
            await Task.WhenAll(names.Select(async (title, i) =>
            {
                await gate.WaitAsync();
                try
                {
                    if (igdb.HasIgdb)
                    {
                        var (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "6");
                        bool viaPc = res.Count > 0;
                        if (res.Count == 0) (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "");          // jeu sans version PC (Xbox 360…)
                        var n = NormName(title);
                        found[i] = res.FirstOrDefault(g => NormName(g.Name) == n) ?? res.FirstOrDefault(g => { var gn = NormName(g.Name); return gn.Length >= 4 && n.Length >= 4 && (gn.Contains(n) || n.Contains(gn)); });
                    }
                }
                catch { }
                finally { gate.Release(); }
            }));
            for (int i = 0; i < found.Length; i++)          // trouvé sur IGDB sans aucune version PC (et pas installé) : pas compatible PC, on l'enlève
                if (!MyXboxList && found[i] != null && !installedXb.Contains(NormName(names[i])) && !installedXb.Contains(NormName(found[i].Name)) && !(found[i].Platforms ?? new()).Any(p => p != null && (p.Contains("PC", StringComparison.OrdinalIgnoreCase) || p.Contains("Windows", StringComparison.OrdinalIgnoreCase))))
                { LogAdd("Xbox PC : « " + names[i] + " » n'est pas compatible PC, retiré."); consoleOnly[i] = true; }
            for (int i = 0; i < found.Length; i++)
                if (found[i] == null) { var id = LocalId(names[i] + "|xboxpc"); found[i] = new Game { Id = id, Name = names[i], Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { "PC" } }; }
            var games = found.Where((g, i) => !consoleOnly[i]).GroupBy(g => g.Id).Select(x => x.First()).ToList();
            // chaque jeu de la collection doit aussi être dans la bibliothèque (sinon il est compté mais jamais affiché) : ajouté en « Pas joué » ; un jeu déjà présent sous le même nom garde sa fiche
            int addedX = 0;
            lock (lib.Lock)
            {
                var libByName = new Dictionary<string, Game>(); foreach (var lg in lib.Games.Values) libByName.TryAdd(NormName(lg.Name), lg);
                var excl = ExcludedSet();
                for (int gi = 0; gi < games.Count; gi++)
                {
                    var xg = games[gi];
                    if (lib.Games.ContainsKey(xg.Id.ToString())) continue;
                    if (libByName.TryGetValue(NormName(xg.Name), out var lg2)) { games[gi] = lg2; continue; }
                    if (excl.Contains(NormName(xg.Name))) { LogAdd("Xbox PC : « " + xg.Name + " » est dans la liste des jeux retirés à la main : non affiché."); continue; }          // retiré à la main : reste caché
                    var ng = xg.CloneForLibrary(); ng.Status = "owned"; ng.Added = Fr.Now + addedX;
                    lib.Games[ng.Id.ToString()] = ng; libByName[NormName(ng.Name)] = ng; addedX++;
                }
            }
            if (addedX > 0) { lib.Save(); LogAdd("Xbox PC : " + addedX + " jeux ajoutés à la bibliothèque."); }
            var col = NewCollection("Xbox PC");
            if (col != null)
            {
                if (MyXboxList || forced != null) { var keep = games.Select(g => g.Id).ToHashSet(); var pinned = XboxForceKeys(); pinned.Add(NormName("Darwin's Paradox!")); col.Games.RemoveAll(g => !keep.Contains(g.Id) && !pinned.Contains(NormName(g.Name))); colStore.Updated = Fr.Now; colStore.Save(); }          // exactement ma liste : tout le reste est retiré
                BulkAddToCollection(col, games); BuildColList(); RefreshLibrary();
            }
            try { File.WriteAllText(Path.Combine(Paths.Data, "xboxpc_seed8.ok"), DateTime.Now.ToString("s")); } catch { }
            LogAdd("Xbox PC : liste lue — " + names.Count + " jeux, " + games.Count + " dans la collection : " + string.Join(", ", games.Select(g => g.Name).Take(60)));
            XboxOwnedLabel.Text = $"✔ {games.Count} jeux dans la collection « Xbox PC ».";
            _ = XboxRefreshAsync();
            SetStatus($"✔ Xbox PC : {games.Count} jeux de ton compte.");
        }
        catch (Exception ex) { XboxOwnedLabel.Text = "✖ " + ex.Message; LogAdd("Xbox PC (liste) : erreur — " + ex); }
        finally { XboxOwnedBtn.IsEnabled = true; }
    }
}
