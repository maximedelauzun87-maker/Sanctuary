using System.Windows;
using System.Windows.Controls;

namespace RAWGame;

/// <summary>Petite fenêtre pour saisir un texte (nom de collection).</summary>
public static class AskBox
{
    public static string Ask(Window owner, string title, string label, string initial = "")
    {
        string result = null;
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 8, 0, 12), MinWidth = 300 };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Annuler", IsCancel = true, MinWidth = 80 };
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = (System.Windows.Media.Brush)Application.Current.Resources["PanelBrush"],
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["TextBrush"] });
        panel.Children.Add(box); panel.Children.Add(buttons);
        w.Content = panel;
        ok.Click += (_, _) => { result = box.Text.Trim(); w.DialogResult = true; };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true && !string.IsNullOrWhiteSpace(result) ? result : null;
    }
}
