using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

/// <summary>Un contact : ses identifiants sur les différentes plateformes.</summary>
public class Contact
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("steam")] public string Steam { get; set; } = "";          // SteamID 17 chiffres
    [JsonPropertyName("ra")] public string Ra { get; set; } = "";                // pseudo RetroAchievements
    [JsonPropertyName("xbox")] public string Xbox { get; set; } = "";            // gamertag (lien vers son profil)
    [JsonPropertyName("psn")] public string Psn { get; set; } = "";              // identifiant PSN (lien vers son profil)
    [JsonPropertyName("ubisoft")] public string Ubisoft { get; set; } = "";      // pseudo Ubisoft Connect
    [JsonPropertyName("discord")] public string Discord { get; set; } = "";      // identifiant Discord (pour la voix)
}

public class ContactList { [JsonPropertyName("contacts")] public List<Contact> Contacts { get; set; } = new(); }

/// <summary>« Mes contacts » : ce à quoi jouent mes amis (Steam), leurs succès (Steam / RetroAchievements), et un accès à la voix (Discord / chat Steam).</summary>
public partial class MainWindow
{
    ContactList contactList;
    string ContactsPath => Path.Combine(Paths.Data, "contacts.json");
    ContactList Contacts => contactList ??= Json.Read<ContactList>(ContactsPath) ?? new ContactList();
    void SaveContacts() { try { Json.Write(ContactsPath, Contacts); } catch (Exception ex) { LogAdd("Contacts : " + ex.Message); } }

    static string JStr(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToString();

    async Task<string> SteamIdOfAsync(HttpClient http, string user)
    {
        user = (user ?? "").Trim();
        if (user.Length == 17 && user.All(char.IsDigit)) return user;
        if (user.Length == 0) return null;
        var v = JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={cfg.SteamKey}&vanityurl={Uri.EscapeDataString(user)}"));
        return JStr(v?["response"]?["steamid"]);
    }

    /// <summary>État de chaque contact Steam : pseudo, avatar, en ligne ou non, jeu en cours.</summary>
    async Task<Dictionary<string, JsonNode>> SteamSummariesAsync(HttpClient http, IEnumerable<string> ids)
    {
        var res = new Dictionary<string, JsonNode>();
        var list = ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
        for (int i = 0; i < list.Count; i += 100)
        {
            var j = JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v2/?key={cfg.SteamKey}&steamids={string.Join(",", list.Skip(i).Take(100))}"));
            foreach (var p in j?["response"]?["players"]?.AsArray() ?? new JsonArray()) { var id = JStr(p?["steamid"]); if (id != null) res[id] = p; }
        }
        return res;
    }

    // ------------------------------------------------------------------ page
    System.Windows.Controls.Primitives.Popup contactsPopup; StackPanel contactsList;

    /// <summary>Bouton centré en haut : ouvre un menu déroulant à la manière de la liste d'amis Steam (En jeu / En ligne / Hors ligne).</summary>
    internal void TopContacts_Click(object sender, RoutedEventArgs e)
    {
        if (contactsPopup == null)
        {
            contactsList = new StackPanel();
            var inner = new StackPanel();
            inner.Children.Add(new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = contactsList });
            contactsPopup = new System.Windows.Controls.Primitives.Popup
            {
                StaysOpen = false, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                Child = new Border { Width = 320, Background = Res("PanelBrush"), BorderBrush = Res("CardBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 0, 0, 8), Margin = new Thickness(8), Child = inner,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5 } }
            };
        }
        if (contactsPopup.IsOpen) { contactsPopup.IsOpen = false; return; }
        contactsPopup.PlacementTarget = (UIElement)sender;
        contactsPopup.VerticalOffset = 18;          // le menu s'ouvre un peu plus bas que le bouton
        FillContactsList();
        contactsPopup.IsOpen = true;
    }

    /// <summary>Ouvre la discussion avec un contact : chat Steam, sinon Discord, sinon son profil Xbox.</summary>
    void MessageContact(Contact c)
    {
        if (!string.IsNullOrEmpty(c.Steam)) { OpenUrl("steam://friends/message/" + c.Steam); SetStatus("💬 Message à " + (c.Name ?? "ce contact") + " (chat Steam)"); }
        else if (!string.IsNullOrWhiteSpace(c.Discord)) OpenUrl("discord://-/users/" + c.Discord.Trim());
        else if (!string.IsNullOrEmpty(c.Xbox)) OpenUrl("https://www.xbox.com/play/user/" + Uri.EscapeDataString(c.Xbox));
        else ShowPage("friends");
    }

    void FillContactsList()
    {
        try
        {
            contactsList.Children.Clear();
            if (Contacts.Contacts.Count == 0) { contactsList.Children.Add(new TextBlock { Text = "Aucun contact", Margin = new Thickness(12, 8, 12, 4), Foreground = Res("MutedBrush") }); return; }
            if (contactLive.Count == 0) _ = ContactWatchTickAsync();          // première ouverture : on charge les présences
            string NameOf(Contact c) => !string.IsNullOrWhiteSpace(c.Name) ? c.Name : (contactLive.TryGetValue(c, out var lq) && !string.IsNullOrWhiteSpace(lq.Persona) ? lq.Persona : (!string.IsNullOrWhiteSpace(c.Xbox) ? c.Xbox : c.Steam ?? "?"));
            Live L(Contact c) => contactLive.TryGetValue(c, out var l) ? l : null;
            int Grp(Contact c) { var l = L(c); return l == null || l.State == 0 ? 2 : (!string.IsNullOrEmpty(l.Game) ? 0 : 1); }
            foreach (var (title, gi) in new[] { ("En jeu", 0), ("Contacts en ligne", 1), ("Hors ligne", 2) })
            {
                var members = Contacts.Contacts.Where(c => Grp(c) == gi).OrderBy(c => NameOf(c), StringComparer.CurrentCultureIgnoreCase).ToList();
                if (members.Count == 0) continue;
                contactsList.Children.Add(new TextBlock { Text = gi == 0 ? title : $"{title} ({members.Count})", Foreground = Res("MutedBrush"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 10, 12, 4) });
                var col = gi == 0 ? Color.FromRgb(144, 186, 60) : gi == 1 ? Color.FromRgb(87, 203, 222) : Color.FromRgb(130, 140, 150);
                foreach (var c in members)
                {
                    var l = L(c);
                    var av = new Border { Width = 32, Height = 32, BorderBrush = new SolidColorBrush(col), BorderThickness = new Thickness(2), Background = Res("CardBrush"), Margin = new Thickness(0, 0, 8, 0), ClipToBounds = true };
                    if (!string.IsNullOrEmpty(l?.Avatar)) { try { av.Child = new Image { Source = new BitmapImage(new Uri(l.Avatar)), Stretch = Stretch.UniformToFill, Opacity = gi == 2 ? 0.55 : 1 }; } catch { } }
                    else av.Child = new TextBlock { Text = NameOf(c).Substring(0, 1).ToUpperInvariant(), Foreground = new SolidColorBrush(col), FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    var nameLine = new StackPanel { Orientation = Orientation.Horizontal };
                    nameLine.Children.Add(new TextBlock { Text = NameOf(c) + (l != null && l.State == 2 ? "  💤" : ""), Foreground = new SolidColorBrush(col), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190 });
                    var arrow = new Border { Child = new TextBlock { Text = "▾", Foreground = new SolidColorBrush(col), FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(2, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, ToolTip = "Actions" };
                    var cc = c;
                    arrow.MouseLeftButtonUp += (s2, e2) =>
                    {
                        e2.Handled = true;          // le clic sur la flèche n'envoie pas de message
                        var m = new ContextMenu();
                        MenuItem Mi(string t, Action a) { var mi = new MenuItem { Header = t }; mi.Click += (_, _) => { try { contactsPopup.IsOpen = false; a(); } catch (Exception ex) { SetStatus("✖ " + ex.Message); } }; m.Items.Add(mi); return mi; }
                        Mi("💬  Envoyer un message", () => MessageContact(cc));
                        Mi("🏆  Profil et succès", () => _ = ShowContactProfileAsync(cc, null));
                        Mi("🎙  Vocal (Discord)", () => OpenUrl(string.IsNullOrWhiteSpace(cc.Discord) ? "discord://-/channels/@me" : "discord://-/users/" + cc.Discord.Trim()));
                        Mi("✎  Modifier", () => { ShowPage("friends"); EditContact(cc); });
                        m.PlacementTarget = arrow; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true;
                    };
                    nameLine.Children.Add(arrow);
                    tx.Children.Add(nameLine);
                    var sub = gi == 0 ? l.Game : gi == 1 ? (l.State == 2 ? "Absent(e)" : "En ligne") : (l == null ? "" : "Hors ligne");
                    if (!string.IsNullOrEmpty(sub)) tx.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(gi == 2 ? (byte)150 : (byte)210, col.R, col.G, col.B)), TextTrimming = TextTrimming.CharacterEllipsis });
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(av); row.Children.Add(tx);
                    row.HorizontalAlignment = HorizontalAlignment.Left;
                    var bt = new Border { Child = row, Background = Brushes.Transparent, Padding = new Thickness(12, 3, 12, 3), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = NameOf(c) + (string.IsNullOrEmpty(l?.Game) ? "" : " — " + l.Game) };
                    bt.MouseEnter += (_, _) => bt.Background = Res("CardBrush"); bt.MouseLeave += (_, _) => bt.Background = Brushes.Transparent;
                    var cm = c; bt.MouseLeftButtonUp += (_, _) => { contactsPopup.IsOpen = false; MessageContact(cm); };          // clic sur un profil : on lui écrit
                    contactsList.Children.Add(bt);
                }
            }
        }
        catch { }
    }

    async void OpenFriendsPage() => await BuildFriendsAsync();

    async Task BuildFriendsAsync()
    {
        PageFriends.Children.Clear();
        var root = new Grid { Margin = new Thickness(24, 18, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        PageFriends.Children.Add(root);

        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(new TextBlock { Text = "👥  Mes contacts", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) });
        Button B(string t, RoutedEventHandler h) { var b = new Button { Content = t, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) }; if (h != null) b.Click += h; bar.Children.Add(b); return b; }
        B("↻  Actualiser", async (_, _) => await BuildFriendsAsync());
        var imp = B("⬇  Importer mes amis  ▾", null);
        imp.Click += (_, _) =>
        {
            var m = new ContextMenu();
            MenuItem Mi(string t, Func<Task> a, bool on = true) { var mi = new MenuItem { Header = t, IsEnabled = on }; mi.Click += async (_, _) => { try { await a(); } catch (Exception ex) { SetStatus("✖ " + ex.Message); } }; m.Items.Add(mi); return mi; }
            Mi("Steam", ImportSteamFriendsAsync);
            Mi("RetroAchievements (comptes que je suis)", ImportRaFriendsAsync);
            Mi("Xbox (via une clé OpenXBL gratuite)", ImportXboxFriendsAsync);
            m.Items.Add(new Separator());
            Mi("PlayStation, Epic, Discord : pas d'accès public, ajoute-les à la main", () => Task.CompletedTask, false);
            m.PlacementTarget = imp; m.IsOpen = true;
        };
        B("➕  Ajouter un contact", (_, _) => EditContact(null));
        Grid.SetRow(bar, 0); root.Children.Add(bar);

        var note = new TextBlock { Foreground = Res("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 6, 0, 10), TextWrapping = TextWrapping.Wrap,
            Text = "Steam : jeu en cours et succès (profils publics). RetroAchievements : jeux rétro. Xbox / PSN : lien vers le profil. Voix : Discord ou chat Steam." };
        Grid.SetRow(note, 1); root.Children.Add(note);

        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var list = new StackPanel();
        sv.Content = list; Grid.SetRow(sv, 2); root.Children.Add(sv);

        if (Contacts.Contacts.Count == 0)
        {
            list.Children.Add(new TextBlock { Foreground = Res("MutedBrush"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 20, 0, 0),
                Text = "Aucun contact. Clique « Importer mes amis Steam » (ton pseudo et ta clé Steam sont dans Paramètres) ou « Ajouter un contact »." });
            return;
        }
        list.Children.Add(new TextBlock { Text = "Chargement…", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 10, 0, 0) });

        Dictionary<string, JsonNode> sums = new();
        try
        {
            if (!string.IsNullOrWhiteSpace(cfg.SteamKey))
                using (var http = EmuHttp()) { http.Timeout = TimeSpan.FromSeconds(25); sums = await SteamSummariesAsync(http, Contacts.Contacts.Select(c => c.Steam)); }
        }
        catch (Exception ex) { LogAdd("Contacts : " + ex.Message); }

        Dictionary<string, JsonNode> xb = new(StringComparer.OrdinalIgnoreCase);
        try { if (!string.IsNullOrWhiteSpace(XblApiKey) && Contacts.Contacts.Any(c => !string.IsNullOrEmpty(c.Xbox))) foreach (var p in await XboxFriendsAsync()) { var t = JStr(p["gamertag"]); if (t != null) xb[t] = p; } }
        catch (Exception ex) { LogAdd("Contacts Xbox : " + ex.Message); }
        xboxPresence = xb;

        list.Children.Clear();
        // ceux qui jouent en ce moment d'abord, puis les connectés, puis les autres
        int Rank(Contact c) { sums.TryGetValue(c.Steam ?? "", out var p); return !string.IsNullOrEmpty(JStr(p?["gameextrainfo"])) ? 0 : (JStr(p?["personastate"]) is string s && s != "0" ? 1 : 2); }
        // regroupés par plateforme (la première renseignée : Steam, Xbox, PlayStation, RetroAchievements)
        string Plat(Contact c) => !string.IsNullOrEmpty(c.Steam) ? "Steam" : !string.IsNullOrEmpty(c.Xbox) ? "Xbox" : !string.IsNullOrEmpty(c.Psn) ? "PlayStation" : !string.IsNullOrEmpty(c.Ubisoft) ? "Ubisoft Connect" : !string.IsNullOrEmpty(c.Ra) ? "RetroAchievements" : "Autres";
        var order = new[] { "Steam", "Xbox", "PlayStation", "Ubisoft Connect", "RetroAchievements", "Autres" };
        foreach (var grp in Contacts.Contacts.GroupBy(Plat).OrderBy(g => Array.IndexOf(order, g.Key)))
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 12, 0, 6) };
            if (grp.Key != "Autres") head.Children.Add(PlatformIcons.Create(grp.Key, 18, Res("TextBrush")));
            head.Children.Add(new TextBlock { Text = $"  {grp.Key}  ·  {grp.Count()}", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
            list.Children.Add(head);
            foreach (var c in grp.OrderBy(Rank).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                sums.TryGetValue(c.Steam ?? "", out var p);
                list.Children.Add(ContactCard(c, p));
            }
        }
    }

    // ------------------------------------------------------------------ notification : un contact se met à jouer
    System.Windows.Threading.DispatcherTimer contactTimer;
    internal void MessageContactPublic(Contact c) => MessageContact(c);

    /// <summary>Liste des contacts pour Big Picture, triée : en jeu, en ligne, hors ligne.</summary>
    internal List<(Contact C, string Name, string Avatar, int Grp, string Sub)> ContactsList()
    {
        var res = new List<(Contact, string, string, int, string)>();
        try
        {
            if (contactLive.Count == 0 && Contacts.Contacts.Count > 0) _ = ContactWatchTickAsync();
            foreach (var c in Contacts.Contacts)
            {
                contactLive.TryGetValue(c, out var l);
                int grp = l == null || l.State == 0 ? 2 : (!string.IsNullOrEmpty(l.Game) ? 0 : 1);
                var nm = !string.IsNullOrWhiteSpace(c.Name) ? c.Name : (l != null && !string.IsNullOrWhiteSpace(l.Persona) ? l.Persona : (!string.IsNullOrWhiteSpace(c.Xbox) ? c.Xbox : "?"));
                var sub = grp == 0 ? l.Game : grp == 1 ? (l.State == 2 ? "Absent(e)" : "En ligne") : "";
                res.Add((c, nm, l?.Avatar, grp, sub));
            }
        }
        catch { }
        return res.OrderBy(x => x.Item4).ThenBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Résumé des contacts pour Big Picture : nombre en ligne / en jeu / total et jusqu'à 4 visages (en jeu d'abord, puis en ligne).</summary>
    internal (int Online, int Playing, int Total, List<(string Name, string Avatar, int Grp)> Faces) ContactsSummary()
    {
        var faces = new List<(string, string, int)>(); int online = 0, playing = 0, total = 0;
        try
        {
            total = Contacts.Contacts.Count;
            if (contactLive.Count == 0 && total > 0) _ = ContactWatchTickAsync();
            foreach (var c in Contacts.Contacts)
            {
                contactLive.TryGetValue(c, out var l);
                if (l == null || l.State == 0) continue;
                online++; bool inGame = !string.IsNullOrEmpty(l.Game); if (inGame) playing++;
                var nm = !string.IsNullOrWhiteSpace(c.Name) ? c.Name : (!string.IsNullOrWhiteSpace(l.Persona) ? l.Persona : "?");
                faces.Add((nm, l.Avatar, inGame ? 0 : 1));
            }
        }
        catch { }
        return (online, playing, total, faces.OrderBy(f => f.Item3).Take(4).ToList());
    }

    sealed class Live { public string Avatar, Game, Persona; public int State; }          // State : 0 hors ligne, 1 en ligne, 2 absent
    Dictionary<Contact, Live> contactLive = new();
    Dictionary<string, string> contactGames;          // dernier jeu connu par contact (null = première lecture, sans notification)

    internal void StartContactWatch()
    {
        if (contactTimer != null) return;
        contactTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        contactTimer.Tick += async (_, _) => await ContactWatchTickAsync();
        contactTimer.Start();
        _ = ContactWatchTickAsync();
    }

    readonly Dictionary<string, DateTime> contactNotified = new();

    async Task ContactWatchTickAsync()
    {
        try
        {
            if (Contacts.Contacts.Count == 0) return;
            var now = new Dictionary<string, string>();
            var live = new Dictionary<Contact, Live>();
            if (!string.IsNullOrWhiteSpace(cfg.SteamKey) && Contacts.Contacts.Any(c => !string.IsNullOrEmpty(c.Steam)))
                using (var http = EmuHttp())
                {
                    http.Timeout = TimeSpan.FromSeconds(25);
                    var sums = await SteamSummariesAsync(http, Contacts.Contacts.Select(c => c.Steam));
                    foreach (var c in Contacts.Contacts) if (!string.IsNullOrEmpty(c.Steam) && sums.TryGetValue(c.Steam, out var p)) { var g = JStr(p["gameextrainfo"]); if (!string.IsNullOrEmpty(g)) now[c.Steam] = g; var ps = JStr(p["personastate"]) ?? "0"; live[c] = new Live { Persona = JStr(p["personaname"]), Avatar = JStr(p["avatarmedium"]), Game = g, State = ps == "0" ? 0 : (ps == "3" || ps == "4" ? 2 : 1) }; }
                }
            if (!string.IsNullOrWhiteSpace(XblApiKey) && Contacts.Contacts.Any(c => !string.IsNullOrEmpty(c.Xbox)))
            {
                var xb = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in await XboxFriendsAsync()) { var t = JStr(p["gamertag"]); if (t != null) xb[t] = p; }
                foreach (var c in Contacts.Contacts)
                    if (!string.IsNullOrEmpty(c.Xbox) && !now.ContainsKey(c.Steam ?? "") && xb.TryGetValue(c.Xbox, out var xp) && string.Equals(JStr(xp["presenceState"]), "Online", StringComparison.OrdinalIgnoreCase))
                    { var pt = JStr(xp["presenceText"]); if (!string.IsNullOrWhiteSpace(pt)) now["xbox:" + c.Xbox] = pt; }
                foreach (var c in Contacts.Contacts)
                    if (!live.ContainsKey(c) && !string.IsNullOrEmpty(c.Xbox) && xb.TryGetValue(c.Xbox, out var xq)) { var on = string.Equals(JStr(xq["presenceState"]), "Online", StringComparison.OrdinalIgnoreCase); live[c] = new Live { Avatar = JStr(xq["displayPicRaw"]), Game = on ? JStr(xq["presenceText"]) : null, State = on ? 1 : 0 }; }
            }
            contactLive = live;
            if (contactsPopup != null && contactsPopup.IsOpen) FillContactsList();
            var prev = contactGames; contactGames = now;
            if (prev == null) return;          // première lecture : on mémorise sans notifier
            foreach (var c in Contacts.Contacts)
            {
                var key = !string.IsNullOrEmpty(c.Steam) && now.ContainsKey(c.Steam) ? c.Steam : (!string.IsNullOrEmpty(c.Xbox) && now.ContainsKey("xbox:" + c.Xbox) ? "xbox:" + c.Xbox : null);
                if (key == null) continue;
                if (prev.TryGetValue(key, out var before) && before == now[key]) continue;          // il jouait déjà à ce jeu
                var who = !string.IsNullOrWhiteSpace(c.Name) ? c.Name
                    : (contactLive.TryGetValue(c, out var lw) && !string.IsNullOrWhiteSpace(lw.Persona) ? lw.Persona
                    : (!string.IsNullOrWhiteSpace(c.Xbox) ? c.Xbox : (!string.IsNullOrWhiteSpace(c.Steam) ? c.Steam : "Un contact")));          // le pseudo, jamais « Un contact »
                var msg = $"{who} joue à {now[key]}";
                LogAdd("Contacts : " + msg);
                // pas trop de notifications : une seule par contact toutes les 45 min, aucune pendant que je joue
                var ck = c.Steam ?? c.Xbox ?? who;
                if (contactNotified.TryGetValue(ck, out var lastN) && DateTime.Now - lastN < TimeSpan.FromMinutes(45)) continue;
                if (GameRunningNow) continue;
                contactNotified[ck] = DateTime.Now;
                ContactToast.Show(who, now[key], contactLive.TryGetValue(c, out var lv) ? lv.Avatar : null);          // fenêtre façon Steam, en bas à droite
                SetStatus("🎮 " + msg);
            }
        }
        catch (Exception ex) { LogAdd("Contacts (veille) : " + ex.Message); }
    }

    Dictionary<string, JsonNode> xboxPresence = new();

    Border ContactCard(Contact c, JsonNode p)
    {
        var game = JStr(p?["gameextrainfo"]);
        var state = JStr(p?["personastate"]) ?? "0";
        JsonNode xp = null; if (!string.IsNullOrEmpty(c.Xbox)) xboxPresence.TryGetValue(c.Xbox, out xp);
        if (string.IsNullOrEmpty(game) && xp != null && string.Equals(JStr(xp["presenceState"]), "Online", StringComparison.OrdinalIgnoreCase)) { var pt = JStr(xp["presenceText"]); if (!string.IsNullOrWhiteSpace(pt)) game = pt; state = "1"; }
        string status = !string.IsNullOrEmpty(game) ? "🎮  joue à " + game : (state != "0" ? "🟢  en ligne" : (p != null ? "⚫  hors ligne" : (string.IsNullOrEmpty(c.Steam) ? "" : "⚫  état inconnu")));
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var shown = !string.IsNullOrWhiteSpace(c.Name) ? c.Name : (JStr(p?["personaname"]) ?? (!string.IsNullOrWhiteSpace(c.Xbox) ? c.Xbox : (!string.IsNullOrWhiteSpace(c.Steam) ? c.Steam : "?")));
        var av = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = Res("PanelBrush"), ClipToBounds = true, Margin = new Thickness(0, 0, 14, 0) };
        var avUrl = JStr(p?["avatarmedium"]); if (string.IsNullOrEmpty(avUrl) && xp != null) avUrl = JStr(xp["displayPicRaw"]);          // avatar Steam, sinon avatar Xbox
        if (!string.IsNullOrEmpty(avUrl)) { try { av.Child = new Image { Source = new BitmapImage(new Uri(avUrl)), Stretch = Stretch.UniformToFill }; } catch { } }
        else av.Child = new TextBlock { Text = shown.Substring(0, 1).ToUpperInvariant(), FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(av);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = shown, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        info.Children.Add(new TextBlock { Text = status, FontSize = 13, Foreground = string.IsNullOrEmpty(game) ? Res("MutedBrush") : new SolidColorBrush(Color.FromRgb(90, 220, 140)), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(info, 1); row.Children.Add(info);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button Bt(string t, string tip, Action a) { var b = new Button { Content = t, ToolTip = tip, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(6, 0, 0, 0) }; b.Click += (_, _) => { try { a(); } catch (Exception ex) { SetStatus("✖ " + ex.Message); } }; btns.Children.Add(b); return b; }
        Bt("🏆  Succès", "Profil et succès", () => _ = ShowContactProfileAsync(c, JStr(p?["personaname"])));
        if (!string.IsNullOrEmpty(c.Steam)) Bt("💬  Steam", "Ouvrir le chat Steam avec ce contact", () => OpenUrl("steam://friends/message/" + c.Steam));
        Bt("🎙  Vocal", "Ouvrir Discord pour parler au micro", () => OpenUrl(string.IsNullOrWhiteSpace(c.Discord) ? "discord://-/channels/@me" : "discord://-/users/" + c.Discord.Trim()));
        Bt("✎", "Modifier", () => EditContact(c));
        Grid.SetColumn(btns, 2); row.Children.Add(btns);
        return new Border { Child = row, Background = Res("CardBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
    }

    // ------------------------------------------------------------------ ajout / import
    async Task ImportSteamFriendsAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.SteamKey) || string.IsNullOrWhiteSpace(cfg.SteamUser)) { MessageBox.Show(this, "Renseigne ta clé Steam et ton pseudo / SteamID dans Paramètres > Clés et services.", "Mes contacts"); return; }
            SetStatus("Contacts : lecture de ta liste d'amis Steam…");
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(30);
            var me = await SteamIdOfAsync(http, cfg.SteamUser);
            if (me == null) { MessageBox.Show(this, "Pseudo Steam introuvable.", "Mes contacts"); return; }
            var resp = await http.GetAsync($"https://api.steampowered.com/ISteamUser/GetFriendList/v1/?key={cfg.SteamKey}&steamid={me}&relationship=friend");
            var body = await resp.Content.ReadAsStringAsync();
            LogAdd($"Contacts Steam : GetFriendList {(int)resp.StatusCode} pour {me}, {body.Length} octets.");
            var ids = new List<string>();
            if (resp.IsSuccessStatusCode) ids = (JsonNode.Parse(body)?["friendslist"]?["friends"]?.AsArray() ?? new JsonArray()).Select(f => JStr(f?["steamid"])).Where(i => i != null).ToList();
            if (ids.Count == 0)
            {
                // liste privée (ou clé refusée) : repli sur la page communautaire publique du profil
                try
                {
                    var xml = await http.GetStringAsync($"https://steamcommunity.com/profiles/{me}/friends?xml=1");
                    ids = System.Text.RegularExpressions.Regex.Matches(xml, @"<friend>\s*(\d{17})\s*</friend>").Select(m => m.Groups[1].Value).Distinct().ToList();
                }
                catch { }
            }
            if (ids.Count == 0)
            {
                MessageBox.Show(this, $"Aucun ami lu pour le compte Steam {me} (réponse {(int)resp.StatusCode}).\n\n• Ta liste d'amis doit être PUBLIQUE : Steam > ton profil > Modifier le profil > Confidentialité > « Liste d'amis » = Publique.\n• Vérifie que le pseudo / SteamID dans Paramètres est bien le tien (SteamID à 17 chiffres si le pseudo ne marche pas).\n• Vérifie ta clé Steam (steamcommunity.com/dev/apikey).", "Mes contacts");
                return;
            }
            var sums = await SteamSummariesAsync(http, ids);
            int added = 0;
            foreach (var id in ids)
            {
                if (Contacts.Contacts.Any(c => c.Steam == id)) continue;
                Contacts.Contacts.Add(new Contact { Steam = id, Name = JStr(sums.GetValueOrDefault(id)?["personaname"]) ?? id }); added++;
            }
            SaveContacts();
            SetStatus($"✔ Contacts : {ids.Count} ami{(ids.Count > 1 ? "s" : "")} Steam lu{(ids.Count > 1 ? "s" : "")}, {added} ajouté{(added > 1 ? "s" : "")}.");
            await BuildFriendsAsync();
        }
        catch (Exception ex) { SetStatus("✖ Contacts : " + ex.Message); LogAdd("Contacts : " + ex.Message); }
    }

    async Task ImportRaFriendsAsync()
    {
        if (string.IsNullOrWhiteSpace(cfg.RaKey) || string.IsNullOrWhiteSpace(cfg.RaUser)) { MessageBox.Show(this, "Renseigne ton pseudo et ta clé RetroAchievements dans Paramètres > Clés et services.", "Mes contacts"); return; }
        SetStatus("Contacts : lecture des comptes RetroAchievements que tu suis…");
        using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(30);
        var j = JsonNode.Parse(await http.GetStringAsync($"https://retroachievements.org/API/API_GetUsersIFollow.php?z={Uri.EscapeDataString(cfg.RaUser)}&y={cfg.RaKey}&u={Uri.EscapeDataString(cfg.RaUser)}&c=500"));
        int added = 0;
        foreach (var r in j?["Results"]?.AsArray() ?? new JsonArray())
        {
            var u = JStr(r?["User"]); if (string.IsNullOrEmpty(u)) continue;
            var ex = Contacts.Contacts.FirstOrDefault(c => string.Equals(c.Ra, u, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Name, u, StringComparison.OrdinalIgnoreCase));
            if (ex != null) { if (string.IsNullOrEmpty(ex.Ra)) ex.Ra = u; continue; }
            Contacts.Contacts.Add(new Contact { Name = u, Ra = u }); added++;
        }
        SaveContacts();
        SetStatus($"✔ Contacts : {added} compte{(added > 1 ? "s" : "")} RetroAchievements ajouté{(added > 1 ? "s" : "")}.");
        await BuildFriendsAsync();
    }

    /// <summary>Amis Xbox via OpenXBL (xbl.io) : clé gratuite après connexion avec le compte Microsoft.</summary>
    List<JsonNode> xfCache; DateTime xfAt = DateTime.MinValue, xfBlockUntil = DateTime.MinValue;
    async Task<List<JsonNode>> XboxFriendsAsync()
    {
        // OpenXBL limite le nombre de requêtes (429 au-delà de 60 par 5 min) : résultat gardé 3 min ; après un refus, pause de 5 min
        if (xfCache != null && (DateTime.Now - xfAt).TotalSeconds < 180) return xfCache;
        if (DateTime.Now < xfBlockUntil) return xfCache ?? new List<JsonNode>();
        try { var l = await XboxFriendsFetchAsync(); xfCache = l; xfAt = DateTime.Now; return l; }
        catch (Exception ex) when (ex.Message.Contains("429") || ex.Message.Contains("504")) { xfBlockUntil = DateTime.Now.AddMinutes(5); return xfCache ?? new List<JsonNode>(); }
    }

    async Task<List<JsonNode>> XboxFriendsFetchAsync()
    {
        using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(30);
        var req = new HttpRequestMessage(HttpMethod.Get, "https://xbl.io/api/v2/friends");
        req.Headers.Add("X-Authorization", XblApiKey.Trim());
        req.Headers.Add("Accept", "application/json");
        var resp = await http.SendAsync(req);
        var txt = await resp.Content.ReadAsStringAsync();
        LogAdd($"Contacts Xbox : OpenXBL {(int)resp.StatusCode}, {txt.Length} octets : {(txt.Length > 200 ? txt.Substring(0, 200) : txt)}");
        xboxLast = $"réponse {(int)resp.StatusCode} : {(txt.Length > 300 ? txt.Substring(0, 300) : txt)}";
        if (!resp.IsSuccessStatusCode) throw new Exception("OpenXBL : réponse " + (int)resp.StatusCode + " (clé invalide ou expirée ?)");
        var root = JsonNode.Parse(txt);
        var arr = root?["people"]?.AsArray() ?? root?["friends"]?.AsArray() ?? root?["content"]?["people"]?.AsArray() ?? (root as JsonArray) ?? new JsonArray();
        return arr.Where(x => x != null).ToList();
    }

    string xboxLast = "";
    string XblApiKey => !string.IsNullOrWhiteSpace(cfg.XblKey) ? cfg.XblKey : (cfg.OpenXblKey ?? "");          // la clé « Xbox » des Paramètres (OpenXBL) sert aussi aux amis

    async Task ImportXboxFriendsAsync()
    {
        if (string.IsNullOrWhiteSpace(XblApiKey))
        {
            var k = AskBox.Ask(this, "Clé OpenXBL", "Crée un compte gratuit sur xbl.io (connexion avec ton compte Microsoft), copie ta clé API et colle-la ici :");
            if (string.IsNullOrWhiteSpace(k)) return;
            cfg.XblKey = k.Trim(); cfg.Save(); try { XblKeyBox.Text = cfg.XblKey; } catch { }
        }
        SetStatus("Contacts : lecture de tes amis Xbox…");
        int added = 0;
        var friends = await XboxFriendsAsync();
        if (friends.Count == 0)
        {
            MessageBox.Show(this, "Aucun ami Xbox lu.\n\n• Vérifie que ta clé OpenXBL est valide (xbl.io > ton compte > API Key) et que tu t'es connecté avec le compte Microsoft/Xbox qui contient tes amis.\n• Pour changer de clé : supprime-la dans Paramètres ou relance l'import après avoir vidé le champ.\n\nRéponse d'OpenXBL : " + xboxLast, "Mes contacts");
            return;
        }
        foreach (var p in friends)
        {
            var tag = JStr(p["gamertag"]); if (string.IsNullOrEmpty(tag)) continue;
            if (Contacts.Contacts.Any(c => string.Equals(c.Xbox, tag, StringComparison.OrdinalIgnoreCase))) continue;
            Contacts.Contacts.Add(new Contact { Name = string.IsNullOrWhiteSpace(JStr(p["displayName"])) ? tag : JStr(p["displayName"]), Xbox = tag }); added++;
        }
        SaveContacts();
        SetStatus($"✔ Contacts : {added} ami{(added > 1 ? "s" : "")} Xbox ajouté{(added > 1 ? "s" : "")}.");
        await BuildFriendsAsync();
    }

    void EditContact(Contact c)
    {
        bool isNew = c == null; c ??= new Contact();
        var win = new Window { Title = isNew ? "Nouveau contact" : "Modifier le contact", Width = 440, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Res("PanelBrush"), ResizeMode = ResizeMode.NoResize };
        var sp = new StackPanel { Margin = new Thickness(18) };
        TextBox Field(string label, string val, string hint)
        {
            sp.Children.Add(new TextBlock { Text = label, Foreground = Res("MutedBrush"), Margin = new Thickness(0, 6, 0, 2) });
            var t = new TextBox { Text = val ?? "", Padding = new Thickness(6, 4, 6, 4), ToolTip = hint }; sp.Children.Add(t); return t;
        }
        var fName = Field("Nom", c.Name, "Comment tu l'appelles");
        var fSteam = Field("Steam (SteamID à 17 chiffres ou pseudo du profil)", c.Steam, "Pour voir ce qu'il joue et ses succès");
        var fRa = Field("RetroAchievements (pseudo)", c.Ra, "Pour ses succès rétro");
        var fXbox = Field("Xbox (gamertag)", c.Xbox, "Lien vers son profil Xbox");
        var fPsn = Field("PlayStation (identifiant PSN)", c.Psn, "Lien vers son profil PSN");
        var fUbi = Field("Ubisoft Connect (pseudo)", c.Ubisoft, "Pour le retrouver dans ta liste d'amis Ubisoft Connect");
        var fDisc = Field("Discord (identifiant numérique, facultatif)", c.Discord, "Pour l'appeler directement");
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "Enregistrer", Padding = new Thickness(14, 6, 14, 6), IsDefault = true };
        var del = new Button { Content = "Supprimer", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Visibility = isNew ? Visibility.Collapsed : Visibility.Visible };
        row.Children.Add(del); row.Children.Add(ok); sp.Children.Add(row);
        win.Content = sp;
        ok.Click += async (_, _) =>
        {
            c.Name = fName.Text.Trim(); c.Ra = fRa.Text.Trim(); c.Xbox = fXbox.Text.Trim(); c.Psn = fPsn.Text.Trim(); c.Ubisoft = fUbi.Text.Trim(); c.Discord = fDisc.Text.Trim();
            var st = fSteam.Text.Trim();
            if (st.Length > 0 && !(st.Length == 17 && st.All(char.IsDigit)))
            {
                try { using var http = EmuHttp(); st = await SteamIdOfAsync(http, st) ?? st; } catch { }
            }
            c.Steam = st;
            if (isNew) Contacts.Contacts.Add(c);
            SaveContacts(); win.Close(); await BuildFriendsAsync();
        };
        del.Click += async (_, _) => { Contacts.Contacts.Remove(c); SaveContacts(); win.Close(); await BuildFriendsAsync(); };
        win.ShowDialog();
    }

    // ------------------------------------------------------------------ profil et succès d'un contact
    async Task ShowContactProfileAsync(Contact c, string persona)
    {
        var win = new Window { Title = "Profil : " + (string.IsNullOrWhiteSpace(c.Name) ? persona : c.Name), Width = 620, Height = 640, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Res("PanelBrush") };
        var sp = new StackPanel { Margin = new Thickness(20) };
        win.Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void H(string t) => sp.Children.Add(new TextBlock { Text = t, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 14, 0, 4) });
        void T(string t, bool muted = false) => sp.Children.Add(new TextBlock { Text = t, Foreground = muted ? Res("MutedBrush") : Res("TextBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });
        void L(string t, string url) { var b = new Button { Content = t, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 4, 8, 0), HorizontalAlignment = HorizontalAlignment.Left }; b.Click += (_, _) => OpenUrl(url); sp.Children.Add(b); }
        win.Show();
        T("Chargement…", true);
        var lines = new List<(string Kind, string Text, string Url)>();
        try
        {
            using var http = EmuHttp(); http.Timeout = TimeSpan.FromSeconds(30);
            if (!string.IsNullOrEmpty(c.Steam) && !string.IsNullOrWhiteSpace(cfg.SteamKey))
            {
                lines.Add(("H", "Steam", null));
                try
                {
                    var rp = JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/IPlayerService/GetRecentlyPlayedGames/v1/?key={cfg.SteamKey}&steamid={c.Steam}&count=8"));
                    var games = rp?["response"]?["games"]?.AsArray() ?? new JsonArray();
                    if (games.Count == 0) lines.Add(("T", "Aucun jeu récent visible (profil privé ?).", null));
                    foreach (var g in games)
                    {
                        var name = JStr(g?["name"]); var appid = JStr(g?["appid"]); int h2 = (int)((g?["playtime_2weeks"]?.GetValue<double>() ?? 0) / 60);
                        string ach = "";
                        try
                        {
                            var pa = JsonNode.Parse(await http.GetStringAsync($"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?key={cfg.SteamKey}&steamid={c.Steam}&appid={appid}"));
                            var arr = pa?["playerstats"]?["achievements"]?.AsArray();
                            if (arr != null) ach = $"  ·  🏆 {arr.Count(a => (a?["achieved"]?.GetValue<int>() ?? 0) == 1)} / {arr.Count}";
                        }
                        catch { }
                        lines.Add(("T", $"🎮  {name}  ·  {h2} h ces 2 semaines{ach}", null));
                    }
                }
                catch (Exception ex) { lines.Add(("T", "Steam : " + ex.Message, null)); }
                lines.Add(("L", "🌐  Profil Steam", "https://steamcommunity.com/profiles/" + c.Steam));
            }
            if (!string.IsNullOrEmpty(c.Ra) && !string.IsNullOrWhiteSpace(cfg.RaKey) && !string.IsNullOrWhiteSpace(cfg.RaUser))
            {
                lines.Add(("H", "RetroAchievements", null));
                try
                {
                    var ra = JsonNode.Parse(await http.GetStringAsync($"https://retroachievements.org/API/API_GetUserSummary.php?z={Uri.EscapeDataString(cfg.RaUser)}&y={cfg.RaKey}&u={Uri.EscapeDataString(c.Ra)}&g=5&a=5"));
                    lines.Add(("T", $"Points : {JStr(ra?["TotalPoints"])}  ·  Dernier jeu : {JStr(ra?["LastGame"]?["Title"]) ?? "?"}", null));
                    foreach (var g in ra?["RecentlyPlayed"]?.AsArray() ?? new JsonArray())
                        lines.Add(("T", $"🕹  {JStr(g?["Title"])} ({JStr(g?["ConsoleName"])})  ·  🏆 {JStr(g?["NumAchieved"])} / {JStr(g?["AchievementsTotal"])}", null));
                }
                catch (Exception ex) { lines.Add(("T", "RetroAchievements : " + ex.Message, null)); }
                lines.Add(("L", "🌐  Profil RetroAchievements", "https://retroachievements.org/user/" + Uri.EscapeDataString(c.Ra)));
            }
        }
        catch (Exception ex) { lines.Add(("T", ex.Message, null)); }
        if (!string.IsNullOrEmpty(c.Ubisoft)) { lines.Add(("H", "Ubisoft Connect", null)); lines.Add(("T", "Pseudo : " + c.Ubisoft + " (Ubisoft ne donne pas accès aux profils : retrouve-le dans la liste d'amis d'Ubisoft Connect).", null)); lines.Add(("L", "🚀  Ouvrir Ubisoft Connect", "uplay://")); }
        if (!string.IsNullOrEmpty(c.Xbox)) { lines.Add(("H", "Xbox", null)); lines.Add(("L", "🌐  Profil Xbox de " + c.Xbox, "https://www.xbox.com/play/user/" + Uri.EscapeDataString(c.Xbox))); }
        if (!string.IsNullOrEmpty(c.Psn)) { lines.Add(("H", "PlayStation", null)); lines.Add(("L", "🌐  Profil PSN de " + c.Psn, "https://psnprofiles.com/" + Uri.EscapeDataString(c.Psn))); }
        sp.Children.Clear();
        H(string.IsNullOrWhiteSpace(c.Name) ? persona ?? "Contact" : c.Name);
        if (lines.Count == 0) T("Aucun identifiant de plateforme pour ce contact : clique ✎ pour en ajouter.", true);
        foreach (var (k, t, u) in lines) { if (k == "H") H(t); else if (k == "L") L(t, u); else T(t); }
    }
}
