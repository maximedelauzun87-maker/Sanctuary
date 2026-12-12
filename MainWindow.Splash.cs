using System.Windows;
using System.Windows.Media.Animation;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Logo Sanctuary au démarrage du bureau : il couvre l'accueil pendant son chargement puis s'efface.</summary>
    void StartSplash()
    {
        try
        {
            if (StartHidden) { SplashLayer.Visibility = Visibility.Collapsed; return; }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(400)) { BeginTime = TimeSpan.FromMilliseconds(1300) };
            fade.Completed += (_, _) => SplashLayer.Visibility = Visibility.Collapsed;
            SplashLayer.BeginAnimation(OpacityProperty, fade);
        }
        catch { try { SplashLayer.Visibility = Visibility.Collapsed; } catch { } }
    }
}
