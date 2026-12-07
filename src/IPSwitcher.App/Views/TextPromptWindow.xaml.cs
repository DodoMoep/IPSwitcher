using System.Windows;
using IPSwitcher.App.ViewModels;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

public partial class TextPromptWindow : FluentWindow
{
    public TextPromptWindow(TextPromptViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
