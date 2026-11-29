using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Nom de plateforme (collection) -> petit logo blanc.</summary>
public class PlatKeyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        PlatformIcons.Create(value as string ?? "", 14, Brushes.White);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
