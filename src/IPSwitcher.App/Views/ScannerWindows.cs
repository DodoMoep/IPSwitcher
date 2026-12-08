using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IPSwitcher.App.ViewModels;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

/// <summary>Methods and ports; used by the scanner and the settings.</summary>
public partial class ScannerMethods : UserControl
{
    public ScannerMethods() => InitializeComponent();
}

/// <summary>Time limits, speed and vendor data; used by the scanner and the settings.</summary>
public partial class ScannerLimits : UserControl
{
    public ScannerLimits() => InitializeComponent();
}

public partial class PortProfilesWindow : FluentWindow
{
    public PortProfilesWindow(PortProfilesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class PortProfileWindow : FluentWindow
{
    public PortProfileWindow(PortProfileEditorViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}

public partial class ScanProfilesWindow : FluentWindow
{
    public ScanProfilesWindow(ScanProfilesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();

        // The view model lives longer than the window.
        viewModel.Finished += OnFinished;
        Closed += (_, _) => viewModel.Finished -= OnFinished;
    }

    private void OnFinished(object? sender, EventArgs e) => Close();
}

public partial class ScanProfileWindow : FluentWindow
{
    public ScanProfileWindow(ScanProfileEditorViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}

public partial class ScanHistoryWindow : FluentWindow
{
    private readonly ScanHistoryViewModel _viewModel;

    public ScanHistoryWindow(ScanHistoryViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        viewModel.Finished += OnFinished;
        Closed += (_, _) => viewModel.Finished -= OnFinished;
        Loaded += (_, _) => viewModel.LoadCommand.Execute(null);
        Scans.SelectionChanged += (_, _) => viewModel.NotifySelectionChanged();
    }

    private void OnFinished(object? sender, EventArgs e) => Close();

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Scans, source) is DataGridRow
            && _viewModel.ShowCommand.CanExecute(Scans.SelectedItems))
        {
            _viewModel.ShowCommand.Execute(Scans.SelectedItems);
        }
    }
}

public partial class ScanComparisonWindow : FluentWindow
{
    public ScanComparisonWindow(ScanComparisonViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class ScanExportWindow : FluentWindow
{
    public ScanExportWindow(ScanExportViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}

public partial class DeviceWindow : FluentWindow
{
    public DeviceWindow(DeviceViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
