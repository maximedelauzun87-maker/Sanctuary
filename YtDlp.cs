using System.Diagnostics;
using System.IO;

namespace RAWGame;

/// <summary>Récupère l'adresse du fichier vidéo derrière un lien YouTube avec yt-dlp (dossier « outils »), pour la lire directement, sans lecteur YouTube intégré.</summary>
static class YtDlp
{
    static readonly Dictionary<string, string> cache = new();
    static bool updated;

    static string Exe => Path.Combine(AppContext.BaseDirectory, "outils", "yt-dlp.exe");

    public static async Task<string> ResolveAsync(string url, Action<string> log = null)
    {
        lock (cache) if (cache.TryGetValue(url, out var c)) return c;
        if (!File.Exists(Exe)) { log?.Invoke("yt-dlp introuvable : " + Exe); return null; }
        var res = await RunAsync(url, log);
        if (res == null && !updated)
        {
            updated = true;                                   // YouTube change souvent : une mise à jour de yt-dlp règle la plupart des échecs
            await Task.Run(() => Run("-U", 60000, log));
            res = await RunAsync(url, log);
        }
        if (res != null) lock (cache) cache[url] = res;
        return res;
    }

    static Task<string> RunAsync(string url, Action<string> log) => Task.Run(() =>
    {
        var o = Run($"-f \"best[ext=mp4][height<=1080]/best[ext=mp4]/best\" -g --no-playlist --no-warnings \"{url}\"", 45000, log);
        var line = (o ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("http"));
        return line;
    });

    static string Run(string args, int timeoutMs, Action<string> log)
    {
        try
        {
            var psi = new ProcessStartInfo(Exe, args)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(Exe),
            };
            using var p = Process.Start(psi);
            ChildJob.Add(p);
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } log?.Invoke("yt-dlp : délai dépassé"); return null; }
            if (p.ExitCode != 0) { log?.Invoke("yt-dlp : " + e.Result.Trim().Split('\n').LastOrDefault()); return null; }
            return o.Result;
        }
        catch (Exception ex) { log?.Invoke("yt-dlp : " + ex.Message); return null; }
    }
}
