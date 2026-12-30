using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Madcast.App.Views;

/// <summary>
/// Recuo dos filhos de um item da árvore. Fica menor depois de alguns níveis: inteiro, não deixaria largura
/// para o nome nas pastas muito aninhadas; nenhum, esconderia o que está dentro do quê.
/// </summary>
public sealed class TreeIndentConverter : IValueConverter
{
    private const int IndentedLevels = 4;
    private const double Indent = 16;
    private const double DeepIndent = 4;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var level = 0;
        for (var current = value as DependencyObject; current is not null and not TreeView; current = VisualTreeHelper.GetParent(current))
        {
            if (current is TreeViewItem)
                level++;
        }
        return new Thickness(level <= IndentedLevels ? Indent : DeepIndent, 0, 0, 0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
