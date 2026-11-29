// UbiLibrary - version fichier unique : copie ce fichier dans ton projet Sanctuary (aucune DLL a ajouter).
// Necessite : System.Security (NET Framework) ou le package System.Security.Cryptography.ProtectedData (.NET 5+).
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Microsoft.Win32;

namespace UbiLibrary
{
    // Modele interne (le modele public est UbisoftGame)
    internal class UbiGame
    {
        public string Id = "";
        public string InstallId = "";
        public string Nom = "";
        public string Dossier = "";
        public string Plateforme = "Ubisoft Connect";
        public bool Installe;
        public bool Possede;
    }

    // Lecture du cache Ubisoft Connect (meme principe que l'extension Ubisoft de Playnite)
    internal static class Moteur
    {
        public static string DossierLanceur = "";
        public static string FichierConfig = "";
        public static long TailleConfig = 0;
        public static int NbBlocs = 0;
        public static string ModeLecture = "";
        public static bool CacheUtilisateur = false;
        public static string SourceCache = "";
        public static string ErreurCache = "";
        public static List<string> Echantillons = new List<string>();
        public static Dictionary<string, string> Installs = new Dictionary<string, string>();

        public static string TrouverLanceur()
        {
            foreach (RegistryView v in new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v))
                    using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher"))
                    {
                        if (k == null) continue;
                        string d = k.GetValue("InstallDir") as string;
                        if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
                    }
                }
                catch { }
            }
            string[] defauts = new string[] {
                @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\",
                @"C:\Program Files\Ubisoft\Ubisoft Game Launcher\"
            };
            foreach (string d in defauts)
                if (Directory.Exists(d)) return d;
            return "";
        }

        public static Dictionary<string, string> LireInstalls()
        {
            Dictionary<string, string> res = new Dictionary<string, string>();
            foreach (RegistryView v in new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v))
                    using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs"))
                    {
                        if (k == null) continue;
                        foreach (string id in k.GetSubKeyNames())
                        {
                            using (RegistryKey s = k.OpenSubKey(id))
                            {
                                string dir = (s == null) ? null : s.GetValue("InstallDir") as string;
                                if (!string.IsNullOrEmpty(dir) && !res.ContainsKey(id)) res[id] = dir;
                            }
                        }
                    }
                }
                catch { }
            }
            return res;
        }

        static string Premier(string s, string pattern)
        {
            Match m = Regex.Match(s, pattern);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        static string Nettoyer(string s)
        {
            if (s == null) return null;
            return s.Trim().Trim('"', '\'').Trim();
        }

        static byte[] LireFichier(string chemin)
        {
            using (FileStream fs = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] data = new byte[fs.Length];
                int lu = 0;
                while (lu < data.Length)
                {
                    int n = fs.Read(data, lu, data.Length - lu);
                    if (n <= 0) break;
                    lu += n;
                }
                return data;
            }
        }

        static ulong LireVarint(byte[] d, ref int p)
        {
            ulong r = 0;
            int shift = 0;
            while (p < d.Length)
            {
                byte b = d[p++];
                r |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return r;
                shift += 7;
                if (shift > 63) break;
            }
            throw new InvalidDataException("varint invalide");
        }

        static string[] ParseEnveloppe(byte[] d)
        {
            List<string> res = new List<string>();
            try
            {
                int p = 0;
                while (p < d.Length)
                {
                    ulong tag = LireVarint(d, ref p);
                    int champ = (int)(tag >> 3);
                    int type = (int)(tag & 7);
                    if (type == 2)
                    {
                        int len = (int)LireVarint(d, ref p);
                        if (len < 0 || p + len > d.Length) break;
                        if (champ == 1)
                        {
                            string e = ParseEntree(d, p, p + len);
                            if (e != null) res.Add(e);
                        }
                        p += len;
                    }
                    else if (type == 0) LireVarint(d, ref p);
                    else if (type == 1) p += 8;
                    else if (type == 5) p += 4;
                    else break;
                }
            }
            catch { }
            return res.ToArray();
        }

        static string ParseEntree(byte[] d, int debut, int fin)
        {
            int p = debut;
            ulong id = 0, inst = 0;
            string yaml = null;
            while (p < fin)
            {
                ulong tag = LireVarint(d, ref p);
                int champ = (int)(tag >> 3);
                int type = (int)(tag & 7);
                if (type == 0)
                {
                    ulong v = LireVarint(d, ref p);
                    if (champ == 1) id = v; else if (champ == 2) inst = v;
                }
                else if (type == 2)
                {
                    int len = (int)LireVarint(d, ref p);
                    if (len < 0 || p + len > fin) return null;
                    if (champ == 3) yaml = Encoding.UTF8.GetString(d, p, len);
                    p += len;
                }
                else if (type == 1) p += 8;
                else if (type == 5) p += 4;
                else return null;
            }
            if (yaml == null) return null;
            string tete = "";
            if (id != 0) tete += "uplay_id: " + id + "\r\n";
            if (inst != 0) tete += "install_id: " + inst + "\r\n";
            return tete + yaml;
        }

        class Champ
        {
            public int Num;
            public int Type;
            public ulong Val;
            public int Off;
            public int Len;
        }

        static List<Champ> LireChamps(byte[] d, int debut, int fin)
        {
            List<Champ> res = new List<Champ>();
            int p = debut;
            while (p < fin)
            {
                ulong tag = LireVarint(d, ref p);
                Champ c = new Champ();
                c.Num = (int)(tag >> 3);
                c.Type = (int)(tag & 7);
                if (c.Type == 0) c.Val = LireVarint(d, ref p);
                else if (c.Type == 2)
                {
                    int len = (int)LireVarint(d, ref p);
                    if (len < 0 || p + len > fin) throw new InvalidDataException("longueur protobuf invalide");
                    c.Off = p; c.Len = len; p += len;
                }
                else if (c.Type == 1) p += 8;
                else if (c.Type == 5) p += 4;
                else throw new InvalidDataException("type protobuf invalide");
                res.Add(c);
            }
            return res;
        }

        static Champ Trouver(List<Champ> l, int num)
        {
            foreach (Champ c in l)
                if (c.Num == num && c.Type == 2) return c;
            return null;
        }

        static byte[] AesGcmDechiffrer(byte[] cle, byte[] nonce, byte[] data, int off, int len)
        {
            if (nonce.Length != 12) throw new Exception("taille de nonce non prise en charge : " + nonce.Length);
            byte[] res = new byte[len];
            using (Aes aes = Aes.Create())
            {
                aes.Key = cle;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                using (ICryptoTransform enc = aes.CreateEncryptor())
                {
                    byte[] bloc = new byte[16];
                    byte[] ks = new byte[16];
                    Array.Copy(nonce, bloc, 12);
                    uint compteur = 2;
                    for (int i = 0; i < len; i += 16)
                    {
                        bloc[12] = (byte)(compteur >> 24);
                        bloc[13] = (byte)(compteur >> 16);
                        bloc[14] = (byte)(compteur >> 8);
                        bloc[15] = (byte)compteur;
                        enc.TransformBlock(bloc, 0, 16, ks, 0);
                        int n = Math.Min(16, len - i);
                        for (int j = 0; j < n; j++) res[i + j] = (byte)(data[off + i + j] ^ ks[j]);
                        compteur++;
                    }
                }
            }
            return res;
        }

        static byte[] DecoderVdat(string chemin)
        {
            byte[] d = LireFichier(chemin);
            List<Champ> racine = LireChamps(d, 0, d.Length);
            Champ cc = Trouver(racine, 1);
            if (cc == null) throw new Exception("contenu vdat introuvable");
            List<Champ> contenu = LireChamps(d, cc.Off, cc.Off + cc.Len);
            Champ env = Trouver(contenu, 1);
            Champ chiffre = Trouver(contenu, 2);
            if (env == null || chiffre == null) throw new Exception("enveloppe ou contenu chiffre absent");
            List<Champ> e1 = LireChamps(d, env.Off, env.Off + env.Len);
            Champ info = Trouver(e1, 2);
            if (info == null) throw new Exception("infos de chiffrement absentes");
            List<Champ> inf = LireChamps(d, info.Off, info.Off + info.Len);
            Champ ck = Trouver(inf, 2);
            Champ cn = Trouver(inf, 3);
            Champ ct = Trouver(inf, 4);
            if (ck == null || cn == null || ct == null) throw new Exception("donnees de chiffrement incompletes");
            string cle = Encoding.UTF8.GetString(d, ck.Off, ck.Len);
            string fichierCle = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Ubisoft Game Launcher\store\" + cle + ".bin");
            if (!File.Exists(fichierCle)) throw new Exception("fichier de cle introuvable : " + fichierCle);
            byte[] cleAes = ProtectedData.Unprotect(File.ReadAllBytes(fichierCle), null, DataProtectionScope.CurrentUser);
            byte[] nonce = new byte[cn.Len];
            Array.Copy(d, cn.Off, nonce, 0, cn.Len);
            byte[] clair = AesGcmDechiffrer(cleAes, nonce, d, chiffre.Off, chiffre.Len);
            if (ParseEnveloppe(clair).Length == 0) throw new Exception("dechiffrement invalide (contenu illisible)");
            return clair;
        }

        static byte[] ChargerConfig()
        {
            CacheUtilisateur = false;
            SourceCache = "";
            ErreurCache = "";
            FichierConfig = "";
            string dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Ubisoft Game Launcher\cache\configuration");
            string vdat = Path.Combine(dossier, "configurations.vdat");
            string brut = Path.Combine(dossier, "configurations");
            if (File.Exists(vdat))
            {
                FichierConfig = vdat;
                try
                {
                    byte[] r = DecoderVdat(vdat);
                    CacheUtilisateur = true;
                    SourceCache = "LocalAppData : configurations.vdat (dechiffre)";
                    return r;
                }
                catch (Exception ex) { ErreurCache = "vdat : " + ex.Message; }
            }
            if (File.Exists(brut))
            {
                FichierConfig = brut;
                CacheUtilisateur = true;
                SourceCache = "LocalAppData : configurations";
                return LireFichier(brut);
            }
            if (DossierLanceur.Length > 0)
            {
                string ancien = Path.Combine(DossierLanceur, @"cache\configuration\configurations");
                if (File.Exists(ancien))
                {
                    FichierConfig = ancien;
                    SourceCache = "Program Files : ancien catalogue complet";
                    return LireFichier(ancien);
                }
            }
            return null;
        }

        public static List<UbiGame> Executer()
        {
            DossierLanceur = TrouverLanceur();
            Installs = LireInstalls();
            Echantillons.Clear();
            NbBlocs = 0;
            TailleConfig = 0;

            Dictionary<string, UbiGame> jeux = new Dictionary<string, UbiGame>();

            byte[] data = ChargerConfig();
            if (data != null)
            {
                    TailleConfig = data.Length;
                    string[] blocs = ParseEnveloppe(data);
                    ModeLecture = "protobuf";
                    if (blocs.Length == 0)
                    {
                        ModeLecture = "texte (secours)";
                        blocs = Regex.Split(Encoding.UTF8.GetString(data), @"(?=version:\s*2\.0)");
                    }

                    // ids des DLC (listes "addons") : a ignorer comme jeux
                    HashSet<string> addonIds = new HashSet<string>();
                    foreach (string b in blocs)
                    {
                        if (Regex.IsMatch(b, @"(?m)^\s*is_ulc:\s*(true|yes)", RegexOptions.IgnoreCase))
                        {
                            string uid = Premier(b, @"uplay_id:\s*(\d+)");
                            if (uid != null) addonIds.Add(uid);
                        }
                        Match ma = Regex.Match(b, @"(?s)addons:(.*?)(?=\r?\n {0,2}[A-Za-z_]+:|$)");
                        if (!ma.Success) continue;
                        foreach (Match mi in Regex.Matches(ma.Groups[1].Value, @"\bid:\s*(\d+)"))
                            addonIds.Add(mi.Groups[1].Value);
                    }

                    foreach (string bloc in blocs)
                    {
                        if (bloc.IndexOf("root:") < 0) continue;
                        NbBlocs++;
                        if (Echantillons.Count < 2) Echantillons.Add(bloc.Length > 1500 ? bloc.Substring(0, 1500) : bloc);

                        if (Regex.IsMatch(bloc, @"(?m)^\s*type:\s*dlc", RegexOptions.IgnoreCase)) continue;

                        string id = Premier(bloc, @"uplay_id:\s*(\d+)");
                        if (id == null) id = Premier(bloc, @"Installs\\(\d+)\\InstallDir");
                        if (id == null) continue;
                        if (addonIds.Contains(id)) continue;
                        if (bloc.IndexOf("start_game:") < 0) continue;

                        string nom = Nettoyer(Premier(bloc, @"(?m)^\s{1,4}name:\s*(.+?)\s*$"));
                        if (string.IsNullOrEmpty(nom))
                            nom = Nettoyer(Premier(bloc, @"game_identifier:\s*(.+?)\s*$"));
                        if (string.IsNullOrEmpty(nom)) continue;

                        // le nom est souvent une cle de traduction -> on cherche la vraie valeur
                        string loc = Premier(bloc, @"(?m)^\s+" + Regex.Escape(nom) + @":\s*(.+?)\s*$");
                        if (!string.IsNullOrEmpty(loc))
                        {
                            loc = Nettoyer(loc);
                            if (!string.IsNullOrEmpty(loc)) nom = loc;
                        }
                        else if (Regex.IsMatch(nom, @"^[A-Z0-9_]+$"))
                        {
                            string gi = Nettoyer(Premier(bloc, @"game_identifier:\s*(.+?)\s*$"));
                            if (!string.IsNullOrEmpty(gi)) nom = gi;
                        }

                        UbiGame g = new UbiGame();
                        g.Id = id;
                        g.InstallId = Premier(bloc, @"install_id:\s*(\d+)") ?? "";
                        g.Nom = nom;
                        if (bloc.IndexOf("third_party_platform") >= 0)
                        {
                            string pf = Nettoyer(Premier(bloc, @"third_party_platform:\s*\r?\n\s+name:\s*(.+?)\s*$"));
                            g.Plateforme = string.IsNullOrEmpty(pf) ? "Autre plateforme" : pf + " (via Ubisoft)";
                        }

                        UbiGame existant;
                        if (!jeux.TryGetValue(id, out existant)) jeux[id] = g;
                    }
            }

            // jeux installes
            foreach (KeyValuePair<string, string> kv in Installs)
            {
                bool existe = false;
                try { existe = Directory.Exists(kv.Value); } catch { }
                UbiGame g = null;
                if (!jeux.TryGetValue(kv.Key, out g))
                    g = jeux.Values.FirstOrDefault(x => x.InstallId == kv.Key);
                if (g != null)
                {
                    g.Installe = existe;
                    g.Dossier = existe ? kv.Value : "";
                }
                else if (existe)
                {
                    g = new UbiGame();
                    g.Id = kv.Key;
                    g.Nom = Path.GetFileName(kv.Value.TrimEnd('\\', '/'));
                    g.Plateforme = "Installé (absent du cache)";
                    g.Installe = true;
                    g.Dossier = kv.Value;
                    jeux[kv.Key] = g;
                }
            }

            // cache utilisateur = jeux du compte ; sinon seul "installe" est certain
            foreach (UbiGame jg in jeux.Values)
                jg.Possede = jg.Installe || CacheUtilisateur;

            return jeux.Values.OrderBy(x => x.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}

namespace UbiLibrary
{
    /// <summary>Un jeu Ubisoft Connect.</summary>
    public class UbisoftGame
    {
        /// <summary>Identifiant Ubisoft du jeu (uplay_id).</summary>
        public string Id { get; internal set; }
        /// <summary>Identifiant d'installation (clé du registre), souvent égal à Id.</summary>
        public string InstallId { get; internal set; }
        /// <summary>Nom du jeu.</summary>
        public string Name { get; internal set; }
        /// <summary>« Ubisoft Connect » ou autre plateforme activée via Ubisoft (ex. Steam).</summary>
        public string Platform { get; internal set; }
        /// <summary>Le jeu est installé sur ce PC.</summary>
        public bool IsInstalled { get; internal set; }
        /// <summary>Le jeu fait partie des jeux du compte (voir UbisoftScanResult.IsUserCache).</summary>
        public bool IsOwned { get; internal set; }
        /// <summary>Dossier d'installation (vide si non installé).</summary>
        public string InstallDirectory { get; internal set; }

        /// <summary>Adresse pour lancer le jeu dans Ubisoft Connect.</summary>
        public string LaunchUri { get { return "uplay://launch/" + Id + "/0"; } }
        /// <summary>Adresse pour installer le jeu dans Ubisoft Connect.</summary>
        public string InstallUri { get { return "uplay://install/" + Id; } }

        /// <summary>Nom de la boutique (toujours « Ubisoft Connect »).</summary>
        public string Store { get { return "Ubisoft Connect"; } }
        /// <summary>Clé unique « ubisoft:ID », pratique pour fusionner avec les autres bibliothèques (EA, IndieGala...).</summary>
        public string Key { get { return "ubisoft:" + Id; } }

        public override string ToString()
        {
            return Name + " [" + Id + "] " + (IsInstalled ? "installé" : "non installé");
        }
    }

    /// <summary>Résultat d'un scan.</summary>
    public class UbisoftScanResult
    {
        public UbisoftScanResult()
        {
            Games = new List<UbisoftGame>();
            Source = "";
            Error = "";
            LauncherDirectory = "";
        }

        /// <summary>Tous les jeux lus.</summary>
        public List<UbisoftGame> Games { get; internal set; }
        /// <summary>
        /// true : les jeux viennent du cache de ton compte (donc ce sont tes jeux).
        /// false : seul l'ancien catalogue complet était disponible, IsOwned n'est alors vrai que pour les jeux installés.
        /// </summary>
        public bool IsUserCache { get; internal set; }
        /// <summary>Fichier lu (texte lisible, pour les logs).</summary>
        public string Source { get; internal set; }
        /// <summary>Message d'erreur éventuel (vide si tout va bien).</summary>
        public string Error { get; internal set; }
        /// <summary>Dossier d'Ubisoft Connect (vide si introuvable).</summary>
        public string LauncherDirectory { get; internal set; }

        public IEnumerable<UbisoftGame> Owned { get { return Games.Where(g => g.IsOwned); } }
        public IEnumerable<UbisoftGame> Installed { get { return Games.Where(g => g.IsOwned && g.IsInstalled); } }
        public IEnumerable<UbisoftGame> NotInstalled { get { return Games.Where(g => g.IsOwned && !g.IsInstalled); } }

        /// <summary>Retrouve un jeu par son Id (ou son InstallId). Renvoie null s'il n'existe pas.</summary>
        public UbisoftGame FindById(string id)
        {
            return Games.FirstOrDefault(g => g.Id == id || g.InstallId == id);
        }

        /// <summary>Retrouve un jeu par son nom (sans tenir compte des majuscules). Renvoie null s'il n'existe pas.</summary>
        public UbisoftGame FindByName(string name)
        {
            return Games.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase));
        }

        /// <summary>Le résultat au format JSON (jeux du compte par défaut).</summary>
        public string ToJson(bool onlyOwned = true)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"store\": \"Ubisoft Connect\",\n");
            sb.Append("  \"source\": ").Append(Js(Source)).Append(",\n");
            sb.Append("  \"isUserCache\": ").Append(IsUserCache ? "true" : "false").Append(",\n");
            sb.Append("  \"error\": ").Append(Js(Error)).Append(",\n");
            sb.Append("  \"games\": [\n");
            bool premier = true;
            foreach (UbisoftGame g in Games)
            {
                if (onlyOwned && !g.IsOwned) continue;
                if (!premier) sb.Append(",\n");
                premier = false;
                sb.Append("    { ");
                sb.Append("\"key\": ").Append(Js(g.Key)).Append(", ");
                sb.Append("\"id\": ").Append(Js(g.Id)).Append(", ");
                sb.Append("\"installId\": ").Append(Js(g.InstallId)).Append(", ");
                sb.Append("\"name\": ").Append(Js(g.Name)).Append(", ");
                sb.Append("\"platform\": ").Append(Js(g.Platform)).Append(", ");
                sb.Append("\"owned\": ").Append(g.IsOwned ? "true" : "false").Append(", ");
                sb.Append("\"installed\": ").Append(g.IsInstalled ? "true" : "false").Append(", ");
                sb.Append("\"installDirectory\": ").Append(Js(g.InstallDirectory)).Append(", ");
                sb.Append("\"launchUri\": ").Append(Js(g.LaunchUri)).Append(", ");
                sb.Append("\"installUri\": ").Append(Js(g.InstallUri));
                sb.Append(" }");
            }
            sb.Append("\n  ]\n}\n");
            return sb.ToString();
        }

        static string Js(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < ' ') b.Append("\\u" + ((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            return b.Append('"').ToString();
        }
    }

    /// <summary>Point d'entrée : scan de la bibliothèque Ubisoft Connect.</summary>
    public static class UbisoftLibrary
    {
        static readonly object verrou = new object();


        /// <summary>Scanne la bibliothèque. Ne lance pas d'exception : voir UbisoftScanResult.Error.</summary>
        public static UbisoftScanResult Scan()
        {
            lock (verrou)
            {
                UbisoftScanResult res = new UbisoftScanResult();
                try
                {
                    List<UbiGame> brut = Moteur.Executer();
                    foreach (UbiGame g in brut)
                    {
                        UbisoftGame jeu = new UbisoftGame();
                        jeu.Id = g.Id;
                        jeu.InstallId = g.InstallId;
                        jeu.Name = g.Nom;
                        jeu.Platform = g.Plateforme;
                        jeu.IsInstalled = g.Installe;
                        jeu.IsOwned = g.Possede;
                        jeu.InstallDirectory = g.Dossier ?? "";
                        res.Games.Add(jeu);
                    }
                    res.IsUserCache = Moteur.CacheUtilisateur;
                    res.Source = Moteur.SourceCache;
                    res.LauncherDirectory = Moteur.DossierLanceur;
                    res.Error = Moteur.ErreurCache ?? "";
                    if (res.Games.Count == 0 && res.Error.Length == 0)
                        res.Error = "Aucun jeu trouvé : lance Ubisoft Connect une fois (connecté à ton compte) puis réessaie.";
                }
                catch (Exception ex)
                {
                    res.Error = ex.Message;
                }
                return res;
            }
        }

        /// <summary>Même chose que Scan(), sans bloquer l'interface.</summary>
        public static Task<UbisoftScanResult> ScanAsync()
        {
            return Task.Run(() => Scan());
        }

        /// <summary>Même chose, avec possibilité d'annuler avant le démarrage du scan.</summary>
        public static Task<UbisoftScanResult> ScanAsync(CancellationToken cancellationToken)
        {
            return Task.Run(() => Scan(), cancellationToken);
        }

        /// <summary>Les jeux du compte.</summary>
        public static List<UbisoftGame> GetOwnedGames()
        {
            return Scan().Owned.ToList();
        }



        /// <summary>Scanne puis enregistre le résultat dans un fichier JSON (UTF-8). Renvoie le résultat du scan.</summary>
        public static UbisoftScanResult ExportJson(string path, bool onlyOwned = true)
        {
            UbisoftScanResult r = Scan();
            File.WriteAllText(path, r.ToJson(onlyOwned), new UTF8Encoding(false));
            return r;
        }

        /// <summary>Lance le jeu via Ubisoft Connect.</summary>
        public static void Launch(UbisoftGame game)
        {
            if (game == null) throw new ArgumentNullException("game");
            Ouvrir(game.LaunchUri);
        }

        /// <summary>Demande à Ubisoft Connect d'installer le jeu.</summary>
        public static void Install(UbisoftGame game)
        {
            if (game == null) throw new ArgumentNullException("game");
            Ouvrir(game.InstallUri);
        }

        static void Ouvrir(string uri)
        {
            ProcessStartInfo psi = new ProcessStartInfo(uri);
            psi.UseShellExecute = true;
            Process.Start(psi);
        }
    }
}
