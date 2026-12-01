using System.Windows;

namespace RAWGame;

/// <summary>Paramètres > Launchers > Abandonware : dossiers, programme DOS et options, enregistrés dès qu'on les change.</summary>
public partial class MainWindow
{
    bool abanLoading;

    void LoadAbanSettings()
    {
        abanLoading = true;
        AbanGamesBox.Text = cfg.AbanGames; DosBoxBox.Text = cfg.DosBoxExe; DosBoxArgsBox.Text = cfg.DosBoxArgs;
        AbanExtractCheck.IsChecked = cfg.AbanExtract; AbanDelCheck.IsChecked = cfg.AbanDelZip; AbanLibCheck.IsChecked = cfg.AbanAddLib;
        RecompDirBox.Text = string.IsNullOrWhiteSpace(cfg.RecompDir) ? RecompRoot : cfg.RecompDir; RecompLauncherAutoCheck.IsChecked = cfg.RecompLauncherAuto;
        abanLoading = false;
    }

    void AbanSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (abanLoading || AbanGamesBox == null || AbanLibCheck == null) return;
        cfg.AbanGames = AbanGamesBox.Text.Trim(); cfg.DosBoxExe = DosBoxBox.Text.Trim(); cfg.DosBoxArgs = DosBoxArgsBox.Text.Trim();
        cfg.AbanExtract = AbanExtractCheck.IsChecked == true; cfg.AbanDelZip = AbanDelCheck.IsChecked == true; cfg.AbanAddLib = AbanLibCheck.IsChecked == true;
        cfg.Save();
    }

    async void AbanScan_Click(object sender, RoutedEventArgs e) => await AbanScanAsync(false);

    static string PickFolder(Window owner, string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dlg.ShowDialog(owner) == true ? dlg.FolderName : null;
    }

    void AbanGamesBrowse_Click(object sender, RoutedEventArgs e) { var d = PickFolder(this, "Dossier des jeux abandonware"); if (d != null) AbanGamesBox.Text = d; }
    void DosBoxBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir DOSBox", Filter = "DOSBox|dosbox*.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) == true) DosBoxBox.Text = dlg.FileName;
    }
}
