using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Clic droit sur une jaquette : le menu est construit à l'ouverture, d'après le jeu (lancer, fiche, statut, collections, édition, liens web, retrait…).</summary>
    void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not Game g || fe.ContextMenu == null) return;
        try { BuildCardMenu(fe.ContextMenu, fe, g); } catch (Exception ex) { LogAdd("Menu jaquette : " + ex.Message); }
    }

    static MenuItem Mi(string header, RoutedEventHandler click = null, bool red = false)
    {
        var m = new MenuItem { Header = header };
        if (red) m.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xf8, 0x71, 0x71));
        if (click != null) m.Click += click;
        return m;
    }

    void BuildCardMenu(ContextMenu cm, FrameworkElement fe, Game g)
    {
        cm.Items.Clear();
        bool inLib; lock (lib.Lock) inLib = lib.Games.ContainsKey(g.Id.ToString());
        if (bibGames.Contains(g))
        {
            int nsel = SelectedGames().Count;
            if (g.Selected && nsel >= 2) cm.Items.Add(Mi("🧩  Fusionner les " + nsel + " jeux sélectionnés…", (_, _) => MergeSelected()));
            cm.Items.Add(Mi(g.Selected ? "☑  Désélectionner ce jeu" : "☐  Sélectionner ce jeu (Ctrl + clic)", (_, _) => ToggleSelect(g)));
            if (nsel > 0) cm.Items.Add(Mi("✖  Annuler la sélection", (_, _) => ClearSelection()));
            cm.Items.Add(new Separator());
        }
        if (g.LaunchVisibility == Visibility.Visible) cm.Items.Add(Mi("▶  Jouer", (_, _) => LaunchGame(g)));
        cm.Items.Add(Mi("📖  Ouvrir la fiche", CardMenu_Open));
        cm.Items.Add(Mi("✏  Éditer les métadonnées…", (_, _) => { try { new EditMetaWindow(this, this, g, "", m => SaveMeta(g, m, null, false)).ShowDialog(); } catch (Exception ex) { LogAdd("Éditer : " + ex.Message); } }));
        var pic = Mi("🖼  Changer la jaquette");
        pic.Items.Add(Mi("SteamGridDB…", (_, _) => { var w = new SgdbPickerWindow(this, this, g.Name); if (w.ShowDialog() == true && !string.IsNullOrEmpty(w.Picked)) SetCustomCover(g, w.Picked); }));
        pic.Items.Add(Mi("Chercher sur le web…", (_, _) => { var w = new ImageSearchWindow(this, g.Name); if (w.ShowDialog() == true && !string.IsNullOrEmpty(w.Picked)) SetCustomCover(g, w.Picked); }));
        cm.Items.Add(pic);
        cm.Items.Add(Mi("🔄  Actualiser les infos et la jaquette", (_, _) => RefreshGameInfo(g)));
        cm.Items.Add(Mi("🏆  Voir les succès", (_, _) => ShowAchOf(g)));
        try { if (RaPlatformOf(g) != null) cm.Items.Add(Mi("🔎  Compatible RetroAchievements ?", (_, _) => _ = RaCheckAsync(g))); } catch { }
        if (g.LaunchVisibility == Visibility.Visible) cm.Items.Add(Mi("📂  Ouvrir le dossier du jeu", (_, _) => OpenGameFolder(g)));
        cm.Items.Add(new Separator());

        if (inLib)
        {
            var st = Mi("🏷  Statut");
            foreach (var (key, label, _) in Statuts.All.Where(s => s.Key != "toplay"))
            {
                var k = key; var it = Mi(label, (_, _) => SetGameStatus(g, k)); it.IsCheckable = false;
                if (g.Status == key) it.Header = "✔  " + label;
                st.Items.Add(it);
            }
            var wish = Mi(g.Status == "toplay" ? "✔  Liste de souhaits" : "Liste de souhaits", (_, _) => SetGameStatus(g, "toplay"));
            st.Items.Add(new Separator()); st.Items.Add(wish);
            cm.Items.Add(st);
        }

        var cols = Mi("📚  Collections");
        var mine = colStore.Collections.Where(z => z.Games.Any(x => x.Id == g.Id)).ToList();
        foreach (var c in colStore.Collections.OrderBy(z => z.Name).Take(40))
        {
            var cc = c; bool has = mine.Contains(c);
            cols.Items.Add(Mi((has ? "✔  " : "＋  ") + c.Name, (_, _) =>
            {
                if (has) { cc.Games.RemoveAll(x => x.Id == g.Id); colStore.Save(); BuildColList(); platKeyMap = null; SetStatus("« " + g.Name + " » retiré de « " + cc.Name + " »."); }
                else { BulkAddToCollection(cc, new[] { g }); SetStatus("« " + g.Name + " » ajouté à « " + cc.Name + " »."); }
                RefreshLibrary();
            }));
        }
        if (cols.Items.Count == 0) cols.IsEnabled = false;
        cm.Items.Add(cols);

        var web = Mi("🌐  Chercher sur le web");
        string q = Uri.EscapeDataString(g.Name);
        if (g.SteamApp > 0) web.Items.Add(Mi("Page Steam", (_, _) => OpenUrl("https://store.steampowered.com/app/" + g.SteamApp)));
        web.Items.Add(Mi("IGDB", (_, _) => OpenUrl("https://www.igdb.com/search?type=1&q=" + q)));
        web.Items.Add(Mi("HowLongToBeat", (_, _) => OpenUrl("https://howlongtobeat.com/?q=" + q)));
        web.Items.Add(Mi("PCGamingWiki", (_, _) => OpenUrl("https://www.pcgamingwiki.com/w/index.php?search=" + q)));
        web.Items.Add(Mi("Bande-annonce (YouTube)", (_, _) => OpenUrl("https://www.youtube.com/results?search_query=" + q + "+trailer")));
        cm.Items.Add(web);
        cm.Items.Add(Mi("📋  Copier le nom", (_, _) => { try { Clipboard.SetText(g.Name); SetStatus("Nom copié : " + g.Name); } catch { } }));

        bool indie = (g.Platforms ?? new()).Concat(g.PlatKeys ?? new()).Any(p => (p ?? "").Contains("indiegala", StringComparison.OrdinalIgnoreCase));
        if (indie)
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("⬇  Télécharger sur IndieGala", CardMenu_IndieDownload));
            cm.Items.Add(Mi("🔄  IndieGala : vérifier / mettre à jour", CardMenu_IgVerify));
        }
        cm.Items.Add(new Separator());
        cm.Items.Add(Mi(g.Hidden ? "👁  Réafficher ce jeu" : "🙈  Masquer ce jeu", CardMenu_Hide));
        cm.Items.Add(Mi("🚫  Exclure (retirer et ne plus réimporter)", CardMenu_Exclude));
        cm.Items.Add(Mi("Retirer de ma bibliothèque", CardMenu_Remove, true));
    }

    void SetCustomCover(Game g, string url)
    {
        var cur = MetaOverrides.Get(g.Id);
        SaveMeta(g, new MetaEdit { Name = cur?.Name, Released = cur?.Released, Genres = cur?.Genres, Platforms = cur?.Platforms, Description = cur?.Description, Target = cur?.Target, Image = url }, null, false);
    }

    /// <summary>Relit la jaquette et les infos : vide les copies en cache du jeu et oublie les fiches web gardées en mémoire.</summary>
    void RefreshGameInfo(Game g)
    {
        try { MetaSources.Forget(g.Name); } catch { }
        foreach (var suffix in new[] { "", ".land", ".lite", ".nopt" })
            try { System.IO.File.Delete(System.IO.Path.Combine(Paths.Cache, $"{g.Id}{suffix}.jpg")); } catch { }
        var copies = new List<Game> { g };
        lock (lib.Lock) { if (lib.Games.TryGetValue(g.Id.ToString(), out var le)) copies.Add(le); }
        copies.AddRange(bibGames.Concat(colGames).Concat(decGames).Concat(calGames).Where(x => x.Id == g.Id));
        foreach (var x in copies.Distinct()) { x.Cover = null; x.Landscape = null; x.CoverChecked = false; }
        StartCover(g, CancellationToken.None);
        try { bigWin?.CoverChanged(g.Id); } catch { }
        SetStatus("🔄 « " + g.Name + " » : jaquette et infos relues.");
    }

    void ShowAchOf(Game g)
    {
        var k = NormName(g.Name);
        AchGame a = null;
        try { a = achStore.AllGames.Where(x => NormName(x.Name) == k).OrderByDescending(x => x.Total).FirstOrDefault(); } catch { }
        try { a ??= XboxPcAchGame(g); } catch { }
        try { a ??= RaEmuGame(g); } catch { }
        if (a == null) { SetStatus("Aucun succès connu pour « " + g.Name + " »."); return; }
        new AchGridWindow(this, this, a).Show();
    }

    /// <summary>Libellé « RetroAchievements · console » si la plateforme du jeu est couverte par RetroAchievements, sinon null.</summary>
    string RaPlatformOf(Game g)
    {
        var d = RaEmuGame(g)?.Detail; if (d != null) return d;
        foreach (var p in g.Platforms ?? new()) if (AchSources.RaConsoleId(p) > 0) return "RetroAchievements · " + p;
        return null;
    }

    /// <summary>Interroge RetroAchievements : le jeu a-t-il une liste de succès ? Réponse dans une boîte de dialogue.</summary>
    async Task RaCheckAsync(Game g)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.RaUser) || string.IsNullOrWhiteSpace(cfg.RaKey))
            { MessageBox.Show(this, "Renseigne ton compte et ta clé RetroAchievements dans Paramètres pour tester la compatibilité.", "RetroAchievements", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var detail = RaPlatformOf(g);
            if (detail == null) { MessageBox.Show(this, "RetroAchievements ne couvre pas la plateforme de « " + g.Name + " ».", "RetroAchievements", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            SetStatus("RetroAchievements : recherche de « " + g.Name + " »…");
            var (raId, raNames) = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", Name = g.Name, Detail = detail });
            var items = raId > 0 ? await Sources.GetAsync(new AchGame { Source = "ra", Name = g.Name, Detail = detail, AppId = raId }) : null;
            SetStatus("");
            var cons = detail.Replace("RetroAchievements · ", "");
            if (items != null && items.Count > 0)
            {
                var rx = new System.Text.RegularExpressions.Regex(@"\b(USA|Europe|Japan|World|France|Germany|Spain|Italy|Korea|Australia|Asia|Brazil|UK|Netherlands|Sweden|Russia)\b");
                var regs = raNames.SelectMany(n => rx.Matches(n).Select(m => m.Value)).Distinct().ToList();
                string mine = null;
                try { var ep = EmuEntryOf(g)?.Path; if (!string.IsNullOrEmpty(ep)) mine = rx.Matches(System.IO.Path.GetFileName(ep)).Select(m => m.Value).FirstOrDefault(); } catch { }
                var msg = "✔ « " + g.Name + " » est compatible RetroAchievements.\n\n" + items.Count + " succès trouvés (" + cons + ").\n\n";
                msg += regs.Count > 0 ? "Versions reconnues : " + string.Join(", ", regs) + " (" + raNames.Count + " fichier(s) de référence).\n" : "Les noms des versions reconnues ne précisent pas la région (" + raNames.Count + " fichier(s) de référence).\n";
                if (Sources.RaPatches.Count > 0)
                {
                    msg += "\n🩹 Versions qui demandent un patch (traduction, musique…) :\n" + string.Join("\n", Sources.RaPatches.Take(6).Select(p => "   • " + p)) + "\n(à appliquer sur la ROM d'origine ; le correctif est sur retroachievements.org/game/" + raId + "/hashes)\n";
                    try { var ep2 = EmuEntryOf(g)?.Path; if (!string.IsNullOrEmpty(ep2) && System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(ep2), @"\((Fr|French|Hack|Patched|Translated)[^)]*\)|\[T[+-]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) msg += "Ta ROM semble déjà patchée (« " + System.IO.Path.GetFileName(ep2) + " ») : vérifie qu'elle a bien aussi le correctif de compatibilité.\n"; } catch { }
                }
                if (mine != null && regs.Count > 0) msg += "\nTa version (« " + mine + " ») : " + (regs.Contains(mine) || regs.Contains("World") ? "elle devrait être reconnue." : "pas dans la liste : elle risque de ne pas être reconnue. Une ROM USA est le plus sûr.");
                else msg += "\nRetroAchievements reconnaît une version précise du jeu (par son empreinte) : une ROM d'une autre région, ou modifiée, peut ne pas fonctionner.";
                MessageBox.Show(this, msg, "RetroAchievements", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
                MessageBox.Show(this, "✘ Aucune liste de succès RetroAchievements trouvée pour « " + g.Name + " » (" + cons + ").\n\nCauses possibles : le jeu n'a pas de succès, son titre est écrit autrement dans RetroAchievements, ou (PS1, PS2) seule la version USA est reconnue. Vérifie sur retroachievements.org.", "RetroAchievements", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { SetStatus(""); LogAdd("RetroAchievements : " + ex.Message); MessageBox.Show(this, "Vérification impossible : " + ex.Message, "RetroAchievements", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void OpenGameFolder(Game g)
    {
        string dir = null;
        try
        {
            foreach (var o in g.ExtraLaunch ?? new())
            {
                var t = (o.Target ?? "").Trim().Trim('"');
                if (t.Length > 3 && System.IO.File.Exists(t)) { dir = System.IO.Path.GetDirectoryName(t); break; }
                if (t.Length > 3 && System.IO.Directory.Exists(t)) { dir = t; break; }
            }
            if (dir == null && g.SteamLaunchId > 0) dir = SteamGameDir(g.SteamLaunchId);
        }
        catch { }
        if (dir == null || !System.IO.Directory.Exists(dir)) { SetStatus("Dossier introuvable pour « " + g.Name + " »."); return; }
        try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); } catch (Exception ex) { SetStatus("✖ " + ex.Message); }
    }

    static string SteamGameDir(int app)
    {
        var steam = SteamLocal.SteamPath();
        var libs = new List<string> { System.IO.Path.Combine(steam, "steamapps") };
        var vdf = System.IO.Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (System.IO.File.Exists(vdf))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(System.IO.Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
        foreach (var l in libs)
        {
            var acf = System.IO.Path.Combine(l, "appmanifest_" + app + ".acf");
            if (!System.IO.File.Exists(acf)) continue;
            var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"");
            if (m.Success) return System.IO.Path.Combine(l, "common", m.Groups[1].Value);
        }
        return null;
    }
}
