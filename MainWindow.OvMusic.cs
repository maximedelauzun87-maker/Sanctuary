using System.IO;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Musique de l'overlay : lit les fichiers du dossier « Musique » (dans le dossier de données de Sanctuary), même pendant un jeu.</summary>
public partial class MainWindow
{
    /// <summary>Dossier où déposer ses musiques (créé automatiquement).</summary>
    internal static string MusicDir
    {
        get { var d = Path.Combine(Paths.Data, "Musique"); try { Directory.CreateDirectory(d); } catch { } return d; }
    }
    static readonly string[] MusicExt = { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg" };
    MediaPlayer musicPlayer; List<string> musicList = new(); int musicIdx = -1; bool musicPaused;

    internal List<string> MusicList()
    {
        try { return Directory.GetFiles(MusicDir, "*.*", SearchOption.AllDirectories).Where(f => MusicExt.Contains(Path.GetExtension(f).ToLowerInvariant())).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList(); }
        catch { return new List<string>(); }
    }
    internal int MusicIndex => musicPlayer != null ? musicIdx : -1;
    internal string MusicNow => musicPlayer != null && musicIdx >= 0 && musicIdx < musicList.Count ? Path.GetFileNameWithoutExtension(musicList[musicIdx]) : null;

    internal void MusicPlay(int i)
    {
        try
        {
            musicList = MusicList();
            if (i < 0 || i >= musicList.Count) return;
            musicIdx = i;
            if (musicPlayer == null) { musicPlayer = new MediaPlayer { Volume = 0.8 }; musicPlayer.MediaEnded += (_, _) => MusicNext(); }
            musicPlayer.Open(new Uri(musicList[i])); musicPlayer.Play(); musicPaused = false;
        }
        catch (Exception ex) { LogAdd("Musique : " + ex.Message); }
    }
    /// <summary>Lecture / pause ; false s'il n'y a aucune musique dans le dossier (le bouton envoie alors la touche multimédia).</summary>
    internal bool MusicToggle()
    {
        if (musicPlayer == null || musicIdx < 0) { if (MusicList().Count == 0) return false; MusicPlay(0); return true; }
        if (musicPaused) { musicPlayer.Play(); musicPaused = false; } else { musicPlayer.Pause(); musicPaused = true; }
        return true;
    }
    internal bool MusicNext() { var l = MusicList(); if (l.Count == 0) return false; MusicPlay(musicIdx < 0 ? 0 : (musicIdx + 1) % l.Count); return true; }
    internal bool MusicPrev() { var l = MusicList(); if (l.Count == 0) return false; MusicPlay(musicIdx < 0 ? 0 : (musicIdx - 1 + l.Count) % l.Count); return true; }
}
