using System.Windows;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Models;
using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.Views;

public partial class MainWindow : FluentWindow
{
    /// <summary>Below this width the navigation shows icons only.</summary>
    private const double CompactWidth = 960;

    private readonly SettingsService _settings;
    private AppTheme? _appliedTheme;

    public MainWindow(SettingsService settings, INavigationViewPageProvider pages, ISnackbarService snackbar)
    {
        _settings = settings;
        InitializeComponent();
        Navigation.SetPageProviderService(pages);
        snackbar.SetSnackbarPresenter(Snackbar);
        settings.Changed += (_, _) => ApplyTheme();
        Loaded += (_, _) =>
        {
            ApplyTheme();
            Navigation.Navigate(typeof(OverviewPage));
        };
        SizeChanged += OnSizeChanged;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void ApplyTheme()
    {
        var theme = _settings.Current.Theme;
        if (theme == _appliedTheme)
        {
            return;
        }

        _appliedTheme = theme;
        if (theme == AppTheme.System)
        {
            ApplicationThemeManager.ApplySystemTheme();
            SystemThemeWatcher.Watch(this);
        }
        else
        {
            SystemThemeWatcher.UnWatch(this);
            ApplicationThemeManager.Apply(theme == AppTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
        }
    }

    /// <summary>Reacts only when the threshold is crossed, so that a pane the user toggled stays that way.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var isCompact = e.NewSize.Width < CompactWidth;
        if (e.PreviousSize.Width == 0 || isCompact != e.PreviousSize.Width < CompactWidth)
        {
            Navigation.IsPaneOpen = !isCompact;
        }
    }
}
