using System.Windows;
using IPSwitcher.App.ViewModels;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

public partial class ExportWindow : FluentWindow
{
    public ExportWindow(ExportViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}

public partial class ImportWindow : FluentWindow
{
    public ImportWindow(ImportViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
