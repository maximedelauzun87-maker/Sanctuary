using System.Windows;

namespace RAWGame;

/// <summary>Petites aides communes (choix de dossier).</summary>
public partial class MainWindow
{
    // fonctions Windows utilisées par plusieurs fichiers (menu de jeu, souris manette)
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    bool abanLoading;          // utilisé par la page Recompilation pendant le chargement de ses réglages

    static string PickFolder(Window owner, string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dlg.ShowDialog(owner) == true ? dlg.FolderName : null;
    }
}
