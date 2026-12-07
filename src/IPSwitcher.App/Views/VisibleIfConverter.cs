using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace IPSwitcher.App.Views;

/// <summary>Collapsed for null, false, empty text and empty lists. The parameter "Not" inverts the result.</summary>
public sealed class VisibleIfConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value switch
        {
            null => false,
            bool flag => flag,
            string text => text.Length > 0,
            ICollection list => list.Count > 0,
            _ => true,
        };
        return visible != (parameter is "Not") ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
