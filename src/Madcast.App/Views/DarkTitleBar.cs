using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Madcast.App.Views;

internal static partial class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;

    /// <summary>O WPF não pinta a barra de título; sem isto ela ficaria branca sobre o app escuro.</summary>
    public static void Apply(Window window) => window.SourceInitialized += (_, _) =>
    {
        var enabled = 1;
        // Em versões do Windows sem suporte a chamada só devolve erro, e a barra fica clara.
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
    };

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
