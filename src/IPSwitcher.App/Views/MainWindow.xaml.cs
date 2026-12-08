using System.ComponentModel;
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
    private bool _followsSystem;
    private Type _startPage = typeof(OverviewPage);

    public MainWindow(SettingsService settings, INavigationViewPageProvider pages, ISnackbarService snackbar)
    {
        _settings = settings;
        InitializeComponent();
        Navigation.SetPageProviderService(pages);
        snackbar.SetSnackbarPresenter(Snackbar);
        settings.Changed += (_, _) => ApplyTheme();
        Loaded += (_, _) =>
        {
            FollowSystem();
            Navigation.Navigate(_startPage);
        };

        // Not on Loaded: dialogs can appear while this window has never been shown.
        ApplyTheme();
        SizeChanged += OnSizeChanged;
    }

    public void ShowPage(Type page)
    {
        if (IsLoaded)
        {
            Navigation.Navigate(page);
        }
        else
        {
            _startPage = page;
        }

        BringToFront();
    }

    public void BringToFront()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    /// <summary>With the notification area enabled, only its menu ends the app.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_settings.Current.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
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
        }
        else
        {
            ApplicationThemeManager.Apply(theme == AppTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
        }

        FollowSystem();
    }

    /// <summary>Reacts to changes of the Windows theme. The library can do this only for a window that has been shown.</summary>
    private void FollowSystem()
    {
        var follows = _settings.Current.Theme == AppTheme.System;
        if (!IsLoaded || follows == _followsSystem)
        {
            return;
        }

        _followsSystem = follows;
        if (follows)
        {
            SystemThemeWatcher.Watch(this);
        }
        else
        {
            SystemThemeWatcher.UnWatch(this);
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
