using System.Threading;
using System.Windows;

namespace RAWGame;

public partial class App : Application
{
    Mutex single;
    EventWaitHandle showEvent, bigEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // le logo Sanctuary sur TOUTES les fenêtres (barre des tâches, Alt+Tab, Big Picture, boîtes de dialogue…)
        try
        {
            var appIcon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/app.ico"));
            appIcon.Freeze();
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s0, _) => { try { if (s0 is Window w0 && w0.Icon == null) w0.Icon = appIcon; } catch { } }));
        }
        catch { }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;      // reste actif en arrière-plan : on quitte uniquement via « Quitter »
        bool wantBig = e.Args.Contains("--bigpicture");
        // lancé par Windows à l'ouverture de session (argument --tray, ou explorer.exe démarré il y a moins de 3 minutes) : jamais d'interface
        bool autoLaunch = e.Args.Contains("--tray") || SessionJustStarted();
        // une seule instance : un second lancement agit sur la première (cachée dans la zone de notification)
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "RAWGame.ShowWindow");
        bigEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "RAWGame.BigPicture");
        single = new Mutex(true, "RAWGame.SingleInstance", out bool first);
        if (!first)
        {
            if (!autoLaunch || wantBig) { try { (wantBig ? bigEvent : showEvent).Set(); } catch { } }      // un second lancement automatique (doublon de démarrage) ne rouvre pas l'interface      // --bigpicture : ouvre / ferme le Big Picture de l'instance déjà lancée
            Shutdown();
            return;
        }
        if (!autoLaunch) RAWGame.SplashWindow.ShowNow(wantBig);      // cadre Sanctuary au lancement (bureau et Big Picture), pas au démarrage automatique de Windows
        RAWGame.MainWindow.StartHidden = autoLaunch || wantBig || Environment.TickCount64 < 180000;      // lancé par Windows juste après le démarrage (même sans argument) : jamais d'interface
        RAWGame.MainWindow.OpenBigAtStart = wantBig;
        bool veil = !RAWGame.MainWindow.StartHidden && !autoLaunch;
        if (veil) RAWGame.MainWindow.Veil = true;
        var win = new RAWGame.MainWindow();
        if (RAWGame.MainWindow.StartHidden) win.ShowActivated = false;
        if (veil) { RAWGame.MainWindow.Veil = true; RAWGame.SplashWindow.AfterClose = () => win.Reveal(); RAWGame.SplashWindow.BeforeFade = () => win.AnimateIn(); }      // la fenêtre reste hors de l'écran pendant le cadre de démarrage : plus de fenêtre en travers
        win.Show();
        // arrêt / redémarrage de Windows : ne pas bloquer la session (la fermeture est sinon annulée pour rester en arrière-plan)
        SessionEnding += (_, _) => win.PrepareExit();
        // une erreur imprévue ne doit pas tuer Sanctuary : il doit rester actif pour ouvrir le Big Picture
        DispatcherUnhandledException += (_, ev) => { try { win.LogAdd("Erreur : " + ev.Exception); } catch { } ev.Handled = true; };
        Listen(showEvent, () => win.ShowFromOutside());
        Listen(bigEvent, () => win.ToggleBigPictureFromOutside());
    }

    /// <summary>La session Windows vient de s'ouvrir (explorer.exe de cette session lancé il y a moins de 3 minutes). Le compteur de démarrage ne suffit pas : avec le démarrage rapide, il ne repart pas à zéro.</summary>
    static bool SessionJustStarted()
    {
        try
        {
            int sid = System.Diagnostics.Process.GetCurrentProcess().SessionId; DateTime? first = null;
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("explorer"))
                using (p) { try { if (p.SessionId == sid && (first == null || p.StartTime < first)) first = p.StartTime; } catch { } }
            return first != null && (DateTime.Now - first.Value).TotalSeconds < 180;
        }
        catch { return false; }
    }

    void Listen(EventWaitHandle h, Action act)
    {
        new Thread(() =>
        {
            while (h.WaitOne())
                try { Dispatcher.Invoke(act); } catch { return; }
        }) { IsBackground = true }.Start();
    }
}
