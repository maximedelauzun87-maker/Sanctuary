using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RAWGame;

/// <summary>Arrière-plan : la fermeture de la fenêtre laisse Sanctuary dans la zone de notification, ce qui permet d'ouvrir le Big Picture avec la manette (Vue + Menu) même fenêtre fermée.</summary>
public partial class MainWindow
{
    System.Windows.Forms.NotifyIcon tray;
    bool exiting, trayTold;
    internal static bool StartHidden, OpenBigAtStart;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>Raccourci global Ctrl + Alt + B (même fenêtre fermée) et ligne de commande « Sanctuary.exe --bigpicture » : à associer à un bouton de manette dans Controller Companion ou un outil similaire.</summary>
    void InitBigHotkey()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            RegisterHotKey(h, 0x5247, 0x2 | 0x1 | 0x4000, 'B');            // Ctrl + Alt + B (sans répétition)
            System.Windows.Interop.HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0312 && w.ToInt32() == 0x5247) { handled = true; ToggleBigPicture(); }
                return IntPtr.Zero;
            });
            Closed += (_, _) => { try { UnregisterHotKey(h, 0x5247); } catch { } };
        }
        catch { }
        if (OpenBigAtStart) Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(ToggleBigPicture), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    internal void ToggleBigPictureFromOutside() => ToggleBigPicture();

    void InitTray()
    {
        Closing += OnMainClosing;
        InitBigHotkey();
        IsVisibleChanged += (_, _) => OnVisibilityPerf();
        if (StartHidden) { Opacity = 0; ShowInTaskbar = false; Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(HideToTray)); }
    }

    void OnMainClosing(object sender, CancelEventArgs e)
    {
        if (exiting) return;
        if (!cfg.RunInBackground) { exiting = true; try { tray?.Dispose(); } catch { } Application.Current.Shutdown(); return; }
        e.Cancel = true;
        HideToTray();
    }

    [System.Runtime.InteropServices.DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr hProcess);

    // Fenêtre cachée (arrière-plan) : on arrête les minuteurs d'interface et on rend la mémoire à Windows.
    void OnVisibilityPerf()
    {
        try
        {
            if (!IsVisible)
            {
                if (!cfg.PadWindows) padMouseTimer.Stop(); homeTimer.Stop();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsVisible) return;
                    GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers();
                    try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            else { padMouseTimer.Start(); homeTimer.Start(); try { UpdateHomeClock(); } catch { } }
        }
        catch { }
    }

    void HideToTray()
    {
        try
        {
            EnsureTray();
            tray.Visible = true;
            Hide();
            if (!trayTold)
            {
                trayTold = true;
                tray.ShowBalloonTip(4000, "Sanctuary est toujours actif", "Appuie sur Vue + Menu (manette Xbox) pour ouvrir le Big Picture. Clic droit sur l'icône pour quitter.", System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch { Opacity = 1; ShowInTaskbar = true; WindowState = WindowState.Minimized; }
    }

    void EnsureTray()
    {
        if (tray != null) return;
        tray = new System.Windows.Forms.NotifyIcon { Text = "Sanctuary (Vue + Menu : Big Picture)" };
        try
        {
            var sri = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            tray.Icon = new System.Drawing.Icon(sri.Stream);
        }
        catch { tray.Icon = System.Drawing.SystemIcons.Application; }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir Sanctuary", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
        menu.Items.Add("Big Picture", null, (_, _) => Dispatcher.Invoke(ToggleBigPicture));
        menu.Items.Add("Quitter", null, (_, _) => Dispatcher.Invoke(ExitApp));
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
    }

    void RestoreFromTray()
    {
        Opacity = 1; ShowInTaskbar = true;
        Show(); FillScreenNative();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (tray != null) tray.Visible = false;
    }

    /// <summary>Paramètres façon Steam : catégories à gauche, contenu de la catégorie choisie à droite.</summary>
    void InitParNav()
    {
        var cards = new[] { ParC0, ParC1, ParC2, ParC3, ParC4, ParC5, ParC6, ParC7, ParC8, ParC9, ParC10 };
        var titles = new[] { "🚀  Launchers", "🔑  Clés et services", "🏆  Succès et trophées", "🕹  Émulation", "💾  Données", "🖥  Arrière-plan et vidéos", "🚫  Exclusions", "⬆  Mises à jour", "💾  Sauvegardes", "🎯  Overlay", "🎮  Contrôleurs" };
        var btns = new List<Button>();
        void Select(int k)
        {
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].Visibility = i == k ? Visibility.Visible : Visibility.Collapsed;
                btns[i].Background = i == k ? Res("CardBrush") : System.Windows.Media.Brushes.Transparent;
                btns[i].Foreground = i == k ? Res("TextBrush") : Res("MutedBrush");
            }
            if (k == 0) _ = XboxRefreshAsync();          // liste « Xbox PC » à jour à chaque ouverture des Launchers
            if (k == 7) BuildUpdatesPage();
            if (k == 8) BuildBackupPage();
            if (k == 9) BuildOverlayPage();
        }
        for (int i = 0; i < cards.Length; i++)
        {
            int k = i;
            var b = new Button { Content = titles[i], Style = (Style)FindResource("NavButton"), Margin = new Thickness(0, 0, 0, 2) };
            b.Click += (_, _) => Select(k);
            btns.Add(b); ParNav.Children.Add(b);
        }
        ParNav.Children.Remove(btns[10]); ParNav.Children.Insert(5, btns[10]);      // « Contrôleurs » juste avant « Arrière-plan et vidéos »
        Select(0);
    }

    internal void ShowFromOutside() => RestoreFromTray();

    internal void PrepareExit() { exiting = true; try { tray?.Dispose(); } catch { } }

    void ExitApp()
    {
        try { OvResumeEmu(); } catch { }          // un émulateur mis en pause par l'overlay ne reste pas gelé
        if (cfg.PadIsolation && PadIsolation.HiddenConfigured)
        {
            // sans Sanctuary, les jeux ne verraient plus la manette cachée : on propose de la réafficher
            if (MessageBox.Show(this, "L'isolation de la manette est active : ta manette sera invisible pour les jeux tant que Sanctuary est fermé.\n\nLa réafficher maintenant ? (une autorisation administrateur sera demandée ; l'isolation devra être réactivée dans les Paramètres)", "Sanctuary", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            { cfg.PadIsolation = false; cfg.Save(); try { PadIsolation.DisableAsync().Wait(70000); } catch { } }
        }
        try { PadIsolation.Stop(); } catch { }
        exiting = true;
        try { tray?.Dispose(); } catch { }
        try { bigWin?.Close(); } catch { }
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>Lancement avec Windows (en arrière-plan, sans ouvrir la fenêtre).</summary>
    static void ApplyAutoStart(bool on)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) return;
            key.DeleteValue("RAWGame", false); key.DeleteValue("GameDeck", false); key.DeleteValue("MaxDeck", false); key.DeleteValue("LeRepaire", false);
            // une seule entrée de démarrage : on retire les doublons (autres noms pointant vers Sanctuary.exe, raccourcis du dossier Démarrage)
            foreach (var vn in key.GetValueNames())
                if (!vn.Equals("Sanctuary", StringComparison.OrdinalIgnoreCase) && (key.GetValue(vn) as string ?? "").Contains("Sanctuary.exe", StringComparison.OrdinalIgnoreCase)) key.DeleteValue(vn, false);
            try
            {
                var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                if (System.IO.Directory.Exists(startup))
                    foreach (var lnk in System.IO.Directory.GetFiles(startup, "*Sanctuary*.lnk")) System.IO.File.Delete(lnk);
            }
            catch { }
            if (on) key.SetValue("Sanctuary", "\"" + Environment.ProcessPath + "\" --tray");
            else key.DeleteValue("Sanctuary", false);
            // tâche planifiée créée par la version « administrateur » : on la supprime
            var marker = System.IO.Path.Combine(Paths.Data, "autostart_task.txt");
            if (System.IO.File.Exists(marker))
            {
                try { using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Delete /TN Sanctuary /F") { CreateNoWindow = true, UseShellExecute = false }); p?.WaitForExit(10000); System.IO.File.Delete(marker); } catch { }
            }
        }
        catch { }
    }
}
