using System.Windows;
using IPSwitcher.App.ViewModels;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

public partial class ProfileEditorWindow : FluentWindow
{
    public ProfileEditorWindow(ProfileEditorViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
