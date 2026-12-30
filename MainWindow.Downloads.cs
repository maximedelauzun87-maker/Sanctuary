using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Suivi des installations pour la barre de progression de la fiche d'un jeu : Steam (lu dans les fichiers appmanifest) et Xbox PC (fin détectée).</summary>
public partial class MainWindow
{
    DispatcherTimer dlTimer;
    List<(int AppId, string Name, long Done, long Total, bool Running)> steamDl = new();
    DateTime steamDlAt = DateTime.MinValue; bool steamDlBusy;
    internal static DateTime SteamWatchUntil = DateTime.MinValue; bool steamRescanBusy;          // après « Installer » dans Steam : suivi de l'installation même si la fiche est fermée
    readonly Dictionary<int, (long Done, DateTime At)> steamDlLast = new();
    readonly Dictionary<int, (double Pct, long Total)> steamDlMax = new();
    readonly Dictionary<int, double> steamDlSpeed = new();
    // Steam n'écrit pas toujours ses compteurs (BytesDownloaded reste figé) : on estime alors la progression avec les octets reçus par la connexion
    readonly Dictionary<int, long> steamDlBase = new(), steamDlExtra = new();
    long rxLastVal; double rxEma; DateTime steamDlLogAt = DateTime.MinValue;
    static long NetRx()
    {
        try { return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel).Sum(n => n.GetIPv4Statistics().BytesReceived); } catch { return 0; }
    }

    /// <summary>Pause / reprise d'un téléchargement Steam : Steam n'a pas de commande pour ça, on gèle (puis relance) le programme Steam lui-même.</summary>
    void SteamSuspend(InstState st, bool pause)
    {
        try
        {
            if (!pause) SteamUnfreeze();
            else foreach (var p in System.Diagnostics.Process.GetProcessesByName("steam")) { try { ProcTree.SuspendOne(p); } catch { } }
            st.Paused = pause; LogAdd("Steam : téléchargement " + (pause ? "mis en pause (Steam gelé)" : "repris"));
        }
        catch (Exception ex) { LogAdd("Steam : pause impossible : " + ex.Message); }
    }

    /// <summary>Relance Steam s'il est resté gelé par une « Pause » de Sanctuary (sans effet s'il tourne normalement).</summary>
    internal static void SteamUnfreeze()
    {
        try { foreach (var p in System.Diagnostics.Process.GetProcessesByName("steam")) { try { ProcTree.ResumeOne(p); } catch { } } } catch { }
    }

    void InitDownloads()
    {
        SteamUnfreeze();          // au démarrage : un Steam gelé par une pause précédente est relancé
        dlTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        dlTimer.Tick += (_, _) =>
        {
            try { SyncInstallStates(); } catch { }
            try          // une vérification par seconde seulement s'il y a un téléchargement ou une installation en cours ; sinon toutes les 6 s
            {
                bool busy; lock (InstallStates) busy = steamDl.Count > 0 || InstallStates.Values.Any(v => !v.Done);
                var want = TimeSpan.FromSeconds(busy ? 1 : 6);
                if (dlTimer.Interval != want) dlTimer.Interval = want;
            }
            catch { }
        };
        dlTimer.Start();
    }

    void SyncInstallStates()
    {
        // Steam : lu seulement quand une fiche de jeu est ouverte, toutes les 5 s, hors du fil d'affichage
        bool sheetOpen = false; try { sheetOpen = Application.Current.Windows.OfType<DetailWindow>().Any(w => w.IsVisible); } catch { }
        if ((sheetOpen || DateTime.Now < SteamWatchUntil) && !steamDlBusy && (DateTime.Now - steamDlAt).TotalSeconds >= 5)
        {
            steamDlBusy = true; steamDlAt = DateTime.Now;
            _ = Task.Run(() => { try { steamDl = SteamLocal.Downloading(); } catch { } finally { steamDlBusy = false; } });
        }
        var seen = new HashSet<int>();
        long rxNow = steamDl.Count > 0 ? NetRx() : 0; long rxDelta = rxLastVal > 0 && rxNow > 0 ? Math.Max(0, rxNow - rxLastVal) : 0; rxLastVal = rxNow; rxEma = rxEma * 0.7 + rxDelta * 0.3;
        foreach (var d in steamDl.ToList())
        {
            Game gg; lock (lib.Lock) gg = lib.Games.Values.FirstOrDefault(x => x.SteamLaunchId == d.AppId || x.SteamApp == d.AppId)
                                          ?? lib.Games.Values.FirstOrDefault(x => x.Name != null && (string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase) || AchLoose(x.Name) == AchLoose(d.Name)));          // d'abord par identifiant Steam, puis par nom
            if (gg == null) continue;
            // la progression ne recule jamais (Steam réécrit parfois ses compteurs) ; elle repart de zéro seulement si le total change nettement (nouvelle étape)
            long doneEff = d.Done; bool est = false;
            if (d.Running)
            {
                if (!steamDlBase.TryGetValue(d.AppId, out var bs) || bs != d.Done) { steamDlBase[d.AppId] = d.Done; steamDlExtra[d.AppId] = 0; }          // Steam vient d'écrire ses compteurs : on repart d'eux
                else steamDlExtra[d.AppId] = steamDlExtra.GetValueOrDefault(d.AppId) + (rxDelta > 30000 ? rxDelta : 0);          // compteurs figés : on ajoute les octets reçus
                long ex = steamDlExtra.GetValueOrDefault(d.AppId);
                if (ex > 0) { doneEff = Math.Min((long)(d.Total * 0.995), d.Done + ex); est = true; }
            }
            if ((DateTime.Now - steamDlLogAt).TotalSeconds >= 15) { steamDlLogAt = DateTime.Now; LogAdd($"Steam (téléchargement) {d.Name} : compteur Steam {d.Done / 1048576} / {d.Total / 1048576} Mo, en cours : {d.Running}, estimation {doneEff / 1048576} Mo, réception réseau {rxEma / 1048576.0:0.0} Mo/s"); }
            double pctNow = d.Total > 0 ? Math.Min(99.9, doneEff * 100.0 / d.Total) : -1;
            if (steamDlMax.TryGetValue(d.AppId, out var mx) && Math.Abs(mx.Total - d.Total) <= Math.Max(1048576, mx.Total / 20)) pctNow = Math.Max(pctNow, mx.Pct);
            steamDlMax[d.AppId] = (pctNow, d.Total);
            string speed = "";
            if (steamDlLast.TryGetValue(d.AppId, out var l))
            {
                double secs = (DateTime.Now - l.At).TotalSeconds;
                if (secs >= 4)          // vitesse moyenne sur au moins 4 s (Steam n'écrit ses compteurs que par à-coups)
                {
                    steamDlSpeed[d.AppId] = doneEff > l.Done ? (doneEff - l.Done) / 1048576.0 / secs : 0;
                    steamDlLast[d.AppId] = (doneEff, DateTime.Now);
                }
                if (steamDlSpeed.TryGetValue(d.AppId, out var sp) && sp > 0.05) speed = $"{sp:0.0} Mo/s";
            }
            else steamDlLast[d.AppId] = (doneEff, DateTime.Now);
            seen.Add(gg.Id);
            lock (InstallStates)
            {
                if (!InstallStates.TryGetValue(gg.Id, out var st) || st.Done || st.Store != "STEAM")
                {
                    int appId = d.AppId;
                    var stl = st = BeginInstallState(gg, "STEAM", null);
                    st.Cancel = () =>          // Arrêter : ferme Steam, supprime ce téléchargement, relance Steam
                    {
                        if (MessageBox.Show("Arrêter le téléchargement de « " + gg.Name + " » ?\n\nSteam sera fermé puis relancé, et les données déjà reçues pour ce jeu seront supprimées.", "Sanctuary", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                        stl.Info = "Arrêt du téléchargement…";
                        _ = Task.Run(() =>
                        {
                            var err = SteamLocal.CancelDownload(appId);
                            steamDl = steamDl.Where(x => x.AppId != appId).ToList();
                            lock (InstallStates) { stl.Done = true; stl.Ok = false; stl.End = DateTime.Now; stl.Pause = null; stl.Resume = null; stl.Cancel = null; stl.Info = err == null ? "Téléchargement arrêté." : "Arrêt impossible : " + err; }
                            LogAdd("Steam : téléchargement de « " + gg.Name + " » " + (err == null ? "arrêté (suivi supprimé, Steam relancé)" : "non arrêté : " + err));
                        });
                    }; st.Pause = () => SteamSuspend(stl, true); st.Resume = () => SteamSuspend(stl, false);
                }
                st.Pct = pctNow;
                st.Info = (est ? "≈ " : "") + $"{doneEff / 1073741824.0:0.00} / {d.Total / 1073741824.0:0.00} Go" + (speed != "" ? "  ·  " + speed : "") + (d.Done >= d.Total ? "  ·  finalisation par Steam (vérification / installation)" : "") + (d.Running ? "" : "  ·  en pause / en attente (dans Steam)");
            }
        }
        lock (InstallStates)
        {
            if (steamDl.Count == 0) { steamDlMax.Clear(); steamDlSpeed.Clear(); steamDlBase.Clear(); steamDlExtra.Clear(); }
            int steamFinished = 0;
            foreach (var p in InstallStates.Where(p => p.Value.Store == "STEAM" && !p.Value.Done && !seen.Contains(p.Key)).ToList()) { p.Value.Done = true; p.Value.Ok = true; p.Value.Pct = 100; p.Value.End = DateTime.Now; steamFinished++; }
            if (steamFinished > 0 && !steamRescanBusy)          // installation Steam terminée : on relit les jeux installés pour que « Jouer » apparaisse
            {
                steamRescanBusy = true;
                _ = Task.Run(async () =>
                {
                    try { await Task.Delay(3000); await ScanLaunchers(true); await Dispatcher.InvokeAsync(() => { RefreshInstalled(); RefreshLibrary(); }); LogAdd("Steam : installation terminée, jeux installés relus."); }
                    catch (Exception exS) { LogAdd("Steam : relecture après installation : " + exS.Message); }
                    finally { steamRescanBusy = false; }
                });
            }
            foreach (var k in InstallStates.Where(p => p.Value.Done && DateTime.Now - p.Value.End > (p.Value.Store == "STEAM" ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(10))).Select(p => p.Key).ToList()) InstallStates.Remove(k);
            foreach (var p in InstallStates)
            {
                var st = p.Value;
                // installation confiée à l'application Xbox : terminée dès que le jeu est installé sur le PC
                if (!st.Done && st.Cancel == null && st.Pct < 0 && st.Store == "XBOX PC")
                {
                    Game gg; lock (lib.Lock) gg = lib.Games.Values.FirstOrDefault(x => x.Id == p.Key);
                    if (gg != null && IsPcInstalled(gg)) { st.Done = true; st.Ok = true; st.End = DateTime.Now; }
                }
            }
        }
    }
}
