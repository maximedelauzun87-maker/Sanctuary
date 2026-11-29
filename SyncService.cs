namespace RAWGame;

public class SyncResult
{
    public int Added, Updated, Pushed, Failed, Removed, Stale, RemoteCount;
    public int? Reported;
    public bool Complete = true;
}

/// <summary>
/// Synchronisation avec le compte IGDB. IGDB fait foi : les jeux du compte sont repris tels quels.
/// Seules les modifications faites dans Sanctuary (jeux « modifiés ») sont envoyées à IGDB.
/// Un jeu local absent de IGDB et jamais modifié est considéré comme obsolète et retiré de la bibliothèque locale.
/// </summary>
public static class SyncService
{
    public static async Task<SyncResult> RunAsync(IgdbClient igdb, Library lib, Action<string> log)
    {
        var res = new SyncResult();
        var pull = await igdb.PullLibraryAsync();
        pull.Reported = await igdb.ProfileGamesCountAsync();
        var remote = pull.Games;

        res.RemoteCount = remote.Count;
        res.Reported = pull.Reported;
        res.Complete = pull.Complete;
        log($"{remote.Count} jeux lus sur IGDB" + (pull.Reported != null ? $" (le profil en annonce {pull.Reported})" : ""));
        log("Par statut : " + string.Join(", ", pull.PerStatus.Select(kv => $"{Statuts.Label(kv.Key)} {kv.Value}")));
        foreach (var w in pull.Warnings) log("⚠ " + w);

        // Retirer les jeux obsolètes seulement si la lecture est complète et cohérente avec le profil.
        bool safe = pull.Complete && remote.Count > 0
                    && (pull.Reported == null || remote.Count >= pull.Reported * 0.95);

        List<(int Id, string Status)> todo;
        List<int> toRemove;
        lock (lib.Lock)
        {
            var tomb = new HashSet<int>(lib.Tombstones);
            foreach (var kv in remote)
            {
                int gid = kv.Key;
                var (node, st) = kv.Value;
                if (tomb.Contains(gid)) continue;
                var key = gid.ToString();
                if (!lib.Games.TryGetValue(key, out var loc))
                {
                    var entry = IgdbClient.ParseGame(node);
                    entry.Status = st; entry.Added = Fr.Now;
                    lib.Games[key] = entry; res.Added++;
                }
                else if (loc.Dirty && loc.Status != st)
                {
                    // modification locale prioritaire : elle est envoyée plus bas
                }
                else
                {
                    if (loc.Status != st) { loc.Status = st; res.Updated++; }
                    loc.Dirty = false;
                    var n = IgdbClient.ParseGame(node);
                    if (string.IsNullOrEmpty(loc.Image)) loc.Image = n.Image;
                    if (loc.Genres.Count == 0) loc.Genres = n.Genres;
                    if (loc.Platforms.Count == 0) loc.Platforms = n.Platforms;
                    if (string.IsNullOrEmpty(loc.Slug)) loc.Slug = n.Slug;
                }
            }

            todo = lib.Games.Values
                .Where(x => x.Dirty && (!remote.ContainsKey(x.Id) || remote[x.Id].Status != x.Status))
                .Select(x => (x.Id, x.Status)).ToList();

            if (safe)
            {
                var stale = lib.Games.Values.Where(x => !x.Dirty && !remote.ContainsKey(x.Id)).Select(x => x.Id).ToList();
                foreach (var sid in stale) lib.Games.Remove(sid.ToString());
                res.Stale = stale.Count;
                if (stale.Count > 0) log($"{stale.Count} jeux locaux absents de IGDB ont été retirés.");
            }
            else
            {
                log("Lecture IGDB incomplète ou incohérente : aucun jeu local n'a été retiré.");
            }
            toRemove = tomb.Where(t => remote.ContainsKey(t)).ToList();
        }

        foreach (var (id, st) in todo)                       // envois réseau, hors verrou
        {
            bool ok;
            try { ok = await igdb.PushStatusAsync(id, st); }
            catch (UnauthorizedAccessException) { throw; }
            catch (Exception ex) { log($"Envoi {id} : {ex.Message}"); ok = false; }
            lock (lib.Lock)
            {
                if (ok && lib.Games.TryGetValue(id.ToString(), out var e)) e.Dirty = false;
                if (ok) res.Pushed++; else res.Failed++;
            }
        }

        var removedOk = new HashSet<int>();
        foreach (var id in toRemove)
        {
            try { if (await igdb.RemoveRemoteAsync(id)) { removedOk.Add(id); res.Removed++; } }
            catch (Exception ex) { log($"Suppression {id} : {ex.Message}"); }
        }

        lock (lib.Lock)
        {
            lib.Tombstones = lib.Tombstones.Where(t => remote.ContainsKey(t) && !removedOk.Contains(t)).ToList();
            lib.LastSync = Fr.Now;
        }
        return res;
    }
}
