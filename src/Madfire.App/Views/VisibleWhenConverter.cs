using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Madfire.App.Views;

/// <summary>
/// Mostra o elemento quando o valor é verdadeiro, diferente de zero ou não vazio. O parâmetro <c>not</c> inverte.
/// </summary>
public sealed class VisibleWhenConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isTrue = value switch
        {
            null => false,
            bool flag => flag,
            string text => text.Length > 0,
            int number => number != 0,
            ICollection items => items.Count > 0,
            _ => true,
        };
        return isTrue != (parameter as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
