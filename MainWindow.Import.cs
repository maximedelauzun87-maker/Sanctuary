using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Ajoute à la bibliothèque les jeux trouvés dans les launchers installés (Steam, Epic, Ubisoft, EA, GOG, Amazon, Xbox) — sans compte IGDB.</summary>
public partial class MainWindow
{
    internal static int LocalId(string name)
    {
        uint h = 2166136261;
        foreach (var c in NormName(name)) { h ^= c; h *= 16777619; }
        int id = (int)(h & 0x3FFFFFFF);
        return -(id == 0 ? 1 : id);       // négatif : ne peut pas entrer en conflit avec un identifiant IGDB
    }

    static readonly Dictionary<string, string> StoreCollections = new()
    {
        ["Steam"] = "Steam", ["Epic"] = "Epic Games (Legendary)", ["Ubisoft"] = "Ubisoft Connect", ["EA"] = "EA App",
        ["GOG"] = "GOG", ["Amazon"] = "Amazon Games (Nile)", ["Xbox"] = "Xbox PC", ["Rockstar"] = "Rockstar Games", ["Stove"] = "STOVE", ["IndieGala"] = "IndieGala",
    };

    /// <summary>Bouton « ⟳ Actualiser » : cherche tout de suite les nouveaux jeux (launchers, Exophase, RetroAchievements, jeux gratuits) et rafraîchit la page affichée.</summary>
    async void RefreshAll_Click(object sender, RoutedEventArgs e)
    {
        RefreshAllBtn.IsEnabled = false; RefreshAllBtn.Content = "…";
        try
        {
            SetStatus("⟳ Actualisation de Sanctuary…");
            int n = 0;
            try { n = await ImportFromLaunchers(true); } catch (Exception ex) { LogAdd("Actualiser (launchers) : " + ex.Message); }
            try { await RefreshAchNowAsync(); } catch (Exception ex) { LogAdd("Actualiser (Exophase) : " + ex.Message); }
            try { _ = LoadFreeAsync(); } catch { }
            try { RefreshInstalled(); } catch { }
            try { if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); } catch { }
            SetStatus(n > 0 ? $"✔ Actualisé : {n} nouveau(x) jeu(x) trouvé(s) dans les launchers." : "✔ Sanctuary est à jour.");
        }
        finally { RefreshAllBtn.IsEnabled = true; RefreshAllBtn.Content = "⟳"; }
    }

    internal async Task<int> ImportFromLaunchers(bool quiet = false, string only = null, bool addNew = true)
    {
        SetStatus("Recherche des jeux installés dans tes launchers…");
        var found = await Task.Run(() =>
        {
            var res = new List<(string Name, string Image, string Store)>();
            var sc = ScanLaunchers().GetAwaiter().GetResult();      // lecture partagée avec RefreshInstalled (pas de double scan)
            foreach (var kv in sc.Steam) res.Add((kv.Value, $"https://cdn.cloudflare.steamstatic.com/steam/apps/{kv.Key}/library_600x900.jpg", "Steam"));
            foreach (var kv in sc.Epic) res.Add((kv.Key, null, "Epic"));
            Dictionary<string, string> mine; lock (lib.Lock) mine = lib.Games.Values.GroupBy(g => NormName(g.Name)).ToDictionary(x => x.Key, x => x.First().Name);
            foreach (var o in sc.Other)
            {
                // le titre lu dans le launcher peut différer du nom du dossier : si un alias est un jeu de ma bibliothèque, on garde mon nom (pas de doublon)
                var nm = o.Aliases?.Select(a => mine.GetValueOrDefault(NormName(a))).FirstOrDefault(x => x != null) ?? o.Name;
                res.Add((nm, null, o.Store));
            }
            res = res.Where(x => !IsJunkName(x.Name)).ToList();
            if (only != null) res = res.Where(x => x.Store == only).ToList();
            return res;
        });

        int added = 0;
        lock (lib.Lock)
        {
            var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
            foreach (var x in ExcludedSet()) have.Add(x);
            foreach (var f in found)
            {
                if (string.IsNullOrWhiteSpace(f.Name)) continue;
                var n = NormName(f.Name);
                if (!addNew && !have.Contains(n)) continue;      // mode « ranger » : on ne touche qu'aux jeux déjà présents
                if (n.Length == 0 || !have.Add(n))
                {
                    // déjà présent : on complète la jaquette Steam si elle manque
                    var ex = lib.Games.Values.FirstOrDefault(g => NormName(g.Name) == n);
                    if (ex != null && string.IsNullOrEmpty(ex.Image) && f.Image != null) ex.Image = f.Image;
                    continue;
                }
                var id = LocalId(f.Name);
                if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                var g = new Game { Id = id, Name = f.Name.Trim(), Slug = "loc-" + Math.Abs(id), Image = f.Image, Status = "owned", Added = Fr.Now + added, Platforms = new List<string> { "PC" } };
                lib.Games[id.ToString()] = g;
                added++;
            }
        }
        if (added > 0) lib.Save();
        // chaque plateforme PC a sa collection (logo sur la jaquette, filtre dans la bibliothèque)
        // launcher par launcher, chacun marqué ✔ dans la barre d'état dès qu'il est synchronisé
        var done = new List<string>();
        foreach (var kv in StoreCollections)
        {
            if (only != null && kv.Key != only) continue;
            var grp = found.Where(f => f.Store == kv.Key && !string.IsNullOrWhiteSpace(f.Name)).ToList();
            if (grp.Count > 0)
            {
                var c = NewCollection(kv.Value);
                if (c != null)
                {
                    var names = ByName();
                    BulkAddToCollection(c, grp.Select(f => names.GetValueOrDefault(NormName(f.Name))).Where(g => g != null));
                }
            }
            done.Add($"{kv.Value} ✔ {grp.Count}");
            SetStatus("🔄 Synchro des launchers :  " + string.Join("   ", done));
        }
        RefreshInstalled();
        if (page == "home") OpenHomePage();
        else if (page == "bib") RefreshLibrary();
        if (!addNew) { if (!quiet) SetStatus("✔ Jeux rangés dans les collections de leurs launchers."); return 0; }
        if (!quiet || added > 0)
            SetStatus(added > 0 ? $"✔ {added} jeu{(added > 1 ? "x" : "")} ajouté{(added > 1 ? "s" : "")} depuis tes launchers." : "Aucun nouveau jeu trouvé dans tes launchers.");
        return added;
    }

    /// <summary>Importe TOUTE la bibliothèque Steam du compte (installés ou non) via l'API Steam ; le profil et « Détails du jeu » doivent être publics.</summary>
    async Task ImportAllAsync(string only)
    {
        await ImportFromLaunchers(false, only);
        if (only == null || only == "Steam") await ImportSteamLibrary();
    }

    internal async Task<int> ImportSteamLibrary(bool addNew = true)
    {
        if (string.IsNullOrWhiteSpace(cfg.SteamKey) || string.IsNullOrWhiteSpace(cfg.SteamUser))
        { SetStatus("Steam : renseigne ta clé API et ton pseudo Steam dans Paramètres."); return 0; }
        SetStatus("Lecture de ta bibliothèque Steam…");
        List<(int App, string Name)> owned;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            var user = cfg.SteamUser.Trim(); string sid = user;
            if (!(user.Length == 17 && user.All(char.IsDigit)))
            {
                var v = System.Text.Json.Nodes.JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={cfg.SteamKey}&vanityurl={Uri.EscapeDataString(user)}"));
                sid = v?["response"]?["steamid"]?.ToString();
                if (string.IsNullOrEmpty(sid)) { SetStatus("Steam : pseudo « " + user + " » introuvable."); return 0; }
            }
            var j = System.Text.Json.Nodes.JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key={cfg.SteamKey}&steamid={sid}&include_appinfo=1&include_played_free_games=1&l=french"));
            var arr = j?["response"]?["games"] as System.Text.Json.Nodes.JsonArray;
            if (arr == null) { LogAdd("Steam : liste vide (profil ou « Détails du jeu » pas public ?)"); return 0; }
            owned = arr.Select(x => (App: (int)(x?["appid"] ?? 0), Name: x?["name"]?.ToString() ?? "")).Where(x => x.App > 0 && x.Name.Length > 0).ToList();
        }
        catch (Exception ex) { LogAdd("Steam (bibliothèque) : " + ex.Message); SetStatus("Steam : lecture impossible (" + ex.Message + ")."); return 0; }

        int added = 0;
        var matchedIds = new HashSet<int>();
        lock (lib.Lock)
        {
            var byName = lib.Games.Values.GroupBy(g => LooseName(g.Name)).ToDictionary(x => x.Key, x => x.First());
            var bySteam = new Dictionary<int, Game>();                      // reconnaît aussi un jeu renommé à la main grâce à son identifiant Steam
            foreach (var sg in lib.Games.Values) if (sg.SteamApp > 0 && !bySteam.ContainsKey(sg.SteamApp)) bySteam[sg.SteamApp] = sg;
            var excl = ExcludedSet();
            foreach (var (app, name) in owned)
            {
                var n = LooseName(name);
                if (n.Length == 0) continue;
                Game ex = null;
                if (!byName.TryGetValue(n, out ex)) bySteam.TryGetValue(app, out ex);
                if (!addNew && ex == null) continue;
                if (ex == null && excl.Contains(n)) continue;
                if (ex != null)
                {
                    matchedIds.Add(ex.Id);
                    if (ex.SteamApp == 0) ex.SteamApp = app;
                    if (string.IsNullOrEmpty(ex.Image)) ex.Image = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{app}/library_600x900.jpg";
                    continue;
                }
                var id = LocalId(name);
                if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                var g = new Game { Id = id, Name = name.Trim(), Slug = "loc-" + Math.Abs(id), Image = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{app}/library_600x900.jpg",
                    Status = "owned", Added = Fr.Now + added, SteamApp = app, Platforms = new List<string> { "PC" } };
                lib.Games[id.ToString()] = g; byName[n] = g; matchedIds.Add(id); added++;
            }
        }
        lib.Save();
        // tous ces jeux vont dans la collection Steam
        var c = matchedIds.Count > 0 ? NewCollection("Steam") : null;
        if (c != null)
        {
            List<Game> toAdd; lock (lib.Lock) toAdd = lib.Games.Values.Where(g => matchedIds.Contains(g.Id)).ToList();
            BulkAddToCollection(c, toAdd);
        }
        RefreshInstalled();
        if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary();
        if (!addNew) return 0;
        SetStatus($"✔ Bibliothèque Steam : {owned.Count} jeux lus, {added} ajouté{(added > 1 ? "s" : "")}.");
        return added;
    }

    /// <summary>Tout automatique : launchers installés + bibliothèque Steam du compte ; les jeux sont ajoutés et rangés dans la collection de leur launcher.</summary>
    /// <summary>Dossiers techniques des launchers (InstallData, redistribuables…) qui ne sont pas des jeux.</summary>
    internal static bool IsJunkName(string name)
    {
        var raw = (name ?? "").Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(raw, @"^\d{4}-\d{2}-\d{2}([ T]\d{2}:\d{2}(:\d{2})?)?")) return true;      // une date (« 0001-01-01 00:00:00 ») n'est pas un jeu
        var n = NormName(raw);
        if (n.Length > 0 && n.All(char.IsDigit)) return true;
        if (n.StartsWith("nvidia") || n.StartsWith("geforce experience")) return true;          // pilotes / outils NVIDIA : pas des jeux
        return n is "ps3iso" or "ps3isos" or "iso" or "isos" or "installdata" or "installer" or "installers" or "redist" or "redistributable" or "redistributables" or "directx" or "vcredist" or "commonredist" or "support" or "temp" or "launcher";
    }

    /// <summary>Jeux de ma collection Abandonware que j'ai demandé de supprimer (patch, redistribuables, installeurs…).</summary>
    static readonly string[] userRemoved = { "007 blood stone patch en de", "build a lot", "setup savior", "vcredist x86", "windowsinstaller kb893803 x86" };
    internal static bool IsUserRemoved(string name) { var n = NormName(name); return n.Length > 0 && userRemoved.Any(x => n == NormName(x)); }

    /// <summary>Retire tout de suite (sans attendre la synchro) les faux jeux : dates, chiffres, dossiers techniques ; dans la bibliothèque, les collections et les listes Exophase.</summary>
    internal void PurgeJunk()
    {
        try
        {
            bool changed = false;
            lock (lib.Lock)
            {
                foreach (var k in lib.Games.Where(kv => IsJunkName(kv.Value.Name) || IsUserRemoved(kv.Value.Name)).Select(kv => kv.Key).ToList()) { lib.Games.Remove(k); changed = true; }
            }
            if (changed) lib.Save();
            int ps3Junk = ps3Cache.Entries.RemoveAll(x => IsJunkName(x.Title ?? "") || IsJunkName(x.Game?.Name ?? ""));
            if (ps3Junk > 0) { ps3Cache.Save(); changed = true; }
            int inCols = 0;
            foreach (var c in colStore.Collections) inCols += c.Games.RemoveAll(x => IsJunkName(x.Name) || IsUserRemoved(x.Name));
            if (inCols > 0) colStore.Save();
            achStore.Exo?.RemoveAll(a => IsJunkName(a.Name)); achStore.Ra?.RemoveAll(a => IsJunkName(a.Name)); achStore.Combine();
            if (changed || inCols > 0) { BuildColList(); RefreshLibrary(); if (page == "home") OpenHomePage(); }
        }
        catch (Exception ex) { LogAdd("Nettoyage : " + ex.Message); }
    }

    internal async Task AutoSyncGames(bool skipLaunchers)
    {
        try
        {
            // ancienne collection « Amazon Games » -> « Amazon (Nile) »
            bool renamed = false;
            foreach (var (oldName, newName) in new[] { ("Amazon Games", "Amazon Games (Nile)"), ("Amazon (Nile)", "Amazon Games (Nile)"), ("Epic Games", "Epic Games (Legendary)"), ("EA", "EA App"), ("Origin", "EA App") })
            {
                var oc = colStore.Collections.FirstOrDefault(c => string.Equals(c.Name.Trim(), oldName, StringComparison.OrdinalIgnoreCase));
                if (oc == null) continue;
                var target = colStore.Collections.FirstOrDefault(c => c != oc && c.Name.Trim() == newName);
                if (target == null) { oc.Name = newName; renamed = true; }
                else if (newName == "EA App")        // « EA » et « EA App » existent : on fusionne
                {
                    foreach (var og in oc.Games) if (!target.Games.Any(x => x.Id == og.Id)) target.Games.Add(og);
                    colStore.Collections.Remove(oc); renamed = true;
                }
            }
            if (renamed) { colStore.Save(); await Dispatcher.InvokeAsync(() => { BuildColList(); RefreshLibrary(); }); }
            // « InstallData » & co ne sont pas des jeux : on les retire de la bibliothèque et on les exclut
            List<Game> junk; lock (lib.Lock) junk = lib.Games.Values.Where(g => IsJunkName(g.Name) || IsUserRemoved(g.Name)).ToList();
            foreach (var j in junk)
            {
                if (!cfg.Excluded.Any(x => NormName(x) == NormName(j.Name))) cfg.Excluded.Add(j.Name);
                var jj = j; await Dispatcher.InvokeAsync(() => RemoveGame(jj));
            }
            // et des collections (Amazon Games, Steam…) où il a pu être rangé
            int inCols = 0;
            foreach (var c in colStore.Collections) inCols += c.Games.RemoveAll(x => IsJunkName(x.Name) || IsUserRemoved(x.Name));
            if (inCols > 0) colStore.Save();
            if (junk.Count > 0 || inCols > 0) { cfg.Save(); await Dispatcher.InvokeAsync(() => { BuildColList(); RefreshLibrary(); }); }
            // au démarrage : seulement les launchers (Exophase / RetroAchievements arrivent avec la page Succès, en arrière-plan)
            if (!skipLaunchers) await ImportFromLaunchers(true);          // lecture locale (jeux installés) : à chaque démarrage
            if (StartupDue("boutiques", 3))          // comptes en ligne (Steam, Epic, GOG, Amazon) : au plus toutes les 3 h
            {
                if (!string.IsNullOrWhiteSpace(cfg.SteamKey) && !string.IsNullOrWhiteSpace(cfg.SteamUser)) await ImportSteamLibrary();
                await SyncEpicAsync(true);                 // Epic complet via Legendary (si installé et connecté)
                await SyncGogAsync(true);                  // GOG complet via gogdl (si installé et connecté)
                await SyncAmazonAsync(true);               // Amazon Games complet via Nile (si installé et connecté)
            }
            else LogAdd("Démarrage : comptes Steam / Epic / GOG / Amazon déjà lus il y a moins de 3 h, non relus.");
            // retire les collections de boutique restées vides (ex. « Steam » sans jeu)
            var auto = new HashSet<string>(StoreCollections.Values.Append("Steam").Append("GOG"), StringComparer.OrdinalIgnoreCase);
            if (colStore.Collections.RemoveAll(c => auto.Contains(c.Name.Trim()) && c.Games.Count == 0) > 0)
            { colStore.Save(); await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); }); }
            try { await MergeIsoEntriesAsync(); } catch (Exception ex) { LogAdd("RPCS3 ISO : " + ex.Message); }
            await Dispatcher.InvokeAsync(SyncRpcs3Collection);
            _ = EaRefreshAsync();
            SetStatus("✔ Launchers synchronisés.");
            _ = AutoMetaAsync();                       // descriptifs, genres, dates : Steam / Wikipédia / IGDB
        }
        catch (Exception ex) { LogAdd("Synchro des jeux : " + ex.Message); }
    }

    static string StoreOfExophase(string detail)
    {
        var d = NormName(detail ?? "");
        if (d.Length == 0) return null;
        bool consoleOnly = (d.Contains("xbox") || d.Contains("playstation") || d.Contains("ps3") || d.Contains("ps4") || d.Contains("ps5") || d.Contains("nintendo") || d.Contains("switch"))
                           && !d.Contains("windows") && !d.Contains("microsoftstore") && !d.Contains("pc");
        if (consoleOnly) return null;                  // jeu de console : jamais dans une collection de launcher PC
        if (d.Contains("steam")) return "Steam";
        if (d.Contains("epic")) return "Epic Games (Legendary)";
        if (d.Contains("gog")) return "GOG";
        if (d.Contains("ubisoft") || d.Contains("uplay")) return "Ubisoft Connect";
        if (d.Contains("origin") || d == "ea" || d.Contains("eaapp") || d.Contains("eadesktop")) return "EA App";
        if (d.Contains("amazon")) return "Amazon Games (Nile)";
        if (d.Contains("rockstar")) return "Rockstar Games";
        if (d.Contains("microsoftstore") || d.Contains("windowsstore")) return "Xbox PC";
        return null;
    }

    /// <summary>Ajoute à la bibliothèque (installés ou non) les jeux PC du profil Exophase et les range dans la collection de leur launcher.</summary>
    int exoSyncSig;
    int ExoSig()
    {
        var all = (achStore.Exo ?? new()).Concat(achStore.Ra ?? new()).ToList();
        int h = all.Count; foreach (var a in all) h = h * 31 + (a.Name ?? "").GetHashCode() + (a.Detail ?? "").GetHashCode();
        int g; lock (lib.Lock) g = lib.Games.Count;
        return HashCode.Combine(h, g, colStore.Collections.Sum(c => c.Games.Count), ExcludedSet().Count);
    }

    internal async Task SyncFromExophase()
    {
        try
        {
            if (ExoSig() == exoSyncSig) return;          // rien n'a changé depuis la dernière synchro : inutile de refaire 1 000 jeux sur le fil principal (blocages de 3 s)
            var exoN = (achStore.Exo ?? new()).Count; var excl = ExcludedSet(); int inLib; lock (lib.Lock) inLib = lib.Games.Count;
            await SyncFromExophaseCore();
            exoSyncSig = ExoSig();
            int exclN = (achStore.Exo ?? new()).Count(a => excl.Contains(NormName(a.Name)));
            int inLib2; lock (lib.Lock) inLib2 = lib.Games.Count;
            LogAdd($"Exophase → bibliothèque : {exoN} jeux lus, {exclN} exclus, bibliothèque {inLib} → {inLib2} jeux.");
        }
        catch (Exception ex) { LogAdd("Exophase → bibliothèque : erreur « " + ex.Message + " »"); }
    }

    async Task SyncFromExophaseCore()
    {
        await Task.CompletedTask;
        List<AchGame> exoGames = (achStore.Exo ?? new()).Concat(achStore.Ra ?? new()).ToList();      // Exophase (dont Google Play) + RetroAchievements
        if (exoGames == null || exoGames.Count == 0) return;
        exoGames = exoGames.Where(a => !IsJunkName(a.Name)).ToList();
        // jeux de console Xbox jamais joués (aucun succès, aucun temps de jeu) : essais, démos, Game Pass, jeux d'amis… absents de ce que tu possèdes : non ajoutés
        var unplayedXbox = new HashSet<string>(exoGames.Where(a => (a.Detail ?? "").Contains("xbox", StringComparison.OrdinalIgnoreCase) && !(a.Detail ?? "").Contains("360") && StoreOfExophase(a.Detail) == null && a.Earned <= 0 && a.Minutes <= 0 && a.Last <= 0).Select(a => NormName(a.Name)));
        var playedXbox = new HashSet<string>(exoGames.Where(a => (a.Detail ?? "").Contains("xbox", StringComparison.OrdinalIgnoreCase) && (a.Earned > 0 || a.Minutes > 0 || a.Last > 0)).Select(a => NormName(a.Name)));
        unplayedXbox.ExceptWith(playedXbox);
        try
        {
            int rm = 0;
            lock (lib.Lock)
                foreach (var k in lib.Games.Where(kv => unplayedXbox.Contains(NormName(kv.Value.Name)) && kv.Value.Slug != null && kv.Value.Slug.StartsWith("loc-") && kv.Value.Status == "owned" && kv.Value.MyRating == 0
                    && (kv.Value.Platforms ?? new()).Count > 0 && (kv.Value.Platforms ?? new()).All(p => PlatformIcons.KeyOf(p ?? "") == "xbox") && PlayMinutesTotal(kv.Value) < 1).Select(kv => kv.Key).ToList()) { lib.Games.Remove(k); rm++; }
            if (rm > 0)
            {
                lib.Save();
                foreach (var c in colStore.Collections) c.Games.RemoveAll(x => unplayedXbox.Contains(NormName(x.Name)) && (x.Platforms ?? new()).All(p => PlatformIcons.KeyOf(p ?? "") == "xbox") && !lib.Games.ContainsKey(x.Id.ToString()));
                colStore.Save(); BuildColList();
                LogAdd("Xbox : " + rm + " jeu(x) de console jamais joué(s) retiré(s) de la bibliothèque (ni succès ni temps de jeu).");
            }
        }
        catch { }
        exoGames = exoGames.Where(a => !unplayedXbox.Contains(NormName(a.Name))).ToList();
        var items = exoGames.Select(g => (g.Name, g.Icon, Store: StoreOfExophase(g.Detail), Plat: g.Detail != null && g.Detail.Contains('·') ? g.Detail[(g.Detail.LastIndexOf('·') + 1)..].Trim() : g.Detail)).Where(x => !string.IsNullOrWhiteSpace(x.Name)).ToList();
        if (items.Count == 0) return;
        int added = 0; var addedNames = new List<string>();
        lock (lib.Lock)
        {
            var have = new HashSet<string>(lib.Games.Values.Select(g => NormName(g.Name)));
            foreach (var x in ExcludedSet()) have.Add(x);
            foreach (var it in items)
            {
                var n = NormName(it.Name);
                if (n.Length == 0 || !have.Add(n)) continue;
                var id = LocalId(it.Name);
                if (lib.Games.ContainsKey(id.ToString())) continue;          // jeu déjà là (renommé à la main ?) : on ne l'écrase pas
                lib.Games[id.ToString()] = new Game { Id = id, Name = it.Name.Trim(), Slug = "loc-" + Math.Abs(id), Image = it.Icon, Status = "owned", Added = Fr.Now + added };
                // PC : plateforme « PC » (collection du launcher) ; sinon la console d'Exophase. Les consoles n'ont pas de collection, donc restent hors du Big Picture.
                var gm = lib.Games[id.ToString()];
                if (it.Store != null) gm.Platforms.Add("PC"); else if (!string.IsNullOrWhiteSpace(it.Plat)) gm.Platforms.Add(it.Plat.Trim());
                added++; addedNames.Add(it.Name.Trim());
            }
        }
        if (added > 0) { lib.Save(); LogAdd("Exophase : " + added + " nouveau(x) jeu(x) ajouté(s) : " + string.Join(", ", addedNames.Take(10))); if (added <= 5) SetStatus("🎮 Nouveau jeu détecté via Exophase : " + string.Join(", ", addedNames)); else SetStatus("🎮 " + added + " nouveaux jeux détectés via Exophase."); }
        // nettoyage : jeux de console déjà rangés par erreur dans une collection de launcher PC (Ubisoft Connect…)
        try
        {
            var consoleNames = new HashSet<string>(exoGames.Where(g => g.Detail != null && StoreOfExophase(g.Detail) == null && !string.IsNullOrWhiteSpace(g.Detail)).Select(g => NormName(g.Name)));
            bool dirty = false;
            foreach (var col in colStore.Collections.Where(c => new[] { "Ubisoft Connect", "EA App", "GOG", "Amazon Games (Nile)" }.Any(n => c.Name.Trim().Equals(n, StringComparison.OrdinalIgnoreCase))))
                dirty |= col.Games.RemoveAll(g => consoleNames.Contains(NormName(g.Name)) && !(g.Platforms ?? new List<string>()).Any(IsPlatPc)) > 0;          // un jeu EA / Ubisoft / GOG aussi sorti sur console (même nom sur Exophase) reste dans sa collection tant qu'il a la plateforme PC
            if (dirty) { colStore.Save(); BuildColList(); }
        }
        catch { }
        foreach (var grp in items.Where(x => x.Store != null).GroupBy(x => x.Store))
        {
            var c = NewCollection(grp.Key);
            if (c == null) continue;
            var names = ByName();
            BulkAddToCollection(c, grp.Select(it => names.GetValueOrDefault(NormName(it.Name))).Where(g => g != null));
        }
        if (added > 0) { RefreshInstalled(); if (page == "home") OpenHomePage(); else if (page == "bib") RefreshLibrary(); }
    }

    Dictionary<string, Game> ByName()
    {
        lock (lib.Lock) return lib.Games.Values.GroupBy(g => NormName(g.Name)).ToDictionary(x => x.Key, x => x.First());
    }

    /// <summary>Ajoute plusieurs jeux à une collection en une fois (un seul enregistrement et un seul rafraîchissement).</summary>
    void BulkAddToCollection(CollectionData c, IEnumerable<Game> games)
    {
        var have = c.Games.Select(x => x.Id).ToHashSet();
        foreach (var g in games) if (have.Add(g.Id)) c.Games.Add(g.CloneForLibrary());
        c.GamesCount = Math.Max(c.GamesCount, c.Games.Count);
        colStore.Save();
        BuildColList();
        platKeyMap = null;
        foreach (var vg in bibGames.Concat(colGames).Concat(decGames)) ApplyPlats(vg);
    }

    /// <summary>Nom sans « EA SPORTS » / « The » devant (« WRC » = « EA SPORTS™ WRC »), pour rapprocher la bibliothèque Steam de la mienne.</summary>
    static string LooseName(string name)
    {
        var n = NormName(name);
        foreach (var p in new[] { "easports", "ea", "the" })
            if (n.StartsWith(p) && n.Length > p.Length + 2) { n = n.Substring(p.Length); break; }
        if (n.StartsWith("gta") && n.Length > 3) n = "grandtheftauto" + n.Substring(3);        // « GTA V » = « Grand Theft Auto V »
        return n;
    }

    /// <summary>Boutique d'une cible choisie à la main : d'après son lien, sinon la collection PC du jeu (hors Steam/Epic si une seule), sinon « CE PC ».</summary>
    internal string PersoStore(Game game, string target)
    {
        var t = (target ?? "").ToLowerInvariant();
        if (t.Contains("amazon")) return "Amazon Games (Nile)";
        if (t.StartsWith("steam:") || t.Contains("\\steam\\")) return "Steam";
        if (t.Contains("epicgames")) return "Epic Games (Legendary)";
        if (t.StartsWith("uplay:") || t.Contains("ubisoft")) return "Ubisoft Connect";
        if (t.StartsWith("origin") || t.Contains("\\ea games\\") || t.Contains("eadesktop")) return "EA App";
        if (t.StartsWith("goggalaxy") || t.Contains("gog")) return "GOG";
        var cols = colStore.Collections.Where(c => c.Games.Any(x => x.Id == game.Id)).Select(c => c.Name.Trim()).Where(n => FamilyOf(n) == "PC").Distinct().ToList();
        if (cols.Count == 1) return cols[0];
        var others = cols.Where(n => !n.Contains("Steam", StringComparison.OrdinalIgnoreCase) && !n.Contains("Epic", StringComparison.OrdinalIgnoreCase)).ToList();
        return others.Count == 1 ? others[0] : "CE PC";
    }

    HashSet<string> ExcludedSet() => new(cfg.Excluded.Select(NormName));

    void CardMenu_Exclude(object sender, RoutedEventArgs e)
    {
        var g = CardGame(sender);
        if (g == null) return;
        if (!cfg.Excluded.Any(x => NormName(x) == NormName(g.Name))) cfg.Excluded.Add(g.Name);
        cfg.Save();
        RemoveGame(g);
        SetStatus($"🚫 « {g.Name} » exclu : retiré et ne sera plus réimporté (Paramètres > Liste d'exclusion).");
        RefreshLibrary();
    }

    void ExclusionList_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window { Title = "Liste d'exclusion", Width = 460, Height = 520, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Res("BgBrush") };
        var red = Color.FromRgb(0xd6, 0x32, 0x3c);
        var wrap = new WrapPanel();
        var selected = new HashSet<string>();
        var tiles = new Dictionary<string, Border>();
        foreach (var n in cfg.Excluded.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
        {
            var name = n;
            var tb = new TextBlock { Text = "🚫  " + name, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 200 };
            var tile = new Border { Child = tb, Background = new SolidColorBrush(Color.FromArgb(0xcc, red.R, red.G, red.B)), BorderBrush = new SolidColorBrush(red), BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, ToolTip = "Cliquer pour sélectionner" };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (!selected.Remove(name)) selected.Add(name);
                tile.BorderBrush = selected.Contains(name) ? Brushes.White : new SolidColorBrush(red);
                tile.Opacity = selected.Contains(name) ? 0.65 : 1;
            };
            tiles[name] = tile; wrap.Children.Add(tile);
        }
        var scroll = new ScrollViewer { Margin = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap };
        var hint = new TextBlock { Text = cfg.Excluded.Count == 0 ? "Aucun jeu exclu." : "Ces jeux ne sont jamais ajoutés par la synchro (launchers, Steam, Exophase, RetroAchievements).", Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 12, 12, 0) };
        var btn = new Button { Content = "Retirer la sélection de la liste d'exclusion", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(12, 0, 12, 12), HorizontalAlignment = HorizontalAlignment.Left };
        btn.Click += (_, _) =>
        {
            foreach (var it in selected.ToList()) { cfg.Excluded.Remove(it); wrap.Children.Remove(tiles[it]); }
            selected.Clear();
            cfg.Save();
        };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(scroll, 1); Grid.SetRow(btn, 2);
        grid.Children.Add(hint); grid.Children.Add(scroll); grid.Children.Add(btn);
        win.Content = grid;
        win.ShowDialog();
    }

    void ImportLaunchers_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string;
        _ = ImportAllAsync(string.IsNullOrEmpty(tag) ? null : tag);
    }
}
