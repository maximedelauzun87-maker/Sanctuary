using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    List<string> MusicTracks() => (cfg.BigMusic ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();

    void SaveMusicTracks(List<string> l, int select = -1)
    {
        cfg.BigMusic = string.Join("|", l); cfg.Save();
        RefreshMusicSettings(select);
    }

    internal void RefreshMusicSettings(int select = -1)
    {
        var l = MusicTracks();
        MusicListBox.ItemsSource = l.Select(f => (System.IO.File.Exists(f) ? "" : "⚠ ") + System.IO.Path.GetFileNameWithoutExtension(f)).ToList();
        if (select >= 0 && select < l.Count) MusicListBox.SelectedIndex = select;
        MusicLabel.Text = l.Count == 0 ? "Aucune musique choisie" : l.Count + " musique" + (l.Count > 1 ? "s" : "") + " dans la playlist (prise en compte à la prochaine ouverture du Big Picture).";
    }

    void Themes_Click(object sender, RoutedEventArgs e) { try { new ThemeWindow(this).ShowDialog(); } catch (Exception ex) { LogAdd("Thèmes : " + ex.Message); } }

    void MusicAdd_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Ajouter des musiques à la playlist", Multiselect = true, Filter = "Musique (mp3, wav, wma, m4a, flac)|*.mp3;*.wav;*.wma;*.m4a;*.flac;*.aac|Tous les fichiers|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        var l = MusicTracks();
        foreach (var f in dlg.FileNames) if (!l.Contains(f, StringComparer.OrdinalIgnoreCase)) l.Add(f);
        SaveMusicTracks(l, l.Count - 1);
    }

    void MusicRemove_Click(object sender, RoutedEventArgs e)
    {
        var l = MusicTracks();
        var del = MusicListBox.SelectedItems.Count == 0 ? new List<int>() : MusicListBox.SelectedItems.Cast<object>().Select(o => MusicListBox.Items.IndexOf(o)).Where(i => i >= 0).OrderByDescending(i => i).ToList();
        foreach (var i in del) if (i < l.Count) l.RemoveAt(i);
        SaveMusicTracks(l);
    }

    void MusicMoveBy(int d)
    {
        var l = MusicTracks(); int i = MusicListBox.SelectedIndex, j = i + d;
        if (i < 0 || j < 0 || j >= l.Count) return;
        (l[i], l[j]) = (l[j], l[i]);
        SaveMusicTracks(l, j);
    }

    void MusicUp_Click(object sender, RoutedEventArgs e) => MusicMoveBy(-1);
    void MusicDown_Click(object sender, RoutedEventArgs e) => MusicMoveBy(1);

    // ----- écoute d'une musique depuis les Paramètres
    System.Windows.Media.MediaPlayer preview;
    int previewIx = -1;

    internal void StopMusicPreview()
    {
        try { preview?.Stop(); preview?.Close(); } catch { }
        preview = null; previewIx = -1;
        try { MusicPlayBtn.Content = "▶  Écouter"; } catch { }
    }

    void MusicPlay_Click(object sender, RoutedEventArgs e)
    {
        if (preview != null && sender == MusicPlayBtn) { StopMusicPreview(); return; }       // le bouton sert aussi d'arrêt
        var l = MusicTracks();
        if (l.Count == 0) { SetStatus("Playlist vide : ajoute d'abord des musiques."); return; }
        int i = MusicListBox.SelectedIndex; if (i < 0 || i >= l.Count) i = 0;
        PlayPreview(l, i);
    }

    void PlayPreview(List<string> l, int i)
    {
        try
        {
            StopMusicPreview();
            if (!System.IO.File.Exists(l[i])) { SetStatus("Fichier introuvable : " + System.IO.Path.GetFileName(l[i])); return; }
            previewIx = i;
            preview = new System.Windows.Media.MediaPlayer { Volume = 0.65 };
            preview.MediaEnded += (_, _) => { var t = MusicTracks(); if (t.Count == 0) { StopMusicPreview(); return; } int n = (previewIx + 1) % t.Count; PlayPreview(t, n); MusicListBox.SelectedIndex = n; };
            preview.MediaFailed += (_, _) => { StopMusicPreview(); SetStatus("Lecture impossible : " + System.IO.Path.GetFileName(l[i])); };
            preview.Open(new Uri(l[i])); preview.Play();
            MusicPlayBtn.Content = "⏹  Arrêter";
            SetStatus("♪ " + System.IO.Path.GetFileNameWithoutExtension(l[i]));
        }
        catch { }
    }
}
