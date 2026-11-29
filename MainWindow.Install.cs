using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

public partial class MainWindow
{
    bool installInit;

    /// <summary>Dossier d'installation choisi pour une boutique (« Epic Games », « Amazon Games\\Library », « GOG Games »), ou null = emplacement automatique.</summary>
    string installRootNow;      // disque choisi pour l'installation en cours

    string InstallBase(string sub)
    {
        var root = installRootNow ?? cfg.InstallRoot;
        if (string.IsNullOrWhiteSpace(root)) return null;
        try { var p = Path.Combine(root, sub); Directory.CreateDirectory(p); return p; } catch { return null; }
    }

    void InitInstallRoot()
    {
        installInit = false;
        var items = new List<string> { "Automatique (par défaut)" };
        foreach (var d in DriveInfo.GetDrives())
            try { if (d.IsReady && d.DriveType == DriveType.Fixed) items.Add($"{d.Name}   ({d.AvailableFreeSpace / 1073741824L} Go libres sur {d.TotalSize / 1073741824L} Go)"); } catch { }
        InstallDriveBox.ItemsSource = items;
        var cur = cfg.InstallRoot ?? "";
        int idx = 0;
        if (cur.Length > 0)
        {
            idx = items.FindIndex(1, t => cur.TrimEnd('\\').Equals(t.Substring(0, 3).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            if (idx < 0) { items.Add("Dossier : " + cur); InstallDriveBox.ItemsSource = null; InstallDriveBox.ItemsSource = items; idx = items.Count - 1; }
        }
        InstallDriveBox.SelectedIndex = idx;
        InstallAskCheck.IsChecked = cfg.InstallAsk;
        UpdateInstallInfo();
        installInit = true;
    }

    void UpdateInstallInfo() => InstallRootInfo.Text = string.IsNullOrWhiteSpace(cfg.InstallRoot)
        ? "Disque ou dossier utilisé pour installer les jeux Epic, Amazon et GOG depuis Sanctuary. Actuellement : automatique."
        : "Les jeux Epic, Amazon et GOG s'installent dans : " + cfg.InstallRoot + "  (sous-dossiers « Epic Games », « Amazon Games\\Library » et « GOG Games »).";

    void InstallDrive_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!installInit || InstallDriveBox.SelectedItem is not string t) return;
        if (InstallDriveBox.SelectedIndex == 0) cfg.InstallRoot = "";
        else if (t.StartsWith("Dossier : ")) cfg.InstallRoot = t.Substring(10);
        else cfg.InstallRoot = t.Substring(0, 3);
        cfg.Save(); UpdateInstallInfo();
    }

    void InstallAsk_Changed(object sender, RoutedEventArgs e)
    {
        if (!installInit) return;
        cfg.InstallAsk = InstallAskCheck.IsChecked == true; cfg.Save();
    }

    void InstallRootBrowse_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Dossier où installer les jeux", ShowNewFolderButton = true };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        cfg.InstallRoot = dlg.SelectedPath; cfg.Save(); InitInstallRoot();
    }

    /// <summary>Demande où installer un jeu (disques avec espace libre). false = annulé. Le choix est gardé pour InstallBase().</summary>
    bool AskInstallRoot(string gameName)
    {
        if (!cfg.InstallAsk) { installRootNow = null; return true; }
        Brush Br(string k) => (Brush)FindResource(k);
        var win = new Window
        {
            Title = "Où installer le jeu ?", Width = 520, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, Background = Br("BgBrush"), Foreground = Br("TextBrush"), FontFamily = new FontFamily("Segoe UI"),
        };
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock { Text = "Installer « " + gameName + " »", FontSize = 18, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new TextBlock { Text = "Choisis le disque (ou un dossier) où installer ce jeu.", Foreground = Br("MutedBrush"), Margin = new Thickness(0, 4, 0, 10) });
        var list = new ListBox { MaxHeight = 220, Margin = new Thickness(0, 0, 0, 8) };
        var items = new List<(string Root, string Label)> { ("", "Automatique (emplacement par défaut)") };
        foreach (var d in DriveInfo.GetDrives())
            try { if (d.IsReady && d.DriveType == DriveType.Fixed) items.Add((d.Name, $"{d.Name}   —   {d.AvailableFreeSpace / 1073741824L} Go libres sur {d.TotalSize / 1073741824L} Go")); } catch { }
        if (!string.IsNullOrWhiteSpace(cfg.InstallRoot) && !items.Any(i => i.Root.TrimEnd('\\').Equals(cfg.InstallRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            items.Add((cfg.InstallRoot, "Dossier : " + cfg.InstallRoot));
        foreach (var it in items) list.Items.Add(new ListBoxItem { Content = it.Label, Padding = new Thickness(8, 6, 8, 6), Tag = it.Root });
        int sel = items.FindIndex(i => i.Root.TrimEnd('\\').Equals((cfg.InstallRoot ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        list.SelectedIndex = sel < 0 ? 0 : sel;
        root.Children.Add(list);
        var other = new Button { Content = "📁  Autre dossier…", Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        other.Click += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Dossier où installer le jeu", ShowNewFolderButton = true };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            var li = new ListBoxItem { Content = "Dossier : " + dlg.SelectedPath, Padding = new Thickness(8, 6, 8, 6), Tag = dlg.SelectedPath };
            list.Items.Add(li); list.SelectedItem = li;
        };
        root.Children.Add(other);
        var remember = new CheckBox { Content = "Mémoriser ce choix et ne plus demander (modifiable dans Paramètres)", Margin = new Thickness(0, 0, 0, 14) };
        root.Children.Add(remember);
        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Annuler", Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "Installer", Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        ok.Click += (_, _) => win.DialogResult = true;
        foot.Children.Add(cancel); foot.Children.Add(ok);
        root.Children.Add(foot);
        win.Content = root;
        if (win.ShowDialog() != true) return false;
        var chosen = (list.SelectedItem as ListBoxItem)?.Tag as string ?? "";
        installRootNow = chosen.Length == 0 ? null : chosen;
        if (remember.IsChecked == true) { cfg.InstallRoot = chosen; cfg.InstallAsk = false; cfg.Save(); try { InitInstallRoot(); } catch { } }
        return true;
    }
}
