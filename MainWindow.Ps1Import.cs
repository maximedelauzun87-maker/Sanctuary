using System.IO;

namespace RAWGame;

/// <summary>Remet dans la collection PS1 la liste des jeux PS1 de l'utilisateur (une seule fois), avec leurs fiches IGDB.</summary>
public partial class MainWindow
{
    static readonly string[] Ps1Titles =
    {
        "40 Winks", "007: Tomorrow Never Dies", "007: The World Is Not Enough", "007 Racing", "Action Man: Destruction X", "Action Man: Mission Xtreme",
        "Agent Armstrong", "Burning Road", "Cool Boarders", "Cool Boarders 2", "Cool Boarders 3", "Cool Boarders 4", "Dave Mirra Freestyle BMX",
        "Destruction Derby", "Destruction Derby 2", "Destruction Derby Raw", "Die Hard Trilogy", "Die Hard Trilogy 2: Viva Las Vegas",
        "Disney's Action Game featuring Hercules", "Disney's Aladdin in Nasira's Revenge", "Driver 2", "Duke Nukem: Time to Kill",
        "Fighting Force", "Fighting Force 2", "Frogger", "Frogger 2: Swampy's Revenge", "G-Police", "Heart of Darkness", "Jackie Chan Stuntmaster",
        "Lucky Luke: Western Fever", "Lucky Luke", "Overboard!", "Pandemonium 2", "Pandemonium!", "Rascal", "Ridge Racer", "Ridge Racer Type 4",
        "Road Rash 3D", "Syphon Filter", "Syphon Filter 2", "Syphon Filter 3", "Tekken", "Tekken 2", "Tekken 3",
    };

    static readonly string[] WiiTitles =
    {
        "Agatha Christie: And Then There Were None", "Agatha Christie: Evil Under the Sun", "Agent Hugo: Hula Holiday", "Agent Hugo: Lemoon Twist",
        "Crash: Mind over Mutant", "Disaster: Day of Crisis", "Donkey Kong Country Returns", "Go West! A Lucky Luke Adventure", "GoldenEye 007",
        "Kirby's Adventure Wii", "MadWorld", "Mario Kart Wii", "Metroid: Other M", "Rayman Raving Rabbids 2", "Red Steel", "Red Steel 2",
        "A Shadow's Tale", "Silent Hill: Shattered Memories", "Super Mario Galaxy", "Super Mario Galaxy 2", "Super Paper Mario",
        "Tak and the Guardians of Gross", "Tales of Symphonia: Dawn of the New World", "Tetris Party Deluxe", "The Adventures of Tintin: The Secret of the Unicorn",
        "The Ant Bully", "Thor: God of Thunder", "TMNT", "TNA iMPACT!", "Wario Land: The Shake Dimension", "Wii Play", "Wii Sports",
    };

    static readonly string[] SnesTitles = { "Super Mario All-Stars", "Super Mario Kart", "Super Mario World 2: Yoshi's Island", "Super Mario World" };

    internal async Task ImportConsoleListsAsync()
    {
        try      // « Xbox PC » : remise à zéro (une seule fois) pour ne garder que MES jeux (installés, puis import du compte)
        {
            var rm = Path.Combine(Paths.Data, "xboxpc_reset3.ok");
            if (!File.Exists(rm))
            {
                var xpc = colStore.Collections.FirstOrDefault(k => k.Name.Trim().Equals("Xbox PC", StringComparison.OrdinalIgnoreCase));
                if (xpc != null) { xpc.Games.Clear(); colStore.Updated = Fr.Now; colStore.Save(); }
                File.WriteAllText(rm, DateTime.Now.ToString("s"));
            }
        }
        catch (Exception ex) { LogAdd("Xbox PC (remise à zéro) : " + ex.Message); }
        try      // « Xbox PC » : mes jeux Xbox installés (dossier XboxGames / Microsoft Store), à part du catalogue « Xbox Game Pass »
        {
            var sc = await ScanLaunchers();
            var installed = new HashSet<string>();
            foreach (var o in sc.Other.Where(o => o.Store == "Xbox"))
            {
                var n0 = NormName(o.Name); if (n0.Length > 0) installed.Add(n0);
                if (o.Aliases != null) foreach (var al in o.Aliases) { var n1 = NormName(al); if (n1.Length > 0) installed.Add(n1); }
            }
            if (installed.Count > 0 && !MyXboxList)
            {
                List<Game> mine; lock (lib.Lock) mine = lib.Games.Values.Where(g => installed.Contains(NormName(g.Name))).ToList();
                mine = mine.GroupBy(g => g.Id).Select(x => x.First()).ToList();
                if (mine.Count > 0)
                    await Dispatcher.InvokeAsync(() => { var xc = NewCollection("Xbox PC"); if (xc != null) { BulkAddToCollection(xc, mine); BuildColList(); BuildLibPlats(); RefreshLibrary(); } });
            }
        }
        catch (Exception ex) { LogAdd("Xbox PC : " + ex.Message); }
        try      // l'ancienne collection « Microsoft Store (PC) » devient « Xbox Game Pass »
        {
            var ms = colStore.Collections.FirstOrDefault(k => k.Name.Trim().Equals("Microsoft Store (PC)", StringComparison.OrdinalIgnoreCase));
            if (ms != null)
            {
                var gp = colStore.Collections.FirstOrDefault(k => k.Name.Trim().Equals("Xbox Game Pass", StringComparison.OrdinalIgnoreCase));
                if (gp == null) ms.Name = "Xbox Game Pass";
                else { BulkAddToCollection(gp, ms.Games.ToList()); colStore.Collections.Remove(ms); }
                colStore.Updated = Fr.Now; colStore.Save();
                await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); });
            }
        }
        catch (Exception ex) { LogAdd("Xbox Game Pass : " + ex.Message); }
        try      // la PSP n'est plus gérée : on retire sa collection (une seule fois, avec sauvegarde)
        {
            var pm = Path.Combine(Paths.Data, "psp_removed.ok");
            if (!File.Exists(pm))
            {
                var pc = colStore.Collections.Where(k => PlatformIcons.KeyOf(k.Name) == "psp").ToList();
                if (pc.Count > 0)
                {
                    BackupUserData();
                    foreach (var k in pc) colStore.Collections.Remove(k);
                    colStore.Updated = Fr.Now; colStore.Save();
                    await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); });
                    LogAdd($"PSP : {pc.Count} collection(s) retirée(s) (sauvegarde dans le dossier « sauvegardes »).");
                }
                File.WriteAllText(pm, DateTime.Now.ToString("s"));
            }
        }
        catch (Exception ex) { LogAdd("Retrait PSP : " + ex.Message); }

        if (!string.Equals(Environment.UserName, "maxim", StringComparison.OrdinalIgnoreCase))
        {
            await PurgePersonalListsAsync();          // chez quelqu'un d'autre : on retire les jeux PS1 / Wii / SNES venus des anciennes versions
            return;          // ces listes de jeux sont personnelles : jamais ajoutées chez quelqu'un d'autre
        }
        await ImportConsoleListAsync("ps1", "PS1", "7", "PlayStation", Ps1Titles);
        await ImportConsoleListAsync("wii", "Wii", "5", "Wii", WiiTitles);
        await ImportConsoleListAsync("snes", "SNES", "19", "Super Nintendo", SnesTitles);
    }

    /// <summary>Retire (une seule fois, avec sauvegarde) les jeux des listes personnelles PS1 / Wii / SNES des collections et de la bibliothèque d'un autre utilisateur.</summary>
    async Task PurgePersonalListsAsync()
    {
        try
        {
            var mark = Path.Combine(Paths.Data, "personal_lists_purged.ok");
            if (File.Exists(mark)) return;
            var names = Ps1Titles.Concat(WiiTitles).Concat(SnesTitles).Select(NormName).ToHashSet();
            var cols = colStore.Collections.Where(k => { var n = k.Name.Trim(); return n.Equals("PS1", StringComparison.OrdinalIgnoreCase) || n.Equals("Wii", StringComparison.OrdinalIgnoreCase) || n.Equals("SNES", StringComparison.OrdinalIgnoreCase); }).ToList();
            var ids = new HashSet<int>(); int removed = 0;
            if (cols.Count > 0)
            {
                BackupUserData();
                foreach (var c in cols)
                {
                    foreach (var g in c.Games.Where(g => names.Contains(NormName(g.Name))).ToList()) { ids.Add(g.Id); c.Games.Remove(g); removed++; }
                    if (c.Games.Count == 0) colStore.Collections.Remove(c);
                }
                colStore.Updated = Fr.Now; colStore.Save();
                // les jeux retirés qui ne sont plus dans aucune collection ni installés quittent aussi la bibliothèque
                lock (lib.Lock)
                    foreach (var id in ids)
                        if (lib.Games.TryGetValue(id.ToString(), out var lg) && lg.LaunchVisibility != System.Windows.Visibility.Visible && !colStore.Collections.Any(k => k.Games.Any(x => x.Id == id)))
                        { lib.Games.Remove(id.ToString()); if (!lib.Tombstones.Contains(id)) lib.Tombstones.Add(id); }
                lib.Save();
                await Dispatcher.InvokeAsync(() => { BuildColList(); BuildLibPlats(); RefreshLibrary(); });
                LogAdd($"Listes personnelles PS1/Wii/SNES : {removed} jeu(x) retiré(s) (sauvegarde dans le dossier « sauvegardes »).");
            }
            File.WriteAllText(mark, DateTime.Now.ToString("s"));
        }
        catch (Exception ex) { LogAdd("Listes personnelles : " + ex.Message); }
    }

    async Task ImportConsoleListAsync(string key, string colName, string igdbPlatform, string platName, string[] Ps1Titles)
    {
        try
        {
            var mark = Path.Combine(Paths.Data, key + (key == "wii" ? "_import2.ok" : "_import.ok"));
            if (File.Exists(mark) || !igdb.HasIgdb) return;
            LogAdd($"{colName} : remise de {Ps1Titles.Length} jeux dans la collection…");
            var games = new List<Game>();
            var gate = new SemaphoreSlim(3);
            var found = new Game[Ps1Titles.Length];
            await Task.WhenAll(Ps1Titles.Select(async (title, i) =>
            {
                await gate.WaitAsync();
                try
                {
                    var (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", igdbPlatform);
                    if (res.Count == 0) (res, _, _) = await igdb.SearchAsync(title, 1, "-added", "", "");
                    var n = NormName(title);
                    found[i] = res.FirstOrDefault(g => NormName(g.Name) == n) ?? res.FirstOrDefault();
                }
                catch (Exception ex) { LogAdd($"{colName} {title} : {ex.Message}"); }
                finally { gate.Release(); }
            }));
            for (int i = 0; i < Ps1Titles.Length; i++)
            {
                var g = found[i];
                if (g == null)
                {
                    var id = LocalId(Ps1Titles[i] + "|" + key);
                    g = new Game { Id = id, Name = Ps1Titles[i], Slug = "loc-" + Math.Abs(id), Platforms = new List<string> { platName } };
                }
                if (!games.Any(x => x.Id == g.Id)) games.Add(g);
            }
            await Dispatcher.InvokeAsync(() =>
            {
                var c = colStore.Collections.FirstOrDefault(k => PlatformIcons.KeyOf(k.Name) == key) ?? NewCollection(colName);
                if (c == null) return;
                BulkAddToCollection(c, games);
                foreach (var g in games) { ApplyLibStatus(g); if (string.IsNullOrEmpty(g.Status)) SetGameStatus(g, "owned"); }
                RefreshLibrary();
            });
            File.WriteAllText(mark, DateTime.Now.ToString("s"));
            LogAdd($"{colName} : {games.Count} jeux ajoutés.");
        }
        catch (Exception ex) { LogAdd(colName + " : " + ex.Message); }
    }
}
