namespace Madfire.App.Services;

/// <summary>Troca o tema do app, isolada para os view models não dependerem do WPF.</summary>
public interface IThemeService
{
    void Apply(ThemePreference preference);
}
