using System.ComponentModel;
using System.Windows;
using Madfire.App.Services;
using Microsoft.Win32;

namespace Madfire.App.Views;

/// <summary>
/// Troca as cores do app com as janelas abertas. O WPF percebe o dicionário Fluent novo e ajusta a
/// barra de título sozinho, então <c>Application.ThemeMode</c>, ainda experimental, não é usado.
/// </summary>
public sealed class ThemeService : IThemeService, IDisposable
{
    private const string FluentPath = "/PresentationFramework.Fluent;component/Themes/";
    private const string PalettePath = "Themes/Colors.";
    private const string StylesPath = "Themes/Madfire.xaml";

    private readonly Application _application;
    private readonly Func<bool> _isWindowsLight;
    private readonly Func<bool> _isHighContrast;
    private readonly Func<bool> _isTransparencyAllowed;
    private ThemePreference _preference;
    private (bool IsLight, bool IsHighContrast, bool IsTranslucent)? _applied;

    /// <param name="isWindowsLight">Substitui a leitura do Windows nos testes.</param>
    /// <param name="isHighContrast">Substitui a leitura do alto contraste nos testes.</param>
    /// <param name="isTransparencyAllowed">Substitui, nos testes, a pergunta se o vidro pode ser usado.</param>
    public ThemeService(Application application, Func<bool>? isWindowsLight = null, Func<bool>? isHighContrast = null,
        Func<bool>? isTransparencyAllowed = null)
    {
        _isTransparencyAllowed = isTransparencyAllowed ?? ReadTransparency;
        _application = application;
        _isWindowsLight = isWindowsLight ?? ReadWindowsTheme;
        _isHighContrast = isHighContrast ?? (() => SystemParameters.HighContrast);
        SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
    }

    public void Apply(ThemePreference preference)
    {
        _preference = preference;
        Refresh();
    }

    /// <summary>Os eventos são estáticos e manteriam este objeto vivo até o fim do processo.</summary>
    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnWindowsPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
    }

    // O aviso pode vir de outra thread e não diz o que mudou, mas conferir de novo é barato.
    private void OnWindowsPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        _application.Dispatcher.BeginInvoke(Refresh);

    /// <summary>
    /// O WPF guarda o alto contraste em cache e só o renova ao receber o aviso na janela dele, que pode
    /// ser depois do evento acima. Este vem com o cache já renovado.
    /// </summary>
    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            _application.Dispatcher.BeginInvoke(Refresh);
    }

    private void Refresh()
    {
        var isLight = _preference switch
        {
            ThemePreference.Light => true,
            ThemePreference.Dark => false,
            _ => _isWindowsLight(),
        };
        var isHighContrast = _isHighContrast();
        var isTranslucent = !isHighContrast && _isTransparencyAllowed();
        if (_applied == (isLight, isHighContrast, isTranslucent))
            return;
        if (_applied is null)
            KeepStyles();

        var name = isLight ? "Light" : "Dark";
        var colors = isHighContrast ? "HighContrast" : name;
        var palette = Load($"pack://application:,,,/Madfire;component/{PalettePath}{colors}.xaml");
        // No alto contraste valem as cores que a pessoa escolheu no Windows, em pares de fundo e texto.
        if (!isHighContrast)
            AccentTheme.AddTo(palette);
        if (!isTranslucent)
        {
            palette["BackdropBrush"] = palette["WindowBrush"];
            palette["ChromeBrush"] = palette["PanelBrush"];
        }
        // A paleta entra primeiro porque o Fluent lê a cor de destaque ao carregar.
        Replace(PalettePath, palette);
        Replace(FluentPath, Load($"pack://application:,,,{FluentPath}Fluent.{(isHighContrast ? "HC" : name)}.xaml"));
        _applied = (isLight, isHighContrast, isTranslucent);
    }

    /// <summary>
    /// Guarda os estilos do Fluent para que só as cores mudem depois. Os temas têm estilos iguais, mas
    /// cada dicionário traz instâncias novas, e com elas o WPF refaria a tela inteira: sumiriam a senha
    /// digitada, o texto ainda não gravado, a rolagem e a largura das colunas.
    /// </summary>
    private void KeepStyles()
    {
        var fluent = Find(FluentPath);
        var styles = new ResourceDictionary();
        foreach (var key in fluent.Keys)
        {
            if (fluent[key] is Style style)
                styles.Add(key, style);
        }
        // Antes dos estilos do app, que ampliam os do Fluent e precisam prevalecer.
        var merged = _application.Resources.MergedDictionaries;
        merged.Insert(merged.IndexOf(Find(StylesPath)), styles);
    }

    private static ResourceDictionary Load(string address) => new() { Source = new Uri(address) };

    /// <summary>
    /// Procura pelo endereço porque o WPF substitui o dicionário Fluent por uma cópia dele, e uma
    /// referência guardada aqui deixaria de valer.
    /// </summary>
    private void Replace(string path, ResourceDictionary dictionary)
    {
        var merged = _application.Resources.MergedDictionaries;
        merged[merged.IndexOf(Find(path))] = dictionary;
    }

    private ResourceDictionary Find(string path) =>
        _application.Resources.MergedDictionaries.Last(d => d.Source?.OriginalString.Contains(path) == true);

    /// <summary>
    /// O Mica que o WPF aplica só existe a partir do Windows 11 22H2, e a pessoa pode desligar a
    /// transparência. Nos dois casos uma cor translúcida ficaria sobre um fundo preto.
    /// </summary>
    private static bool ReadTransparency() =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)
        && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not 0;

    /// <summary>Sem o valor no registro, o Windows mostra os aplicativos claros.</summary>
    private static bool ReadWindowsTheme() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;
}
