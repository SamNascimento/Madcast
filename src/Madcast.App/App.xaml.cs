using System.Windows;
using Madcast.App.Services;
using Madcast.App.ViewModels;
using Madcast.App.Views;

namespace Madcast.App;

public partial class App : Application
{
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

    private void Start(string[] arguments)
    {
        AccentTheme.Apply(this);
        var settings = AppSettings.Load(ReadProfile(arguments));
        MainWindow = new MainWindow(new MainViewModel(settings, new Dialogs()));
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
