using System.Windows;
using System.Windows.Controls;
using Madfire.App.ViewModels;

namespace Madfire.App.Views;

public partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();

    private void OnHostPasswordChanged(object sender, RoutedEventArgs e) =>
        ((HomeViewModel)DataContext).HostPassword = ((PasswordBox)sender).Password;

    private void OnJoinPasswordChanged(object sender, RoutedEventArgs e) =>
        ((HomeViewModel)DataContext).JoinPassword = ((PasswordBox)sender).Password;
}
