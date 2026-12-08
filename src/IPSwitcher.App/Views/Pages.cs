using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.ViewModels.Tools;

namespace IPSwitcher.App.Views;

public partial class OverviewPage : Page
{
    public OverviewPage(OverviewViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class InterfacesPage : Page
{
    public InterfacesPage(InterfacesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class ProfilesPage : Page
{
    public ProfilesPage(ProfilesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class CategoriesPage : Page
{
    public CategoriesPage(CategoriesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

public partial class ScannerPage : Page
{
    private readonly ScannerViewModel _viewModel;

    public ScannerPage(ScannerViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        var view = CollectionViewSource.GetDefaultView(viewModel.Items);
        view.Filter = item => viewModel.Matches((ScanItem)item);
        view.SortDescriptions.Add(new SortDescription(nameof(ScanItem.SortKey), ListSortDirection.Ascending));
        AddressColumn.SortDirection = ListSortDirection.Ascending;
        viewModel.FilterChanged += (_, _) => view.Refresh();

        // The list of selected rows stays the same object, so the button does not notice changes by itself.
        Results.SelectionChanged += (_, _) =>
        {
            viewModel.RecheckCommand.NotifyCanExecuteChanged();
            viewModel.RecheckPortsCommand.NotifyCanExecuteChanged();
        };
        Results.MouseDoubleClick += OnDoubleClick;
        Results.PreviewMouseRightButtonDown += OnRightClick;
        Loaded += async (_, _) => await viewModel.Vendor.LoadAsync();

        ShowColumns();
        foreach (var column in viewModel.Columns)
        {
            column.PropertyChanged += (_, _) => ShowColumns();
        }

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.Columns))
            {
                ShowColumns();
            }
        };
        Results.ColumnReordered += async (_, _) =>
            await viewModel.SetColumnOrderAsync([.. Results.Columns.OrderBy(c => c.DisplayIndex).Select(c => c.SortMemberPath)]);
    }

    private void ShowColumns()
    {
        for (var i = 0; i < _viewModel.Columns.Count; i++)
        {
            var column = Results.Columns.Single(c => c.SortMemberPath == _viewModel.Columns[i].Name);
            column.DisplayIndex = i;
            column.Visibility = _viewModel.Columns[i].IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Clicks on headers and scroll bars arrive here as well.</summary>
    private DataGridRow? FindRow(MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject source ? ItemsControl.ContainerFromElement(Results, source) as DataGridRow : null;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && FindRow(e) is not null)
        {
            _viewModel.Devices.ShowDetailsCommand.Execute(null);
        }
    }

    /// <summary>The menu has to apply to the row under the mouse. A selection of several rows that contains it is kept.</summary>
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (FindRow(e) is { IsSelected: false } row)
        {
            Results.SelectedItem = row.Item;
        }
    }
}

public partial class ToolsPage : Page
{
    public ToolsPage(ToolsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Tabs.SelectionChanged += (_, e) =>
        {
            // The event also bubbles up from lists inside the tabs.
            if (e.OriginalSource != Tabs)
            {
                return;
            }

            if (Tabs.SelectedItem == RoutesTab)
            {
                viewModel.Routes.LoadCommand.Execute(null);
            }
            else if (Tabs.SelectedItem == NeighborsTab)
            {
                viewModel.Neighbors.LoadCommand.Execute(null);
            }
        };
    }
}

public partial class HistoryPage : Page
{
    public HistoryPage(HistoryViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();

        // Every change adds an entry, so the list is read again on each visit.
        Loaded += (_, _) => viewModel.LoadCommand.Execute(null);
    }
}

public partial class SettingsPage : Page
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await viewModel.Scanner.Scanner.Vendor.LoadAsync();
    }
}

public partial class AboutPage : Page
{
    public AboutPage(AboutViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
