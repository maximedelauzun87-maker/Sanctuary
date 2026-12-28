using System.Diagnostics;
using System.IO;

namespace RAWGame;

/// <summary>Temps de jeu en temps réel : Sanctuary surveille en continu quels jeux de la bibliothèque tournent (même lancés hors de Sanctuary) et compte le temps.</summary>
public partial class MainWindow
{
    /// <summary>Levé (thread quelconque) quand le temps d'un jeu en cours augmente.</summary>
    public static event Action<int> LiveTimeChanged;

    readonly Dictionary<int, double> liveSince = new();        // minutes comptées depuis la dernière lecture du temps Steam
    readonly HashSet<int> livePlaying = new();
    readonly Dictionary<int, string> liveExe = new();
    DateTime liveExeAt = DateTime.MinValue;
    int liveTick;
    bool liveStarted;

    void StartLiveTime()
    {
        if (liveStarted) return; liveStarted = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(15000);
            while (true)
            {
                try { LiveTimeTick(); } catch { }
                await Task.Delay(30000);
            }
        });
    }

    string LiveExeOf(Game g)
    {
        foreach (var o in g.ExtraLaunch ?? new())
            if (!string.IsNullOrEmpty(o.Target) && o.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(o.Target);
        return EpicExeName(g) ?? "";
    }

    void LiveTimeTick()
    {
        List<Game> games;
        lock (lib.Lock) games = lib.Games.Values.Where(g => g.LaunchVisibility == System.Windows.Visibility.Visible).ToList();
        if ((DateTime.Now - liveExeAt).TotalMinutes > 5) { liveExe.Clear(); liveExeAt = DateTime.Now; }
        HashSet<string> procs;
        try { procs = new HashSet<string>(Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } }), StringComparer.OrdinalIgnoreCase); }
        catch { return; }
        var nowRunning = new HashSet<int>();
        foreach (var g in games)
        {
            bool run = false;
            if (g.SteamLaunchId > 0)
            {
                try { run = Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + g.SteamLaunchId, "Running", 0) ?? 0) == 1; } catch { }
            }
            else
            {
                if (!liveExe.TryGetValue(g.Id, out var exe)) liveExe[g.Id] = exe = LiveExeOf(g);
                run = exe.Length > 0 && procs.Contains(exe);
            }
            if (!run) continue;
            nowRunning.Add(g.Id);
            bool first = livePlaying.Add(g.Id);
            if (first) lock (liveStart) liveStart[g.Id] = DateTime.Now;
            if (first) { try { cfg.PlayCount ??= new(); var k0 = g.Id.ToString(); if (!playTracking.Contains(g.Id)) cfg.PlayCount[k0] = (cfg.PlayCount.TryGetValue(k0, out var c0) ? c0 : 0) + 1; } catch { } Dispatcher.BeginInvoke(new Action(() => MarkPlayingAuto(g, true))); }
            lock (liveSince) liveSince[g.Id] = liveSince.GetValueOrDefault(g.Id) + 0.5;
            bool tracked; lock (playTracking) tracked = playTracking.Contains(g.Id);
            if (!tracked && EmuPlayingNow(g)) { try { cfg.PlayMin ??= new(); var key = g.Id.ToString(); cfg.PlayMin[key] = (cfg.PlayMin.TryGetValue(key, out var m) ? m : 0) + 0.5; } catch { } }
            LiveTimeChanged?.Invoke(g.Id);
        }
        var stopped = livePlaying.Where(id => !nowRunning.Contains(id)).ToList();          // jeux fermés depuis le dernier passage (lancés hors de Sanctuary) : le total est recalculé
        foreach (var sid in stopped)
        {
            bool tr; lock (playTracking) tr = playTracking.Contains(sid);
            if (tr) continue;
            Game sg; lock (lib.Lock) sg = lib.Games.Values.FirstOrDefault(x => x.Id == sid);
            if (sg != null) _ = ReportTotalAfterGameAsync(sg);
        }
        livePlaying.RemoveWhere(id => !nowRunning.Contains(id));
        if (nowRunning.Count > 0 && ++liveTick % 4 == 0) { try { cfg.Save(); } catch { } }
    }
}
