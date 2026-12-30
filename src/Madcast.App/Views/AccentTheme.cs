using System.Windows;
using System.Windows.Media;

namespace Madcast.App.Views;

/// <summary>
/// Troca a cor de destaque do Windows pela do Madcast. O tema Fluent cria dezenas de pincéis a
/// partir das cores de <see cref="SystemColors"/>, então basta substituí-las antes de ele carregar.
/// </summary>
internal static class AccentTheme
{
    // O Fluent claro usa os tons escuros nos botões, e o escuro usa os claros. Nenhum dos dois os usa em seleções.
    private static readonly ResourceKey[] Shades =
    [
        SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight3Key,
        SystemColors.AccentColorDark1Key, SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark3Key,
    ];

    // O Fluent põe preto ou branco puro sobre o destaque, sem saber qual é a cor de verdade.
    private static readonly string[] Foregrounds =
        ["AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
        "CheckBoxCheckGlyphForeground"];

    /// <summary>
    /// Grava as substituições na própria paleta. Assim elas saem junto com ela na troca de tema, sem
    /// deixar restos do anterior.
    /// </summary>
    public static void AddTo(ResourceDictionary palette)
    {
        var accent = ((SolidColorBrush)palette["AccentBrush"]).Color;
        foreach (var key in Shades)
            palette[key] = accent;

        // O Fluent usa a cor base só como fundo de seleção.
        palette[SystemColors.AccentColorKey] = ((SolidColorBrush)palette["SelectionBrush"]).Color;

        // O Fluent deixa o botão pressionado translúcido, com o texto também: os dois somados não se leem.
        palette["AccentButtonBackgroundPressed"] = palette["AccentPressedBrush"];

        foreach (var key in Foregrounds)
            palette[key] = palette["OnAccentBrush"];
    }
}
