using System.Windows;
using Madcast.App.Services;
using Madcast.Core.Contracts;
using Microsoft.Win32;

namespace Madcast.App.Views;

public sealed class Dialogs : IDialogs
{
    private static Window? Owner => Application.Current.MainWindow;

    public PromptResult? Prompt(PromptRequest request)
    {
        var window = new PromptWindow(request) { Owner = Owner };
        return window.ShowDialog() == true ? window.Result : null;
    }

    public bool Confirm(string message) =>
        MessageBox.Show(Owner!, message, "Madcast", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            == MessageBoxResult.Yes;

    public IReadOnlyList<string> PickAudioFiles()
    {
        var patterns = string.Join(";", RoomProtocol.AudioExtensions.Select(e => "*" + e));
        var dialog = new OpenFileDialog { Filter = $"Áudio ({patterns})|{patterns}", Multiselect = true, Title = "Escolher áudios" };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : [];
    }

    public void ShowAbout() => new AboutWindow { Owner = Owner }.ShowDialog();
}
