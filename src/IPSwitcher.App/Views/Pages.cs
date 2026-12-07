using System.Windows.Controls;
using IPSwitcher.App.ViewModels;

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
