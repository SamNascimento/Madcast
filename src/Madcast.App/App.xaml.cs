using System.Windows;
using Madcast.App.Services;
using Madcast.App.ViewModels;
using Madcast.App.Views;

namespace Madcast.App;

public partial class App : Application
{
    private ThemeService? _themes;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Start(e.Args);
        }
        catch (Exception error)
        {
            // Sem janela não há o que continuar: ficar aberto deixaria um processo invisível.
            MessageBox.Show($"O Madcast não conseguiu abrir:\n\n{error.Message}", "Madcast",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _themes?.Dispose();
        base.OnExit(e);
    }

    private void Start(string[] arguments)
    {
        var settings = AppSettings.Load(ReadProfile(arguments));
        // Antes da janela, para ela não aparecer escura e clarear em seguida.
        _themes = new ThemeService(this);
        _themes.Apply(settings.Theme);
        MainWindow = new MainWindow(new MainViewModel(settings, new Dialogs(), new AppearanceViewModel(settings, _themes)));
        MainWindow.Show();

        DispatcherUnhandledException += (_, error) =>
        {
            // Um erro em um painel não deve derrubar a mesa inteira, com todos conectados.
            MessageBox.Show($"Algo inesperado aconteceu:\n\n{error.Exception.Message}", "Madcast",
                MessageBoxButton.OK, MessageBoxImage.Error);
            error.Handled = true;
        };
    }

    /// <summary>Lê <c>--profile nome</c>, que permite abrir um segundo jogador no mesmo computador.</summary>
    private static string? ReadProfile(string[] arguments)
    {
        var index = Array.IndexOf(arguments, "--profile");
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }
}
