using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Madcast.App.Services;

namespace Madcast.App.ViewModels;

/// <summary>Escolha de tema, a mesma na tela inicial e na mesa.</summary>
public sealed class AppearanceViewModel(AppSettings settings, IThemeService themes) : ObservableObject
{
    // Cópia própria: outra janela pode mudar o valor gravado sem mudar o tema desta.
    private ThemePreference _selected = settings.Theme;

    /// <summary>Traz a mensagem para a pessoa quando a escolha vale só até fechar o app.</summary>
    public event Action<string>? SaveFailed;

    /// <summary>Na ordem de <see cref="ThemePreference"/>.</summary>
    public IReadOnlyList<string> Options { get; } = ["Igual ao Windows", "Claro", "Escuro"];

    public int SelectedIndex
    {
        get => (int)_selected;
        set
        {
            // O ComboBox informa -1 enquanto a tela é montada ou desfeita.
            if (value < 0 || value >= Options.Count || value == SelectedIndex)
                return;
            _selected = (ThemePreference)value;
            settings.ChooseTheme(_selected);
            OnPropertyChanged();
            themes.Apply(_selected);
            try
            {
                settings.Save();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // O binding do ComboBox engoliria a exceção sem ninguém ficar sabendo.
                SaveFailed?.Invoke("O tema mudou, mas não consegui salvar a escolha. Ela pode se perder ao fechar o Madcast.");
            }
        }
    }
}
