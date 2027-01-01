using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RAWGame;

public static class Statuts
{
    public static readonly (string Key, string Label, string Color)[] All =
    {
        // Mêmes noms que sur IGDB : Not played / Wishlist / Played / Completed / Currently playing / Uncategorized
        ("owned", "Pas joué", "#a855f7"),
        ("playing", "En cours", "#22c55e"),
        ("played", "Joué", "#38bdf8"),
        ("dropped", "✔ Histoire terminée", "#14b8a6"),
        ("beat", "★ 100 % complété", "#eab308"),
        ("toplay", "Liste de souhaits", "#3b82f6"),
    };

    public static string Label(string key) => All.FirstOrDefault(s => s.Key == key).Label ?? "";
    public static string Color(string key) => All.FirstOrDefault(s => s.Key == key).Color ?? "#2a2f3c";
}

public static class Fr
{
    static readonly Dictionary<string, string> Genres = new()
    {
        ["Indie"] = "Indépendant", ["Adventure"] = "Aventure", ["Strategy"] = "Stratégie",
        ["Shooter"] = "Tir", ["Casual"] = "Occasionnel", ["Platformer"] = "Plateforme",
        ["Racing"] = "Course", ["Sports"] = "Sport", ["Massively Multiplayer"] = "Massivement multijoueur",
        ["Fighting"] = "Combat", ["Family"] = "Famille", ["Board Games"] = "Jeux de société",
        ["Educational"] = "Éducatif", ["Card"] = "Cartes",
    };

    public static string Genre(string n) => Genres.TryGetValue(n ?? "", out var f) ? f : n;

    public static string Date(string d)
    {
        var m = Regex.Match(d ?? "", @"^(\d{4})-(\d{2})-(\d{2})");
        return m.Success ? $"{m.Groups[3].Value}/{m.Groups[2].Value}/{m.Groups[1].Value}" : "?";
    }

    public static double Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

/// <summary>Un jeu : résultat IGDB ou entrée de la bibliothèque (mêmes champs JSON que la version Python).</summary>
public class Game : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    void N(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("image")] public string Image { get; set; }
    [JsonPropertyName("released")] public string Released { get; set; }
    [JsonPropertyName("rating")] public double? Rating { get; set; }
    [JsonPropertyName("genres")] public List<string> Genres { get; set; } = new();
    [JsonPropertyName("platforms")] public List<string> Platforms { get; set; } = new();
    [JsonPropertyName("hidden")] public bool Hidden { get; set; }          // jeu masqué (bibliothèque, accueil, Big Picture)
    [JsonPropertyName("added")] public double Added { get; set; }
    [JsonPropertyName("my_rating")] public int MyRating { get; set; }
    [JsonPropertyName("steam_app")] public int SteamApp { get; set; }      // identifiant Steam (jeux importés depuis la bibliothèque Steam, même non installés)
    [JsonPropertyName("dirty")] public bool Dirty { get; set; }
    [JsonPropertyName("dev_checked")] public bool DevChecked { get; set; }     // développeur déjà cherché (évite de redemander à IGDB)
    [JsonPropertyName("pub_checked")] public bool PubChecked { get; set; }     // éditeur déjà cherché
    [JsonPropertyName("modes_bits")] public int ModesBits { get; set; }          // modes de jeu IGDB : un bit par numéro (1 solo, 2 multijoueur, 3 coopération, 4 écran partagé, 5 MMO, 6 battle royale)
    [JsonPropertyName("modes_checked")] public bool ModesChecked { get; set; }   // modes de jeu déjà cherchés
    [JsonPropertyName("vr")] public bool Vr { get; set; }          // jeu de réalité virtuelle (IGDB : perspective « Virtual Reality » ou plateforme de casque)
    [JsonPropertyName("vr_checked")] public bool VrChecked { get; set; }
    [JsonPropertyName("vr_only")] public bool VrOnly { get; set; }          // jeu uniquement en VR (aucune plateforme non VR chez IGDB) : un seul bouton, lancé par SteamVR
    [JsonPropertyName("vr_only_checked")] public bool VrOnlyChecked { get; set; }
    [JsonPropertyName("vr_steam_checked")] public bool VrSteamChecked { get; set; }
    [JsonPropertyName("players_max")] public int PlayersMax { get; set; }        // nombre maximum de joueurs (IGDB : local, en ligne, coopération) ; 0 = inconnu
    [JsonPropertyName("modes_steam")] public bool ModesSteamChecked { get; set; }    // modes de jeu déjà cherchés sur la page Steam du jeu (quand IGDB n'en donne pas)
    [JsonPropertyName("players_checked")] public bool PlayersChecked { get; set; }   // nombre de joueurs déjà cherché
    [JsonPropertyName("publishers")] public string Publishers { get; set; }     // éditeur(s), séparés par des virgules
    [JsonPropertyName("developers")] public string Developers { get; set; }     // développeur(s), séparés par des virgules : permet de chercher un jeu par studio

    // ancien format (v1 Python)
    [JsonPropertyName("cover_url")] public string CoverUrlOld { set { if (string.IsNullOrEmpty(Image)) Image = value; } }

    string _status;
    [JsonPropertyName("status")]
    public string Status
    {
        get => _status;
        set { _status = value; N(nameof(Status), nameof(StatusLabel), nameof(StatusBrush), nameof(StatusBarVisibility), nameof(BeatVisibility), nameof(InLibraryText)); }
    }

    // ---- propriétés d'affichage (non enregistrées)
    int _rank;
    [JsonIgnore] public int Rank { get => _rank; set { _rank = value; N(nameof(Rank), nameof(RankText), nameof(RankVisibility)); } }
    [JsonIgnore] public string RankText => "#" + _rank;
    [JsonIgnore] public Visibility RankVisibility => _rank > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public bool InLib { get; set; }          // le jeu est dans ma bibliothèque
    [JsonIgnore] public string OwnedText { get; set; } = "✔ POSSÉDÉ";
    bool _ownedBadge;
    [JsonIgnore] public bool OwnedBadge { get => _ownedBadge; set { _ownedBadge = value; N(nameof(OwnedBadge)); } }      // Découvrir : repère « dans ma bibliothèque »
    [JsonIgnore] public bool CoverChecked { get; set; }   // la recherche de jaquette verticale a abouti (trouvée ou absente)
    BitmapSource _cover, _landscape;

    [JsonIgnore]
    public BitmapSource Cover
    {
        get => _cover;
        set { _cover = value; _gray = null; N(nameof(Cover), nameof(CoverShown), nameof(CoverWideVisibility), nameof(CoverTallVisibility), nameof(FallbackVisibility), nameof(PlaceholderVisibility), nameof(NoCoverVisibility)); }
    }

    [JsonIgnore]
    public BitmapSource Landscape
    {
        get => _landscape;
        set { _landscape = value; N(nameof(Landscape), nameof(FallbackVisibility), nameof(PlaceholderVisibility)); }
    }

    // jeu de ma bibliothèque, sur PC, pas installé : sa jaquette s'affiche en gris
    BitmapSource _gray;
    /// <summary>Renseigné par la fenêtre principale : vrai si le jeu se lance par un émulateur (RPCS3, Wii, SNES…) — sa jaquette reste alors en couleur.</summary>
    public static Func<Game, bool> IsEmulated;
    bool _emuSeen;
    [JsonIgnore] public bool NotInstalled => !string.IsNullOrEmpty(Status) && LaunchVisibility == Visibility.Collapsed && IsPcGame && !Emulated;
    long _emuAt;
    /// <summary>Le résultat « non émulé » est gardé 20 s : la vérification parcourt toutes les ROM détectées et était refaite à chaque affichage de jaquette (saccades du défilement).</summary>
    bool Emulated
    {
        get
        {
            if (_emuSeen) return true;
            long now = Environment.TickCount64;
            if (_emuAt != 0 && now - _emuAt < 20000) return false;
            _emuAt = now;
            try { if (IsEmulated?.Invoke(this) == true) _emuSeen = true; } catch { }
            return _emuSeen;
        }
    }
    static readonly System.Text.RegularExpressions.Regex PcRx = new(@"\bpc\b|windows|\bmac|linux|steam|epic|gog|ubisoft|\bea\b|origin|battle|xbox pc|amazon|stove", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>Jeu PC : plateforme PC / Windows / Steam / Epic…, ou jeu importé d'un launcher sans plateforme enregistrée.</summary>
    [JsonIgnore] bool IsPcGame
    {
        get
        {
            static bool Pc(string p) => p != null && PcRx.IsMatch(p);
            if ((Platforms ?? new()).Any(p => p != null && p.Contains("Quest", StringComparison.OrdinalIgnoreCase)) || (PlatKeys ?? new()).Contains("quest")) return false;          // jeu du casque Meta Quest : jamais grisé comme « pas installé sur ce PC »
            if ((Platforms ?? new()).Any(Pc) || (PlatKeys ?? new()).Any(Pc)) return true;
            return (Platforms == null || Platforms.Count == 0) && ((Slug ?? "").StartsWith("loc-") || SteamApp > 0);
        }
    }
    [JsonIgnore] public BitmapSource CoverShown
    {
        get
        {
            if (_cover == null || !NotInstalled) return _cover;
            if (_gray != null) return _gray;
            try { var g = new FormatConvertedBitmap(_cover, PixelFormats.Gray8, null, 0); g.Freeze(); _gray = g; return g; } catch { return _cover; }
        }
    }
    /// <summary>Jaquette nettement plus large qu'un 2:3 (boîtier carré, pochette) : affichée entière sur fond flouté au lieu d'être rognée.</summary>
    bool CoverWide => _cover != null && _cover.PixelHeight > 0 && (double)_cover.PixelWidth / _cover.PixelHeight > 0.8;
    [JsonIgnore] public Visibility CoverWideVisibility => CoverWide ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility CoverTallVisibility => _cover != null && !CoverWide ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility NoCoverVisibility => _cover == null ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility FallbackVisibility => _cover == null && _landscape != null ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility PlaceholderVisibility => _cover == null && _landscape == null ? Visibility.Visible : Visibility.Collapsed;
    // lancement : identifiant Steam du jeu s'il est installé sur ce PC (0 = non lançable)
    int _steamLaunch;
    [JsonIgnore] public int SteamLaunchId { get => _steamLaunch; set { if (_steamLaunch == value) return; _steamLaunch = value; N(nameof(SteamLaunchId), nameof(LaunchVisibility), nameof(CoverShown)); } }
    List<string> _platKeys = new();
    /// <summary>Noms des collections-plateformes où j'ai ce jeu (un par logo différent) : petits logos sur la jaquette.</summary>
    [JsonIgnore] public List<string> PlatKeys { get => _platKeys; set { _platKeys = value ?? new(); N(nameof(PlatKeys)); } }
    List<LaunchOption> _extra = new();
    [JsonIgnore] public List<LaunchOption> ExtraLaunch { get => _extra; set { _extra = value ?? new(); N(nameof(ExtraLaunch), nameof(LaunchVisibility), nameof(CoverShown)); } }
    string _epicLaunch;
    [JsonIgnore] public string EpicLaunchUri { get => _epicLaunch; set { if (_epicLaunch == value) return; _epicLaunch = value; N(nameof(EpicLaunchUri), nameof(LaunchVisibility), nameof(CoverShown)); } }
    [JsonIgnore] public Visibility LaunchVisibility => _steamLaunch > 0 || !string.IsNullOrEmpty(_epicLaunch) || _extra.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility BeatVisibility => _status == "beat" ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility StatusBarVisibility => string.IsNullOrEmpty(_status) ? Visibility.Collapsed : Visibility.Visible;
    [JsonIgnore] public string StatusLabel => Statuts.Label(_status).ToUpperInvariant();
    static readonly Dictionary<string, Brush> BrushCache = new();
    [JsonIgnore] public Brush StatusBrush
    {
        get
        {
            var hex = Statuts.Color(_status);
            lock (BrushCache)
            {
                if (!BrushCache.TryGetValue(hex, out var b))
                {
                    var sb = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                    sb.Freeze();
                    BrushCache[hex] = b = sb;
                }
                return b;
            }
        }
    }
    [JsonIgnore] public string PlatformsText => Platforms.Count > 0 ? string.Join(" · ", Platforms.Take(8)) : " ";
    [JsonIgnore] public string InLibraryText => string.IsNullOrEmpty(_status) ? " " : "✔ Dans ma bibliothèque : " + Statuts.Label(_status);
    public void Refresh() => N(nameof(InLibraryText), nameof(StatusLabel), nameof(StatusBrush), nameof(StatusBarVisibility), nameof(BeatVisibility));
    bool _sel;
    /// <summary>Jeu coché dans la bibliothèque (Ctrl + clic) pour une action groupée.</summary>
    [JsonIgnore] public bool Selected { get => _sel; set { if (_sel == value) return; _sel = value; N(nameof(Selected), nameof(SelectedVisibility)); } }
    [JsonIgnore] public Visibility SelectedVisibility => _sel ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility RatingVisibility => Rating.GetValueOrDefault() > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public string RatingText => $"IGDB {Rating.GetValueOrDefault() * 20:0}";          // note IGDB sur 100 (stockée sur 5)
    [JsonIgnore] public string RatingNumber => $"{Rating.GetValueOrDefault() * 20:0}";
    static readonly Brush RGood = Frz(0x4a, 0xde, 0x80), RMid = Frz(0xfa, 0xcc, 0x15), RBad = Frz(0xf8, 0x71, 0x71);
    static Brush Frz(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    [JsonIgnore] public Brush RatingBrush => Rating.GetValueOrDefault() * 20 >= 75 ? RGood : Rating.GetValueOrDefault() * 20 >= 50 ? RMid : RBad;

    [JsonIgnore] public static Func<Game, string> PlayTimeHook;

    [JsonIgnore]
    public string Subtitle
    {
        get
        {
            var year = (Released ?? "").Length >= 4 ? Released.Substring(0, 4) : "";
            var genre = Genres.Count > 0 ? Fr.Genre(Genres[0]) : "";
            string play = null; try { var t = PlayTimeHook?.Invoke(this); if (!string.IsNullOrEmpty(t)) play = "⏱ " + t; } catch { }          // temps de jeu de ce jeu
            var s = string.Join(" · ", new[] { year, genre, play }.Where(x => !string.IsNullOrEmpty(x)));
            return s == "" ? " " : s;
        }
    }

    /// <summary>Le temps de jeu a changé : la ligne « année · genre · ⏱ temps » de la jaquette se recalcule.</summary>
    public void RefreshSubtitle() => N(nameof(Subtitle));

    public Game CloneForLibrary() => new Game
    {
        Id = Id, Name = Name, Slug = Slug, Image = Image, Released = Released, Rating = Rating,
        Genres = new List<string>(Genres), Platforms = new List<string>(Platforms),
        Added = Fr.Now, Cover = Cover, Landscape = Landscape, CoverChecked = CoverChecked, SteamApp = SteamApp,
    };
}

public static class Json
{
    public static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static T Read<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Opts); }
        catch { return null; }
    }

    public static void Write(string path, object obj)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(obj, Opts));
        File.Move(tmp, path, true);
    }
}

public class Config
{
    [JsonPropertyName("api_key")] public string ApiKey { get; set; } = "";
    [JsonPropertyName("token")] public string Token { get; set; } = "";
    [JsonPropertyName("user")] public string User { get; set; } = "";
    [JsonPropertyName("pseudo")] public string Pseudo { get; set; } = "";
    [JsonPropertyName("sgdb_key")] public string SgdbKey { get; set; } = "";
    [JsonPropertyName("sgdb_first")] public bool SgdbFirst { get; set; } = true;
    [JsonPropertyName("igdb_id")] public string IgdbId { get; set; } = "";
    [JsonPropertyName("igdb_secret")] public string IgdbSecret { get; set; } = "";
    [JsonPropertyName("rawg_key")] public string RawgKey { get; set; } = "";
    [JsonPropertyName("meta_site")] public string MetaSite { get; set; } = "all";
    [JsonPropertyName("igdb_first")] public bool IgdbFirst { get; set; } = true;
    [JsonPropertyName("excluded")] public List<string> Excluded { get; set; } = new();      // liste d'exclusion : jamais (ré)importés
    [JsonPropertyName("gogdl_path")] public string GogdlPath { get; set; } = "";
    [JsonPropertyName("legendary_path")] public string LegendaryPath { get; set; } = "";
    [JsonPropertyName("nile_path")] public string NilePath { get; set; } = @"C:\Outils\nile.exe.exe";
    [JsonPropertyName("desc_igdb_v1")] public bool DescIgdbMigrated { get; set; }        // descriptions automatiques anciennes (Steam / Wikipédia) effacées une fois : IGDB les refournit
    [JsonPropertyName("home_wallpaper")] public string HomeWallpaper { get; set; } = "";        // "" = images de mes jeux, "none" = aucun, sinon chemin d'une image
    [JsonPropertyName("play_manual")] public Dictionary<string, double> PlayManual { get; set; } = new();          // temps de jeu saisi à la main (minutes)
    [JsonPropertyName("play_manual_base")] public Dictionary<string, double> PlayManualBase { get; set; } = new();      // temps calculé automatiquement au moment de la saisie
    [JsonPropertyName("play_min")] public Dictionary<string, double> PlayMin { get; set; } = new();        // minutes jouées depuis Sanctuary
    [JsonPropertyName("play_count")] public Dictionary<string, int> PlayCount { get; set; } = new();       // nombre de lancements
    [JsonPropertyName("backup_dir")] public string BackupDir { get; set; } = "";
    [JsonPropertyName("ps3_trophy_links")] public Dictionary<string, string> Ps3TrophyLinks { get; set; } = new();     // nom du jeu (normalisé) -> dossier de trophées RPCS3 choisi à la main
    [JsonPropertyName("recomp_dir")] public string RecompDir { get; set; } = "";     // dossier de mes jeux recompilés (vide = F:\Recompilation)
    [JsonPropertyName("ds4_auto")] public bool Ds4Auto { get; set; }          // lancer DS4Windows avec Sanctuary
    [JsonPropertyName("backup_auto")] public bool BackupAuto { get; set; } = true;
    [JsonPropertyName("backup_last")] public double BackupLast { get; set; }
    [JsonPropertyName("itad_key")] public string ItadKey { get; set; } = "";          // clé API IsThereAnyDeal (gratuite) pour les prix de la page de jeu
    [JsonPropertyName("price_max")] public Dictionary<string, double> PriceMax { get; set; } = new();          // prix maximum voulu par jeu (identifiant du jeu -> euros) : l'alerte ne se déclenche qu'en dessous
    [JsonPropertyName("gg_key")] public string GgKey { get; set; } = "";          // clé API GG.deals (gratuite) : prix en boutiques officielles et de clés, plus bas historique
    [JsonPropertyName("itad_ids")] public Dictionary<string, string> ItadIds { get; set; } = new();       // identifiant du jeu -> identifiant IsThereAnyDeal
    [JsonPropertyName("free_claimed")] public List<string> FreeClaimed { get; set; } = new();        // jeux gratuits déjà récupérés (clé = nom normalisé)
    [JsonPropertyName("last_played")] public Dictionary<string, double> LastPlayed { get; set; } = new();        // identifiant du jeu -> date du dernier lancement
    [JsonPropertyName("install_ask")] public bool InstallAsk { get; set; } = true;        // demander le disque à chaque installation (Epic, Amazon, GOG)
    [JsonPropertyName("install_root")] public string InstallRoot { get; set; } = "";        // disque / dossier où installer les jeux Epic, Amazon et GOG (vide = automatique)
    [JsonPropertyName("big_music")] public string BigMusic { get; set; } = "";
    [JsonPropertyName("big_music_on")] public bool BigMusicOn { get; set; } = true;          // petite musique d'ambiance du Big Picture
    [JsonPropertyName("aban_games")] public string AbanGames { get; set; } = "";        // Abandonware : dossier des jeux décompressés (vide = H:\Abandonware, sinon dossier de Sanctuary)
    [JsonPropertyName("aban_dl")] public string AbanDl { get; set; } = "";        // Abandonware : dossier des archives téléchargées (vide = Téléchargements de Windows)
    [JsonPropertyName("dosbox_exe")] public string DosBoxExe { get; set; } = "";        // DOSBox / DOSBox Staging / DOSBox-X (vide = détection automatique)
    [JsonPropertyName("dosbox_args")] public string DosBoxArgs { get; set; } = "";        // options ajoutées au lancement DOSBox (ex. -fullscreen)
    [JsonPropertyName("aban_extract")] public bool AbanExtract { get; set; } = true;        // décompresser les archives automatiquement
    [JsonPropertyName("aban_delzip")] public bool AbanDelZip { get; set; }        // supprimer l'archive après décompression
    [JsonPropertyName("aban_addlib")] public bool AbanAddLib { get; set; } = true;        // ajouter le jeu à la bibliothèque après téléchargement
    [JsonPropertyName("rpcs3_path")] public string Rpcs3Path { get; set; } = "";
    [JsonPropertyName("xbl_key")] public string XblKey { get; set; } = "";
    [JsonPropertyName("bp_deck")] public bool BigDeck { get; set; } = true;        // Big Picture façon Steam Deck : démarre sur les jeux récents, boutons JOUER / Fiche sous le titre (F8 pour changer)
    [JsonPropertyName("bp_windowed")] public bool BigWindowed { get; set; }        // Big Picture en fenêtre (F11 pour changer)
    [JsonPropertyName("rom_root")] public string RomRoot { get; set; } = "";        // dossier des ROM / ISO (PS1, PS2, PSP, SNES, Wii) ; vide = F:\
    [JsonPropertyName("rom_dirs")] public Dictionary<string, string> RomDirs { get; set; } = new();     // console -> dossier de ROM choisi
    [JsonPropertyName("emu_exes")] public Dictionary<string, string> EmuExes { get; set; } = new();     // console -> émulateur choisi
    [JsonPropertyName("rpcs3_iso_path")] public string Rpcs3IsoPath { get; set; } = "";
    [JsonPropertyName("emu_menu_keys")] public Dictionary<string, string> EmuMenuKeys { get; set; } = new();          // touche du menu d'un émulateur : { "rpcs3": "f1" }
    [JsonPropertyName("steam_key")] public string SteamKey { get; set; } = "";
    [JsonPropertyName("steam_user")] public string SteamUser { get; set; } = "";
    [JsonPropertyName("openxbl_key")] public string OpenXblKey { get; set; } = "";        // clé OpenXBL (xbl.io, gratuite) : amis Xbox
    [JsonPropertyName("ra_user")] public string RaUser { get; set; } = "";
    [JsonPropertyName("ra_key")] public string RaKey { get; set; } = "";
    [JsonPropertyName("exophase_user")] public string ExophaseUser { get; set; } = "";
    [JsonPropertyName("fullscreen")] public bool Fullscreen { get; set; } = true;
    [JsonPropertyName("hide_owned")] public bool HideOwned { get; set; } = true;
    /// <summary>Jeux par ligne dans Ma bibliothèque : 0 = taille normale.</summary>
    [JsonPropertyName("lib_cols")] public int LibCols { get; set; }
    [JsonPropertyName("indie_client")] public bool IndieClient { get; set; } = true;          // INSTALLER IndieGala ouvre IGClient (faux = fenêtre Sanctuary, session conservée)
    [JsonPropertyName("auto_sync")] public bool AutoSync { get; set; } = true;
    [JsonPropertyName("deepl_key")] public string DeeplKey { get; set; } = "";
    [JsonPropertyName("translate")] public bool Translate { get; set; } = true;
    [JsonPropertyName("pad_combo")] public int PadCombo { get; set; } = 4;        // 0 = Vue + Menu / bouton Xbox, 1 = LB + RB + Menu, 3 = L3 + R3 maintenus 1 s, 4 = Vue + B maintenus 1 s, 2 = aucune combinaison (raccourci / ligne de commande seulement)
    [JsonPropertyName("pads")] public List<PadReg> Pads { get; set; } = new();     // manettes enregistrées
    [JsonPropertyName("ps3_pad_mask")] public int Ps3PadMask { get; set; }        // combinaison pour ouvrir le Big Picture pendant RPCS3 (0 = LB + RB + R3)
    [JsonPropertyName("pad_mask")] public int PadMask { get; set; }        // combinaison personnalisée (mode 5) : boutons XInput + LT 0x10000 + RT 0x20000
    [JsonPropertyName("media_full")] public bool MediaFull { get; set; }
    [JsonPropertyName("run_bg")] public bool RunInBackground { get; set; } = true;
    [JsonPropertyName("wiimote_overlay")] public string WiimoteOverlay { get; set; } = "1+2";          // bouton de la Wiimote qui ouvre l'overlay pendant un jeu : 1, 2, plus, minus (Accueil reste au jeu : menu Wii)
    [JsonPropertyName("pad_windows")] public bool PadWindows { get; set; }                     // la manette pilote la souris dans tout Windows (hors jeux plein écran)
    [JsonPropertyName("ov_pause")] public bool OverlayPause { get; set; } = true;                       // jeu PC mis en pause (processus gelé) pendant l'overlay
    [JsonPropertyName("ov_iso")] public bool PadIsolation { get; set; }                       // isolation de la manette pendant l'overlay (ViGEmBus + HidHide)
    [JsonPropertyName("autostart")] public bool AutoStartWindows { get; set; } = true;
    [JsonPropertyName("autostart_init")] public bool AutoStartInit { get; set; }
    [JsonPropertyName("saved_filters")] public List<FilterSpec> SavedFilters { get; set; } = new();

    // identifiants IGDB fournis avec le logiciel (fichier secrets.json à la racine du projet, intégré à l'exe, non versionné) :
    // utilisés tant que l'utilisateur n'en saisit pas d'autres dans Paramètres
    static (string Id, string Secret) EmbeddedIgdb()
    {
        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("secrets.json", StringComparison.OrdinalIgnoreCase));
            if (name == null) return ("", "");
            using var st = asm.GetManifestResourceStream(name);
            using var doc = JsonDocument.Parse(st);
            string G(string k) => doc.RootElement.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
            return (G("igdb_id"), G("igdb_secret"));
        }
        catch { return ("", ""); }
    }

    public static Config Load()
    {
        var c = Json.Read<Config>(Paths.CfgFile) ?? new Config();
        if (string.IsNullOrWhiteSpace(c.IgdbId) || string.IsNullOrWhiteSpace(c.IgdbSecret)) { var e = EmbeddedIgdb(); c.IgdbId = e.Id; c.IgdbSecret = e.Secret; }
        return c;
    }
    public void Save() => Json.Write(Paths.CfgFile, this);
}

/// <summary>Un filtre de bibliothèque (enregistrable sous un nom).</summary>
public class FilterSpec
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; }
    [JsonPropertyName("genre")] public string Genre { get; set; }
    [JsonPropertyName("platform")] public string Platform { get; set; }
    [JsonPropertyName("year_from")] public int? YearFrom { get; set; }
    [JsonPropertyName("year_to")] public int? YearTo { get; set; }
    [JsonPropertyName("min_rawg")] public double MinRawg { get; set; }
    [JsonPropertyName("min_mine")] public int MinMine { get; set; }
    [JsonPropertyName("sel")] public Dictionary<string, List<string>> Sel { get; set; }      // cases cochées du panneau de filtres : section -> valeurs (OU dans une section, ET entre sections)
    [JsonIgnore] public static Func<string, Game, IEnumerable<string>> ValuesOf { get; set; }          // valeurs d'un jeu pour une section (genres, studios…), fournie par la fenêtre principale
    [JsonIgnore] Dictionary<string, HashSet<string>> selSets;
    [JsonPropertyName("rank_by")] public int RankBy { get; set; }     // 0 = aucun, 1 = ma note, 2 = note IGDB
    [JsonPropertyName("top_n")] public int TopN { get; set; }         // 0 = tous

    static int YearOf(Game g) =>
        (g.Released ?? "").Length >= 4 && int.TryParse(g.Released.Substring(0, 4), out var y) ? y : 0;

    [JsonIgnore] public static Func<string, HashSet<int>> PlatformResolver { get; set; }
    [JsonIgnore] public Func<Game, bool> Extra { get; set; }   // filtre supplémentaire (boutique PC choisie)
    [JsonIgnore] public string Brand { get; set; }      // marque (PlayStation, Xbox, Nintendo, PC, Rétro) — vignettes de la bibliothèque

    /// <summary>Tranche du nombre maximum de joueurs : 1 = un joueur, 2 = deux, 4 = trois ou quatre, 8 = plus de quatre, 0 = inconnu.</summary>
    public static int BucketOf(Game g)
    {
        int mx = g.PlayersMax;
        if (mx <= 0 && g.ModesChecked && g.ModesBits != 0 && (g.ModesBits & 124) == 0) mx = 1;          // solo seul : 1 joueur
        return mx <= 0 ? 0 : mx == 1 ? 1 : mx == 2 ? 2 : mx <= 4 ? 4 : 8;
    }
    public static bool IsInstalled(Game g) => g.LaunchVisibility == Visibility.Visible;

    public bool Matches(Game g)
    {
        if (Extra != null && !Extra(g)) return false;
        if (Brand == "Consoles") { if (!g.Platforms.Any(p => MainWindow.FamilyOf(p) is "PlayStation" or "Xbox" or "Nintendo" or "Rétro" or "Réalité virtuelle")) return false; }
        else if (!string.IsNullOrEmpty(Brand) && !g.Platforms.Any(p => MainWindow.FamilyOf(p) == Brand)) return false;
        if (Status == "col") { if (g.Status == "toplay") return false; }   // ma collection = tout sauf la liste de souhaits
        else if (!string.IsNullOrEmpty(Status) && Status != "all" && g.Status != Status) return false;
        if (!string.IsNullOrEmpty(Genre) && !g.Genres.Contains(Genre)) return false;
        if (!string.IsNullOrEmpty(Platform))
        {
            var ids = PlatformResolver?.Invoke(Platform);     // plateforme = une de mes collections
            if (ids != null ? !ids.Contains(g.Id) : !g.Platforms.Contains(Platform)) return false;
        }
        int year = YearOf(g);
        if (YearFrom.HasValue && (year == 0 || year < YearFrom.Value)) return false;
        if (YearTo.HasValue && (year == 0 || year > YearTo.Value)) return false;
        if (MinRawg > 0 && g.Rating.GetValueOrDefault() < MinRawg) return false;
        if (MinMine > 0 && g.MyRating < MinMine) return false;
        if (Sel != null && Sel.Count > 0 && ValuesOf != null)
        {
            selSets ??= Sel.Where(kv => kv.Value != null && kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet());
            foreach (var kv in selSets) if (!ValuesOf(kv.Key, g).Any(kv.Value.Contains)) return false;
        }
        return true;
    }
}

public class Library
{
    [JsonPropertyName("games")] public Dictionary<string, Game> Games { get; set; } = new();
    [JsonPropertyName("tombstones")] public List<int> Tombstones { get; set; } = new();
    [JsonPropertyName("last_sync")] public double LastSync { get; set; }

    [JsonIgnore] public readonly object Lock = new();

    public static Library Load()
    {
        var lib = Json.Read<Library>(Paths.LibFile);
        if (lib == null || lib.Games == null || lib.Games.Count == 0)
        {
            // ancien format v1 : { "id": {entrée}, ... } sans clé "games"
            var old = Json.Read<Dictionary<string, Game>>(Paths.LibFile);
            if (old != null && old.Values.Any(g => g != null && g.Id != 0 && !string.IsNullOrEmpty(g.Status)))
                lib = new Library { Games = old.Where(kv => kv.Value != null && kv.Value.Id != 0).ToDictionary(kv => kv.Key, kv => kv.Value) };
        }
        lib ??= new Library();
        lib.Games ??= new();
        lib.Tombstones ??= new();
        foreach (var g in lib.Games.Values)
            if (g.Status == "yet" || g.Status == "todo") g.Status = "owned";          // « Non classé » fusionné dans « Pas joué »
        foreach (var g in lib.Games.Values)
        {
            g.Genres ??= new(); g.Platforms ??= new();
            if (g.Added == 0) g.Added = Fr.Now;
        }
        return lib;
    }

    public void Save() { lock (Lock) Json.Write(Paths.LibFile, this); }
}

/// <summary>Une manette enregistrée dans Sanctuary (reconnue par son constructeur / produit, avec un nom au choix).</summary>
public class PadReg
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("driver")] public string Driver { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("open_mask")] public uint OpenMask { get; set; }     // boutons (Windows) qui ouvrent le Big Picture avec cette manette
}
