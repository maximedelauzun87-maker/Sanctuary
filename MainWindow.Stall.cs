using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Surveille l'interface : quand elle reste figée plus de 0,4 s, une ligne est écrite dans le Journal (durée, page affichée, ramasse-miettes, mémoire, processeur) pour retrouver la cause des à-coups.</summary>
public partial class MainWindow
{
    System.Threading.Timer stallTimer;
    volatile bool stallPingPending;
    long stallPostedAt;
    int stallGc2; TimeSpan stallCpu; DateTime stallCpuAt = DateTime.UtcNow;

    void StartStallWatch()
    {
        try
        {
            stallGc2 = GC.CollectionCount(2);
            stallTimer = new System.Threading.Timer(_ =>
            {
                if (stallPingPending) return;
                stallPingPending = true; stallPostedAt = Stopwatch.GetTimestamp();
                try
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                    {
                        stallPingPending = false;
                        double ms = (Stopwatch.GetTimestamp() - stallPostedAt) * 1000.0 / Stopwatch.Frequency;
                        if (ms < 400) return;
                        try
                        {
                            int g2 = GC.CollectionCount(2); int dg = g2 - stallGc2; stallGc2 = g2;
                            var p = Process.GetCurrentProcess(); double mb = p.WorkingSet64 / 1048576.0;
                            double cpu = (p.TotalProcessorTime - stallCpu).TotalSeconds / Math.Max(0.1, (DateTime.UtcNow - stallCpuAt).TotalSeconds) * 100.0 / Environment.ProcessorCount;
                            stallCpu = p.TotalProcessorTime; stallCpuAt = DateTime.UtcNow;
                            LogAdd($"Blocage de l'interface : {ms:0} ms · page « {page} » · ramasse-miettes complets : {dg} · mémoire {mb:0} Mo · processeur {cpu:0} %" + (IsActive ? "" : " · fenêtre en arrière-plan"));
                        }
                        catch { }
                    }));
                }
                catch { stallPingPending = false; }
            }, null, 3000, 400);
        }
        catch { }
    }
}
