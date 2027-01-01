using System.IO;

namespace RAWGame;

/// <summary>Une ROM d'émulateur et sa recompilation sont deux fiches séparées : chacune avec sa plateforme, son bouton et ses collections.</summary>
public partial class MainWindow
{
    HashSet<int> recompIdsCache; long recompIdsAt;

    /// <summary>Numéros des jeux rangés dans une collection « Recompilation » (relus au plus toutes les 2 s).</summary>
    internal HashSet<int> RecompIds()
    {
        long now = Environment.TickCount64;
        if (recompIdsCache != null && now - recompIdsAt < 2000) return recompIdsCache;
        var set = new HashSet<int>();
        try { foreach (var c in colStore.Collections.ToList()) if (FamilyOf(c.Name) == "Recompilation") foreach (var x in c.Games.ToList()) set.Add(x.Id); } catch { }
        recompIdsCache = set; recompIdsAt = now; return set;
    }

    internal bool IsRecompGame(Game g) => g != null && RecompIds().Contains(g.Id);

    HashSet<int> storeIdsCache; long storeIdsAt;

    /// <summary>Numéros des jeux possédés par une boutique ou une console réelle (Steam, Xbox, PlayStation…), hors émulation et recompilation.</summary>
    HashSet<int> StoreIds()
    {
        long now = Environment.TickCount64;
        if (storeIdsCache != null && now - storeIdsAt < 2000) return storeIdsCache;
        var set = new HashSet<int>();
        try
        {
            foreach (var c in colStore.Collections.ToList())
            {
                var fam = FamilyOf(c.Name);
                if (fam is "Émulation" or "Recompilation" or "Autres" or "Abonnement") continue;
                if (EmuEnabled.Contains(PlatformIcons.KeyOf(c.Name))) continue;          // console réelle que Sanctuary émule aussi (PlayStation 2, N64…) : le même jeu en ROM est la même plateforme, pas une autre version
                foreach (var x in c.Games.ToList()) set.Add(x.Id);
            }
        }
        catch { }
        storeIdsCache = set; storeIdsAt = now; return set;
    }

    /// <summary>Fiche d'un jeu de boutique / console (ex. Banjo-Tooie Xbox) : elle n'est pas la fiche de la ROM du même nom, qui a la sienne.</summary>
    internal bool IsStoreOwned(Game g)
    {
        if (g == null || !StoreIds().Contains(g.Id)) return false;
        try { if (emuCache.Entries.Any(e => e.Game != null && e.Game.Id == g.Id)) return false; } catch { }          // même numéro que la ROM : une seule fiche, on ne sépare pas
        return true;
    }

    /// <summary>Reconnaître un jeu par son nom dans une collection : pas entre une recompilation et une ROM d'émulateur (fiches distinctes).</summary>
    internal bool CollByName(CollectionData c, Game g)
    {
        var fam = FamilyOf(c.Name);
        if (fam == "Recompilation") return SepOverride(g) == false;          // reliée à la main seulement
        if (fam == "Émulation" && SeparatedFromRom(g)) return false;
        return true;
    }

    // ---- choix fait à la main sur la fiche : séparer ou relier une fiche et la ROM / recompilation du même nom
    static string SepFile => Path.Combine(Paths.Data, "fiches_liees.json");
    Dictionary<string, bool> sepMap;
    Dictionary<string, bool> SepMap()
    {
        if (sepMap != null) return sepMap;
        try { sepMap = Json.Read<Dictionary<string, bool>>(SepFile) ?? new Dictionary<string, bool>(); } catch { sepMap = new Dictionary<string, bool>(); }
        return sepMap;
    }

    /// <summary>true = séparée à la main, false = reliée à la main, null = règle automatique.</summary>
    internal bool? SepOverride(Game g) => g != null && SepMap().TryGetValue(g.Id.ToString(), out var v) ? v : null;

    internal bool SeparatedFromRom(Game g) => SepOverride(g) ?? AutoSeparated(g);

    /// <summary>Règle automatique. Une fiche que la ROM utilise déjà (même numéro IGDB) reste la fiche de la ROM, même si elle traîne encore dans la collection Recompilation : le balayage en fait une fiche à part ensuite.</summary>
    bool AutoSeparated(Game g)
    {
        bool romOwns = false;
        try { romOwns = g != null && emuCache.Entries.Any(e => e.Game != null && e.Game.Id == g.Id); } catch { }
        bool hasOwnRecomp = false;          // la recompilation a déjà sa propre fiche à part : celle-ci est donc la fiche de la ROM
        try { if (g != null && IsRecompGame(g)) { int rid = LocalId(g.Name + "|recomp"); hasOwnRecomp = rid != g.Id && RecompIds().Contains(rid); } } catch { }
        return (IsRecompGame(g) && !romOwns && !hasOwnRecomp) || IsStoreOwned(g);
    }

    /// <summary>Le jeu a-t-il un homonyme (ROM d'émulateur, recompilation, autre fiche) avec lequel la fiche peut être séparée ou reliée ?</summary>
    internal bool HasNameMate(Game g)
    {
        try
        {
            if (g == null) return false;
            if (EmuEntryOfCore(g) != null) return true;
            var n = NormName(g.Name); if (n.Length < 3) return false;
            lock (lib.Lock) if (lib.Games.Values.Any(x => x.Id != g.Id && NormName(x.Name) == n)) return true;
            return colStore.Collections.Any(c => c.Games.Any(x => x.Id != g.Id && NormName(x.Name) == n));
        }
        catch { return false; }
    }

    string romDiagSig;
    /// <summary>Journal : pour chaque jeu à ROM qui a plusieurs fiches de même début de titre, la liste des fiches (numéro, plateformes, collections, ROM reconnue). Écrit seulement quand ça change.</summary>
    void RomDupDiag()
    {
        var sb = new System.Text.StringBuilder();
        List<Game> all; lock (lib.Lock) all = lib.Games.Values.ToList();
        foreach (var t in emuCache.Entries.Select(e => NormName(e.Title)).Where(n => n.Length >= 3).Distinct().Take(400))
        {
            var fs = all.Where(x => { var nn = NormName(x.Name); return nn == t || nn.StartsWith(t); }).Take(8).ToList();
            if (fs.Count < 2) continue;
            sb.Append("\n  « ").Append(t).Append(" » :");
            foreach (var f in fs)
            {
                var cols = string.Join("/", colStore.Collections.Where(c => c.Games.Any(x => x.Id == f.Id)).Select(c => c.Shown).Take(5));
                var ee = EmuEntryOfCore(f);
                sb.Append("\n    n° ").Append(f.Id).Append(" « ").Append(f.Name).Append(" » ").Append(string.Join(",", (f.Platforms ?? new List<string>()).Take(3)))
                  .Append(" · collections [").Append(cols).Append("] · ROM ").Append(ee?.Console ?? "non")
                  .Append(SeparatedFromRom(f) ? " · séparée" : "").Append(IsRecompGame(f) ? " · recompilation" : "");
            }
        }
        var txt = sb.ToString();
        if (txt.Length == 0 || txt == romDiagSig) return;
        romDiagSig = txt; LogAdd("Fiches de même titre (ROM) :" + txt);
    }

    internal void SetSeparated(Game g, bool separate)
    {
        try
        {
            var m = SepMap();
            bool auto = AutoSeparated(g);
            if (separate == auto) m.Remove(g.Id.ToString()); else m[g.Id.ToString()] = separate;          // retour à la règle automatique quand le choix lui est égal
            Json.Write(SepFile, m);
            recompIdsCache = null; storeIdsCache = null; platKeyMap = null;
            lock (emuOfCache) emuOfCache.Clear();
            ApplyLaunch(g);
            var ee = EmuEntryOf(g);
            string rom = ee != null ? $"ROM {ee.Console.ToUpperInvariant()} « {Path.GetFileName(ee.Path)} » reconnue" : "aucune ROM reconnue pour ce nom";
            LogAdd($"Fiche « {g.Name} » (n° {g.Id}) : {(separate ? "séparée" : "reliée")} ; {rom} ; recompilation : {(IsRecompGame(g) ? "oui" : "non")} ; cible manuelle : {(string.IsNullOrWhiteSpace(MetaOverrides.Get(g.Id)?.Target) ? "non" : "oui")}.");
            RefreshLibrary();
            SetStatus((separate ? $"« {g.Name} » : fiche séparée de la ROM / recompilation du même nom." : $"« {g.Name} » : fiche reliée à la ROM / recompilation du même nom.") + " " + rom + ".");
        }
        catch (Exception ex) { LogAdd("Fiche séparée / reliée : " + ex.Message); }
    }

    /// <summary>Un jeu de la collection Recompilation qui a aussi une ROM d'émulateur : sa recompilation devient une fiche à part (l'exécutable y est déplacé), la fiche de la ROM garde l'émulateur.</summary>
    void RecompSeparateSweep()
    {
        try { RomDupDiag(); } catch { }
        var moved = new List<string>();
        foreach (var c in colStore.Collections.Where(k => FamilyOf(k.Name) == "Recompilation").ToList())
        {
            foreach (var x in c.Games.ToList())
            {
                Game old; lock (lib.Lock) lib.Games.TryGetValue(x.Id.ToString(), out old);
                if (old == null || EmuEntryOfCore(old) == null) continue;          // EmuEntryOfCore : sans l'exception « recompilation », pour voir la ROM du même nom
                var me = MetaOverrides.Get(old.Id); var target = me?.Target;
                if (string.IsNullOrWhiteSpace(target)) continue;
                int nid = LocalId(old.Name + "|recomp");
                if (nid == old.Id) continue;          // c'est déjà la fiche de recompilation : on ne la sépare pas d'elle-même (son exécutable serait effacé)
                Game ng;
                lock (lib.Lock)
                {
                    if (!lib.Games.TryGetValue(nid.ToString(), out ng))
                    {
                        ng = old.CloneForLibrary(); ng.Id = nid; ng.Slug = "loc-" + Math.Abs(nid); ng.Platforms = new List<string> { "PC" };
                        ng.Status = string.IsNullOrEmpty(old.Status) || old.Status == "toplay" ? "owned" : old.Status;
                        if (ng.Added <= 0) ng.Added = Fr.Now;
                        lib.Games[nid.ToString()] = ng;
                    }
                    old.Platforms?.Remove("PC"); old.Dirty = true;
                }
                var nme = MetaOverrides.Get(nid) ?? new MetaEdit(); nme.Target = target; MetaOverrides.Set(nid, nme);
                me.Target = null; MetaOverrides.Set(old.Id, me);
                c.Games.RemoveAll(g => g.Id == old.Id); c.Games.Add(ng.CloneForLibrary());
                moved.Add(old.Name);
            }
        }
        if (moved.Count == 0) return;
        recompIdsCache = null; platKeyMap = null;
        try { lib.Save(); colStore.Save(); } catch { }
        LogAdd("Recompilation : " + moved.Count + " fiche(s) séparée(s) de leur ROM d'émulateur : " + string.Join(", ", moved.Take(10)) + ".");
    }
}
