using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Badge de la fiche jeu : patch disponible (RetroAchievements, jeux rétro), DLC et extensions (IGDB).</summary>
public partial class MainWindow
{
    readonly Dictionary<int, (string Text, string Tip, string Links)> extrasMem = new();
    readonly Dictionary<int, string> dlcMem = new();          // DLC Steam du jeu : une ligne par DLC (identifiant, nom, prix, réduction), séparés par une tabulation

    /// <summary>Texte du badge et sa bulle d'aide ; (null, null) si rien à signaler.</summary>
    class ExtraRec { public string Text { get; set; } public string Tip { get; set; } public string Links { get; set; } public string Dlc { get; set; } public long At { get; set; } }
    static readonly SemaphoreSlim extrasGate = new(2);
    Dictionary<string, ExtraRec> extrasDisk;
    static string ExtrasFile => Path.Combine(Paths.Data, "badges_jeux.json");

    static readonly System.Text.RegularExpressions.Regex WheelGameRx = new(@"assetto corsa|automobilista|iracing|rfactor|le mans ultimate|beamng|richard burns|live for speed|wrc|dirt rally|dirt 4|f1 (2\d|manager)|^f1 2|project cars|forza|the crew|need for speed|gran turismo|euro truck|american truck|truck simulator|test drive unlimited|burnout|grid|race driver|raceroom|gt legends|gtr|simbin|wreckfest|flatout|trackmania|nascar|motogp|ride \d|ets2|ats$|city car driving|farming simulator", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Jeux de course connus pour bien marcher avec un volant. Tu peux en ajouter dans volant_jeux.txt du dossier de données : un nom (ou un morceau de nom) par ligne.</summary>
    static bool IsWheelGame(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        if (WheelGameRx.IsMatch(title)) return true;
        try
        {
            var f = System.IO.Path.Combine(Paths.Data, "volant_jeux.txt");
            if (System.IO.File.Exists(f)) foreach (var l in System.IO.File.ReadAllLines(f)) { var s = l.Trim(); if (s.Length > 2 && !s.StartsWith("#") && title.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true; }
        }
        catch { }
        return false;
    }

    const string ExtrasKeyVer = "v21|";

    /// <summary>Pastilles déjà connues d'un jeu (mémoire ou disque), sans aucune requête réseau. Renvoie false si le jeu n'a pas encore été analysé.</summary>
    internal bool ExtrasCache(Game g, out string text)
    {
        text = null;
        lock (extrasMem)
        {
            if (extrasMem.TryGetValue(g.Id, out var m)) { text = m.Text; return true; }
            try { extrasDisk ??= Json.Read<Dictionary<string, ExtraRec>>(ExtrasFile) ?? new(); } catch { extrasDisk = new(); }
            if (extrasDisk.TryGetValue(ExtrasKeyVer + NormName(g.Name), out var rec)) { text = rec.Text; return true; }
        }
        return false;
    }

    /// <summary>Lecture du cache sur disque (7 jours) ; sinon recherche en arrière-plan, deux à la fois, sans jamais toucher à l'interface.</summary>
    internal async Task<(string Text, string Tip, string Links)> ExtrasBadgeRawAsync(Game g)
    {
        lock (extrasMem) if (extrasMem.TryGetValue(g.Id, out var m)) return m;
        string key = ExtrasKeyVer + NormName(g.Name);
        lock (extrasMem)
        {
            try { extrasDisk ??= Json.Read<Dictionary<string, ExtraRec>>(ExtrasFile) ?? new(); } catch { extrasDisk = new(); }
            if (extrasDisk.TryGetValue(key, out var rec) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - rec.At < (rec.Text == null ? 86400 : 7 * 86400) && (rec.Text == null || (rec.Links != null && !rec.Links.Contains("IGDB : fiche")))) { var r0 = (rec.Text, rec.Tip, rec.Links); extrasMem[g.Id] = r0; dlcMem[g.Id] = rec.Dlc ?? ""; return r0; }
        }
        await extrasGate.WaitAsync();
        try
        {
            var res = await Task.Run(() => ExtrasComputeAsync(g));
            Dictionary<string, ExtraRec> snap;
            lock (extrasMem) { extrasDisk[key] = new ExtraRec { Text = res.Text, Tip = res.Tip, Links = res.Links, Dlc = dlcMem.TryGetValue(g.Id, out var dl0) ? dl0 : "", At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }; snap = new Dictionary<string, ExtraRec>(extrasDisk); }
            _ = Task.Run(() => { try { Json.Write(ExtrasFile, snap); } catch { } });
            return res;
        }
        finally { extrasGate.Release(); }
    }

    async Task<(string Text, string Tip, string Links)> ExtrasComputeAsync(Game g)
    {
        var parts = new List<string>(); var tips = new List<string>(); var links = new List<string>(); string frLang = null;
        if (IsGunGame(g.Name)) { parts.Add("🔫 Pistolet Sinden"); tips.Add("Pistolet : jeu de tir compatible avec le Sinden."); }
        try { var sto = StoresOf(g); if (sto.Count >= 2) { parts.Add("🛒 Aussi sur " + string.Join(", ", sto)); tips.Add("Ce jeu est dans plusieurs de tes boutiques : " + string.Join(", ", sto) + "."); } } catch { }
        if (IsWheelGame(g.Name)) { parts.Add("🏎 Volant G923"); tips.Add("Volant : jeu de course compatible avec un volant (G923)."); }
        try
        {
            string ra = RaPlatformOf(g);
            if (ra != null && !string.IsNullOrWhiteSpace(cfg.RaUser) && !string.IsNullOrWhiteSpace(cfg.RaKey))
            {
                var (raId, _) = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", Name = g.Name, Detail = ra });
                var pl = Sources.RaPatches.ToList();
                if (raId > 0 && pl.Count > 0)
                {
                    bool fr = pl.Any(p => System.Text.RegularExpressions.Regex.IsMatch(p, @"\((Fr|French)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                    parts.Add("🩹 " + (fr ? "Patch FR / " : "Patch ") + "disponible" + (pl.Count > 1 ? " (" + pl.Count + ")" : ""));
                    links.Add("🩹  Patchs sur RetroAchievements\thttps://retroachievements.org/game/" + raId + "/hashes");
                    tips.Add("Versions qui demandent un patch (RetroAchievements) :\n" + string.Join("\n", pl.Take(6).Select(p => "• " + p)));
                }
            }
        }
        catch { }
        try
        {
            if (Igdb.HasIgdb)
            {
                var e = await Igdb.ExtrasAsync(g.Id);
                if (e != null)
                {
                    if (e.Value.Dlc > 0) { parts.Add("🧩 " + e.Value.Dlc + " DLC"); }
                    if (e.Value.Exp > 0) { parts.Add("➕ " + e.Value.Exp + (e.Value.Exp > 1 ? " extensions" : " extension")); }
                    if (e.Value.Other > 0) { parts.Add("🔁 remaster / remake"); }
                    if (e.Value.Dlc > 0) links.Add("Chercher les DLC sur Steam\thttps://store.steampowered.com/search/?category1=21&term=" + Uri.EscapeDataString(g.Name));
                    if (e.Value.Names.Count > 0) tips.Add("Contenus liés (IGDB) :\n" + string.Join("\n", e.Value.Names.Take(8).Select(n => "• " + n)));
                }
            }
        }
        catch { }
        try
        {
            var (sapp, sd, workshop, langs, ctrl) = await SteamDlcAsync(g);
            if (sapp > 0)
            {
                bool sp = (ctrl ?? "").Contains("|split"); string cs = (ctrl ?? "").Split('|')[0]; bool CF(string f) => (ctrl ?? "").Contains("|" + f);
                if (cs == "full") { parts.Add("🕹 Manette : prise en charge complète"); tips.Add("Manette : le jeu se joue entièrement à la manette (Xbox directement ; PlayStation, Switch et autres via Steam Input)."); }
                else if (cs == "partial") { parts.Add("🕹 Manette : partielle"); tips.Add("Manette : prise en charge partielle. Certains menus demandent le clavier et la souris."); }
                else parts.Add("🕹 Pas de manette annoncée");
                if (CF("solo")) parts.Add("👤 Solo");
                if (CF("multi")) parts.Add("🌍 Multijoueur en ligne");
                if (CF("mmo") || (CF("multi") && !CF("solo"))) parts.Add("📡 En ligne obligatoire");
                if (sp) parts.Add("👥 Écran partagé");
                if (CF("cloud")) parts.Add("☁ Sauvegardes Steam Cloud");
                if (CF("family")) parts.Add("👪 Partage familial");
                try
                {
                    var rj = JsonNode.Parse(await freeHttp.GetStringAsync($"https://store.steampowered.com/appreviews/{sapp}?json=1&language=all&purchase_type=all&num_per_page=0&l=french"));
                    var qs = rj?["query_summary"]; int tot = qs?["total_reviews"]?.GetValue<int>() ?? 0; string rd0 = qs?["review_score_desc"]?.ToString();
                    if (tot >= 10 && !string.IsNullOrWhiteSpace(rd0) && !rd0.StartsWith("No user", StringComparison.OrdinalIgnoreCase)) parts.Insert(0, "⭐ Évaluations Steam : " + rd0.ToLowerInvariant());
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(langs))
            {
                foreach (var seg in langs.Split(new[] { "<br>" }, StringSplitOptions.None)[0].Split(','))
                {
                    var nm0 = System.Text.RegularExpressions.Regex.Replace(seg, "<[^>]+>", "").Replace("*", "").Trim();
                    if (nm0.Equals("Français", StringComparison.OrdinalIgnoreCase) || nm0.Equals("French", StringComparison.OrdinalIgnoreCase)) { frLang = seg.Contains("<strong>*</strong>") ? "🇫🇷 Français (interface + voix)" : "🇫🇷 Français (textes)"; break; }
                }
                parts.Add(frLang ?? "🌐 Pas de français");
            }
            if (workshop)
            {
                parts.Add("🛠 Mods");
                links.Add("🛠  Mods : Steam Workshop\thttps://steamcommunity.com/app/" + sapp + "/workshop/");
                links.Add("Mods : Nexus Mods\thttps://www.nexusmods.com/search?keywords=" + Uri.EscapeDataString(g.Name));
                links.Add("Mods : ModDB\thttps://www.moddb.com/search?q=" + Uri.EscapeDataString(g.Name));
            }
            if (sd != null && sd.Count > 0)
            {
                int promo = sd.Count(x => x.Disc > 0);
                string dlcTxt = "🧩 " + sd.Count + " DLC" + (promo == sd.Count ? " (tous en promo)" : promo > 0 ? " (" + promo + " en promo)" : "");
                int di = parts.FindIndex(p => p.StartsWith("🧩"));
                if (di >= 0) parts[di] = dlcTxt; else parts.Add(dlcTxt);
                lock (extrasMem) dlcMem[g.Id] = string.Join("\n", sd.Select(x => x.Id + "\t" + x.Name.Replace('\t', ' ') + "\t" + x.Price + "\t" + x.Disc));
                links.RemoveAll(l => l.StartsWith("Chercher les DLC"));
                links.Add("Voir les DLC sur Steam\thttps://store.steampowered.com/dlc/" + sapp + "/");
            }
        }
        catch { }
        try
        {
            // jeux hors Steam (ou que Steam n'a pas renseignés) : modes de jeu et français d'après IGDB
            if (Igdb.HasIgdb && !parts.Any(p => p.StartsWith("👤") || p.StartsWith("🇫🇷") || p.StartsWith("🌐 Pas")))
            {
                var md = await Igdb.ModesAsync(g.Id);
                if (md != null)
                {
                    var mv = md.Value; var add = new List<string>();
                    if (mv.Fr == 3) add.Add("🇫🇷 Français (interface + voix)"); else if (mv.Fr == 2) add.Add("🇫🇷 Français (textes)"); else if (mv.Fr == 1) add.Add("🌐 Pas de français");
                    if (mv.Solo) add.Add("👤 Solo");
                    if (mv.Multi) add.Add("🌍 Multijoueur en ligne");
                    if (mv.Multi && !mv.Solo) add.Add("📡 En ligne obligatoire");
                    if (mv.Split && !parts.Any(p => p.StartsWith("👥"))) add.Add("👥 Écran partagé");
                    parts.AddRange(add);
                }
            }
        }
        catch { }
        try
        {
            if (Igdb.HasIgdb)
            {
                var tb = await Igdb.TimeToBeatAsync(g.Id);
                if (tb != null)
                {
                    int sec = tb.Value.Normal > 0 ? tb.Value.Normal : tb.Value.Fast;
                    if (sec > 0 && sec <= 1440000)
                    {
                        double h = sec / 3600.0; string cat = h < 10 ? "court" : h < 30 ? "moyen" : "long";
                        parts.Add("⏱ ~" + (Math.Round(h * 2) / 2).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " h pour finir (" + cat + ")");
                    }
                }
            }
        }
        catch { }
        string[] order = { "📡", "🇫🇷", "🌐", "🕹", "👤", "🌍", "👥", "⭐", "⏱", "🧩", "➕", "🔁", "🩹", "🛠", "🔫", "🏎", "☁", "👪", "🛒" };
        int Rank(string p) { for (int i = 0; i < order.Length; i++) if (p.StartsWith(order[i])) return i; return order.Length; }
        parts = parts.Select((p, i) => (p, i)).OrderBy(x => Rank(x.p)).ThenBy(x => x.i).Select(x => x.p).ToList();
        var res = parts.Count == 0 ? ((string)null, (string)null, (string)null) : (string.Join("  ·  ", parts), string.Join("\n\n", tips), string.Join("\n", links));
        lock (extrasMem) extrasMem[g.Id] = res;
        return res;
    }

    sealed class DlcRow { public int Id; public string Name, Price; public int Disc; }
    HashSet<int> ownedDlc;
    static string OwnedDlcFile => Path.Combine(Paths.Data, "dlc_possedes.json");

    bool DlcOwned(int id) { lock (extrasMem) { try { ownedDlc ??= new HashSet<int>(Json.Read<List<int>>(OwnedDlcFile) ?? new()); } catch { ownedDlc = new(); } return ownedDlc.Contains(id); } }

    /// <summary>Marque ou démarque un DLC comme possédé (choix gardé dans dlc_possedes.json) ; renvoie le nouvel état.</summary>
    bool DlcToggle(int id)
    {
        bool now; List<int> snap;
        lock (extrasMem) { DlcOwned(id); if (!ownedDlc.Remove(id)) ownedDlc.Add(id); now = ownedDlc.Contains(id); snap = ownedDlc.ToList(); }
        _ = Task.Run(() => { try { Json.Write(OwnedDlcFile, snap); } catch { } });
        return now;
    }

    List<DlcRow> DlcRows(Game g)
    {
        var res = new List<DlcRow>(); string s;
        lock (extrasMem) dlcMem.TryGetValue(g.Id, out s);
        foreach (var ln in (s ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = ln.Split('\t'); if (f.Length < 4 || !int.TryParse(f[0], out var id)) continue;
            int.TryParse(f[3], out var d); res.Add(new DlcRow { Id = id, Name = f[1], Price = f[2], Disc = d });
        }
        return res;
    }

    /// <summary>Liste des DLC Steam du jeu avec leur prix ; un clic (ou A à la manette) marque le DLC comme possédé. Null s'il n'y en a aucun.</summary>
    internal StackPanel BuildDlcList(Game g, double size, Action<FrameworkElement> register)
    {
        var rows = DlcRows(g); if (rows.Count == 0) return null;
        var box = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        var head = new TextBlock { FontSize = size - 1, Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xB0, 0xC4)), Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        void Count() { int n = rows.Count(r => DlcOwned(r.Id)); head.Text = "DLC Steam · " + n + " / " + rows.Count + " possédé" + (n > 1 ? "s" : "") + "  (clique sur un DLC pour le marquer comme possédé)"; }
        Count(); box.Children.Add(head);
        foreach (var r in rows)
        {
            var row = r;
            var tb = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 3), Cursor = System.Windows.Input.Cursors.Hand, Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), BorderThickness = new Thickness(1), Child = tb };
            void Paint()
            {
                bool own = DlcOwned(row.Id);
                string price = string.IsNullOrEmpty(row.Price) ? "" : "  —  " + row.Price + (row.Disc > 0 ? "  (−" + row.Disc + " %)" : "");
                tb.Text = (own ? "✔  " : "☐  ") + row.Name + (own ? "" : price);
                var c = own ? Color.FromRgb(0x7B, 0xD8, 0x8F) : row.Disc > 0 ? Color.FromRgb(0xFF, 0x6B, 0x6B) : Colors.White;
                tb.Foreground = new SolidColorBrush(c);
                b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, c.R, c.G, c.B));
            }
            Paint();
            b.MouseLeftButtonUp += (_, _) => { DlcToggle(row.Id); Paint(); Count(); };
            box.Children.Add(b); register?.Invoke(b);
        }
        return box;
    }

    /// <summary>Compatibilité Steam Deck et dernière actualité publiée sur Steam.</summary>
    async Task SteamExtrasAsync(int app, List<string> parts, List<string> tips)
    {
        await steamGate.WaitAsync();
        try
        {
            try
            {
                var dj = JsonNode.Parse(await freeHttp.GetStringAsync($"https://store.steampowered.com/saleaction/ajaxgetdeckappcompatibilityreport?nAppID={app}"));
                int cat = dj?["results"]?["resolved_category"]?.GetValue<int>() ?? 0;
                string lab = cat == 3 ? "Vérifié" : cat == 2 ? "Jouable" : cat == 1 ? "Non pris en charge" : null;
                if (lab != null) { parts.Add("🎮 Steam Deck : " + lab); tips.Add("Compatibilité Steam Deck : " + lab + "."); }
            }
            catch { }
            await Task.Delay(250);
            try
            {
                var nj = JsonNode.Parse(await freeHttp.GetStringAsync($"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={app}&count=3&maxlength=1"));
                var it = (nj?["appnews"]?["newsitems"] as JsonArray)?.FirstOrDefault();
                if (it != null)
                {
                    var dt = DateTimeOffset.FromUnixTimeSeconds(it["date"]?.GetValue<long>() ?? 0).LocalDateTime;
                    int days = (int)(DateTime.Now - dt).TotalDays;
                    parts.Add("🔄 Actu il y a " + (days < 1 ? "moins d'un jour" : days < 60 ? days + " j" : days < 700 ? days / 30 + " mois" : days / 365 + " ans"));
                    tips.Add("Dernière actualité Steam (" + dt.ToString("dd/MM/yyyy") + ") : " + it["title"]);
                }
            }
            catch { }
        }
        finally { steamGate.Release(); }
    }

    static readonly SemaphoreSlim steamGate = new(1);

    /// <summary>DLC du jeu sur la boutique Steam avec leur prix en France (nom, prix, réduction) ; (0, null) si le jeu n'est pas sur Steam. La possession d'un DLC n'est pas lisible par l'API publique de Steam : elle n'est donc pas indiquée.</summary>
    async Task<(int App, List<(int Id, string Name, string Price, int Disc)> List, bool Workshop, string Langs, string Ctrl)> SteamDlcAsync(Game g)
    {
        int app = g.SteamApp;
        if (app <= 0 && Igdb.HasIgdb) app = await Igdb.SteamAppIdAsync(g.Id) ?? 0;
        if (app <= 0) return (0, null, false, null, null);
        await steamGate.WaitAsync();
        try
        {
            var j = JsonNode.Parse(await freeHttp.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={app}&filters=basic,categories&cc=fr&l=french"));
            bool workshop = false; bool split = false; var flags = "";
            string langs = j?[app.ToString()]?["data"]?["supported_languages"]?.ToString();
            try { foreach (var cat in j?[app.ToString()]?["data"]?["categories"] as JsonArray ?? new JsonArray()) { int cid = cat?["id"]?.GetValue<int>() ?? 0; if (cid == 30) workshop = true; if (cid == 24 || cid == 39) split = true; if (cid == 2) flags += "|solo"; if (cid == 36 || cid == 38 || cid == 20) flags += "|multi"; if (cid == 20) flags += "|mmo"; if (cid == 23) flags += "|cloud"; if (cid == 62) flags += "|family"; } } catch { }
            string ctrl = j?[app.ToString()]?["data"]?["controller_support"]?.ToString();
            if (split) ctrl = (ctrl ?? "") + "|split";
            ctrl = (ctrl ?? "") + flags;
            var dl = j?[app.ToString()]?["data"]?["dlc"] as JsonArray;
            if (dl == null || dl.Count == 0) return (app, new(), workshop, langs, ctrl);
            var ids = dl.Select(x => { try { return x.GetValue<int>(); } catch { return 0; } }).Where(x => x > 0).Take(15).ToList();
            var prices = new Dictionary<int, (string P, int D)>();
            try
            {
                var pj = JsonNode.Parse(await freeHttp.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={string.Join(",", ids)}&filters=price_overview&cc=fr"));
                foreach (var id in ids)
                {
                    var po = pj?[id.ToString()]?["data"]?["price_overview"];
                    if (po != null) prices[id] = (po["final_formatted"]?.ToString() ?? "", (int)(po["discount_percent"]?.GetValue<int>() ?? 0));
                }
            }
            catch { }
            var res = new List<(int Id, string Name, string Price, int Disc)>();
            foreach (var id in ids)
            {
                string nm = null;
                try
                {
                    var nj = JsonNode.Parse(await freeHttp.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={id}&filters=basic&cc=fr&l=french"));
                    nm = nj?[id.ToString()]?["data"]?["name"]?.ToString();
                }
                catch { }
                await Task.Delay(250);
                if (string.IsNullOrWhiteSpace(nm)) continue;
                prices.TryGetValue(id, out var pr);
                res.Add((id, nm, string.IsNullOrEmpty(pr.P) ? "gratuit ou non vendu seul" : pr.P, pr.D));
            }
            return (app, res, workshop, langs, ctrl);
        }
        catch { return (0, null, false, null, null); }
        finally { steamGate.Release(); }
    }

    /// <summary>Action de chaque pastille cliquable : patch (page RetroAchievements), mods (Steam Workshop), DLC / extensions (fenêtre avec la liste).</summary>
    internal Func<string, Action> ExtrasClicks(Game g, string tip, string links)
    {
        string L(Func<string, bool> f)
        {
            foreach (var ln in (links ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var kv = ln.Split('\t'); if (kv.Length >= 2 && f(kv[0])) return kv[1]; }
            return null;
        }
        return part =>
        {
            if (part.StartsWith("🩹")) { var u = L(l => l.StartsWith("🩹")); return u == null ? null : () => OpenUrl(u); }
            if (part.StartsWith("🛠")) { var u = L(l => l.Contains("Workshop")); return u == null ? null : () => OpenUrl(u); }
            if (part.StartsWith("🧩") || part.StartsWith("➕") || part.StartsWith("🔁") || part.StartsWith("🔥")) return () => ShowExtrasWindow(g, tip, links);
            return null;
        };
    }

    /// <summary>Fenêtre « DLC et extensions » : DLC Steam avec prix (clic = possédé), contenus liés d'IGDB et lien vers la boutique.</summary>
    void ShowExtrasWindow(Game g, string tip, string links)
    {
        try
        {
            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(new TextBlock { Text = "DLC et extensions : " + g.Name, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            var dl = BuildDlcList(g, 14, null); if (dl != null) root.Children.Add(dl);
            var rel = (tip ?? "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x => x.StartsWith("Contenus liés"));
            if (rel != null) root.Children.Add(new TextBlock { Text = rel, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xB0, 0xC4)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            var bar = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (var ln in (links ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = ln.Split('\t'); if (kv.Length < 2 || !(kv[0].Contains("DLC") || kv[0].Contains("Workshop") || kv[0].Contains("Nexus") || kv[0].Contains("ModDB"))) continue; var url = kv[1];
                var b = new Button { Content = kv[0], Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 6) };
                b.Click += (_, _) => OpenUrl(url); bar.Children.Add(b);
            }
            if (bar.Children.Count > 0) root.Children.Add(bar);
            var w = new Window { Title = "DLC et extensions", Width = 620, Height = 560, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(18, 20, 30)), Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root } };
            w.ShowDialog();
        }
        catch { }
    }

    /// <summary>Une pastille de couleur par élément du résumé : patch (orange), DLC (violet), extension (bleu), remaster / remake (vert).</summary>
    internal static WrapPanel ExtrasPills(string text, double size, Func<string, Action> click = null, Action<FrameworkElement> register = null)
    {
        var wp = new WrapPanel();
        foreach (var part in (text ?? "").Split(new[] { "  ·  " }, StringSplitOptions.RemoveEmptyEntries))
        {
            Color c = part.StartsWith("🩹") ? Color.FromRgb(0xF5, 0xA6, 0x23) : part.StartsWith("🧩") ? Color.FromRgb(0xB3, 0x88, 0xFF) : part.StartsWith("➕") ? Color.FromRgb(0x4F, 0xC3, 0xF7) : part.StartsWith("🔥") ? Color.FromRgb(0xFF, 0x6B, 0x6B) : part.StartsWith("🛠") ? Color.FromRgb(0x4D, 0xD0, 0xC4) : part.StartsWith("🇫🇷") ? Color.FromRgb(0x6E, 0xA8, 0xFE) : part.StartsWith("🕹") ? Color.FromRgb(0xFF, 0xB8, 0x6C) : part.StartsWith("👥") ? Color.FromRgb(0xFF, 0x9F, 0xE0) : part.StartsWith("📚") ? Color.FromRgb(0x82, 0xAA, 0xFF) : part.StartsWith("📦") ? Color.FromRgb(0xC7, 0x92, 0xEA) : part.StartsWith("🌐") ? Color.FromRgb(0xAA, 0xB0, 0xC4) : part.StartsWith("🎮") ? Color.FromRgb(0xA3, 0xE6, 0x35) : part.StartsWith("🔄") ? Color.FromRgb(0xF0, 0xC6, 0x74) : part.StartsWith("📦") ? Color.FromRgb(0xC7, 0x92, 0xEA) : part.StartsWith("📚") ? Color.FromRgb(0x82, 0xAA, 0xFF) : Color.FromRgb(0x7B, 0xD8, 0x8F);
            var act = click?.Invoke(part);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(size), Padding = new Thickness(size * 0.8, size * 0.3, size * 0.8, size * 0.3), Margin = new Thickness(0, 0, 8, 6),
                Background = new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = part + (act != null ? "  ›" : ""), FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c) }
            };
            if (act != null) { pill.Cursor = System.Windows.Input.Cursors.Hand; pill.MouseLeftButtonUp += (_, _) => act(); register?.Invoke(pill); }
            wp.Children.Add(pill);
        }
        return wp;
    }

    /// <summary>Pastille du badge (null si rien à afficher).</summary>
    internal static Border ExtrasPill(string text, string tip, double size, Brush fg)
    {
        var tb = new TextBlock { Text = text, FontSize = size, Foreground = fg, TextWrapping = TextWrapping.Wrap };
        var b = new Border { Child = tb, CornerRadius = new CornerRadius(size), Padding = new Thickness(size * 0.8, size * 0.35, size * 0.8, size * 0.35), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromArgb(0x55, 0x8B, 0x5C, 0xF6)) };
        if (!string.IsNullOrEmpty(tip)) b.ToolTip = tip;
        return b;
    }
}
