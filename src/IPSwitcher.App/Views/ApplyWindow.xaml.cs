using System.ComponentModel;
using IPSwitcher.App.ViewModels;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

public partial class ApplyWindow : FluentWindow
{
    private readonly ApplyViewModel _viewModel;

    public ApplyWindow(ApplyViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Finished += (_, _) => Close();
        InitializeComponent();
    }

    /// <summary>The helper cannot be stopped halfway, so the window stays until the result is known.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _viewModel.IsRunning;
        base.OnClosing(e);
    }
}
