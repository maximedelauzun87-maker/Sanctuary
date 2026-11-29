using System.IO;

namespace RAWGame;

/// <summary>Temps de jeu GOG : lu dans la base de GOG Galaxy (ProgramData\GOG.com\Galaxy\storage\galaxy-2.0.db), uniquement les jeux GOG (clé « gog_… »).</summary>
public partial class MainWindow
{
    Dictionary<string, double> gogTimes; DateTime gogAt = DateTime.MinValue;

    double GogMinutes(Game g)
    {
        try
        {
            if (gogTimes == null || DateTime.Now - gogAt > TimeSpan.FromMinutes(2)) LoadGogTimes();
            return gogTimes != null && gogTimes.TryGetValue(AchLoose(g.Name), out var m) ? m : 0;
        }
        catch { return 0; }
    }

    void LoadGogTimes()
    {
        gogAt = DateTime.Now;
        var res = new Dictionary<string, double>();
        string tmp = null;
        try
        {
            var db = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GOG.com", "Galaxy", "storage", "galaxy-2.0.db");
            if (!File.Exists(db)) { gogTimes = res; return; }
            tmp = Path.Combine(Path.GetTempPath(), "sanctuary_galaxy_" + Guid.NewGuid().ToString("N") + ".db");
            File.Copy(db, tmp, true);                                    // copie : la base est ouverte par GOG Galaxy
            foreach (var ext in new[] { "-wal", "-shm" }) { try { if (File.Exists(db + ext)) File.Copy(db + ext, tmp + ext, true); } catch { } }
            using var cn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + tmp + ";Mode=ReadOnly;Pooling=False");
            cn.Open();
            var mins = new Dictionary<string, double>();
            using (var c = cn.CreateCommand())
            {
                c.CommandText = "SELECT releaseKey, SUM(minutesInGame) FROM GameTimes WHERE releaseKey LIKE 'gog\\_%' ESCAPE '\\' GROUP BY releaseKey";
                using var r = c.ExecuteReader();
                while (r.Read()) mins[r.GetString(0)] = r.IsDBNull(1) ? 0 : Convert.ToDouble(r.GetValue(1));
            }
            using (var c = cn.CreateCommand())
            {
                c.CommandText = "SELECT gp.releaseKey, gp.value FROM GamePieces gp JOIN GamePieceTypes t ON t.id = gp.gamePieceTypeId WHERE t.type = 'originalTitle'";
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    var key = r.GetString(0);
                    if (!mins.TryGetValue(key, out var mm) || mm <= 0) continue;
                    string title = null;
                    try { title = System.Text.Json.Nodes.JsonNode.Parse(r.GetString(1))?["title"]?.ToString(); } catch { }
                    if (string.IsNullOrEmpty(title)) continue;
                    var k = AchLoose(title);
                    res[k] = Math.Max(res.GetValueOrDefault(k), mm);
                }
            }
        }
        catch (Exception ex) { LogAdd("GOG Galaxy (temps de jeu) : " + ex.Message); }
        finally
        {
            gogTimes = res;
            if (tmp != null) foreach (var s in new[] { "", "-wal", "-shm" }) { try { File.Delete(tmp + s); } catch { } }
        }
    }
}
