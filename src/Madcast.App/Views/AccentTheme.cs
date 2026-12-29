using System.Collections;
using System.Windows;
using System.Windows.Media;

namespace Madcast.App.Views;

/// <summary>
/// Troca a cor de destaque do Windows pela do Madcast. O tema Fluent copia a cor do sistema para
/// dezenas de pincéis ao carregar e ignora substituições de <c>SystemAccentColor</c>, então os
/// pincéis derivados dela são localizados pela cor e substituídos um a um.
/// </summary>
internal static class AccentTheme
{
    private static readonly SolidColorBrush Main = Frozen(0xE8, 0xB0, 0x4B);
    private static readonly SolidColorBrush Selection = Frozen(0x6B, 0x50, 0x1E);

    public static void Apply(Application application)
    {
        var bright = new HashSet<Color>
        {
            SystemColors.AccentColor, SystemColors.AccentColorLight1, SystemColors.AccentColorLight2, SystemColors.AccentColorLight3,
        };
        // Os tons escuros são fundo de seleção, com texto claro por cima.
        var dark = new HashSet<Color>
        {
            SystemColors.AccentColorDark1, SystemColors.AccentColorDark2, SystemColors.AccentColorDark3,
        };

        foreach (var (key, color) in application.Resources.MergedDictionaries.SelectMany(SolidBrushes).ToList())
        {
            if (bright.Contains(color))
                application.Resources[key] = IsSelectionBackground(key) ? Selection : Main;
            else if (dark.Contains(color))
                application.Resources[key] = Selection;
        }

        // A linha sob o campo em foco é um degradê, que precisa trocar só os tons de destaque.
        foreach (var (key, brush) in application.Resources.MergedDictionaries.SelectMany(Gradients).ToList())
        {
            if (!brush.GradientStops.Any(stop => bright.Contains(stop.Color)))
                continue;
            var copy = brush.Clone();
            foreach (var stop in copy.GradientStops.Where(stop => bright.Contains(stop.Color)))
                stop.Color = Main.Color;
            copy.Freeze();
            application.Resources[key] = copy;
        }
    }

    private static bool IsSelectionBackground(object key) =>
        key is string name && (name.Contains("SelectedText") || name.Contains("SelectionHighlight") || name.StartsWith("ListBoxItem"));

    private static IEnumerable<(object Key, Color Color)> SolidBrushes(ResourceDictionary dictionary) =>
        dictionary.Cast<DictionaryEntry>()
            .Where(entry => entry is { Key: string, Value: SolidColorBrush })
            .Select(entry => (entry.Key, ((SolidColorBrush)entry.Value!).Color))
            .Concat(dictionary.MergedDictionaries.SelectMany(SolidBrushes));

    private static IEnumerable<(object Key, LinearGradientBrush Brush)> Gradients(ResourceDictionary dictionary) =>
        dictionary.Cast<DictionaryEntry>()
            .Where(entry => entry is { Key: string, Value: LinearGradientBrush })
            .Select(entry => (entry.Key, (LinearGradientBrush)entry.Value!))
            .Concat(dictionary.MergedDictionaries.SelectMany(Gradients));

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
