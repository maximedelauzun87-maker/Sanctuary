using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace RAWGame;

public partial class BigPictureWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PadBatInfo { public byte Type; public byte Level; }
    [DllImport("xinput1_4.dll")] static extern uint XInputGetBatteryInformation(uint index, byte devType, out PadBatInfo info);

    readonly TextBlock padBat = new() { FontSize = 18, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 18, 0), Foreground = Brushes.White };

    /// <summary>Batterie des manettes XInput allumées (en haut à droite, avec l'heure) : rouge quand elle est presque vide. Relue toutes les 20 s avec l'horloge, tant que le Big Picture est ouvert.</summary>
    void UpdateBatteries()
    {
        try
        {
            padBat.Inlines.Clear();
            for (uint i = 0; i < 4; i++)
            {
                PadBatInfo b;
                if (XInputGetBatteryInformation(i, 0, out b) != 0 || b.Type == 0) continue;          // pas de manette à ce numéro
                if (padBat.Inlines.Count > 0) padBat.Inlines.Add(new System.Windows.Documents.Run("   "));
                string icon; Brush col = Brushes.White;
                if (b.Type == 1) icon = "🔌";          // filaire
                else if (b.Level <= 1) { icon = "🪫"; col = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A)); }          // vide ou faible
                else icon = "🔋";
                padBat.Inlines.Add(new System.Windows.Documents.Run("🎮" + (i + 1) + " " + icon) { Foreground = col });
            }
            padBat.Visibility = padBat.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { padBat.Visibility = Visibility.Collapsed; }
    }
}
