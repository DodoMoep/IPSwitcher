using System.IO;
using System.Windows;
using System.Windows.Threading;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Infrastructure.Logging;
using IPSwitcher.Infrastructure.Network;
using IPSwitcher.Infrastructure.Privileged;
using IPSwitcher.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace IPSwitcher.App;

public partial class App : Application
{
    private const string DataDirectoryOption = "--data-dir";
    private const string HelperFileName = "IPSwitcher.ElevatedHelper.exe";

    private SingleInstance? _singleInstance;
    private ServiceProvider? _services;
    private ILogger<App>? _logger;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        try
        {
            var paths = GetPaths(e.Args);

            // Two instances would overwrite each other's profiles.
            _singleInstance = new SingleInstance(paths.Root);
            if (!_singleInstance.IsFirst)
            {
                _singleInstance.ActivateFirst();
                Shutdown();
                return;
            }

            _services = ConfigureServices(paths).BuildServiceProvider();
            _logger = _services.GetRequiredService<ILogger<App>>();
            _logger.LogInformation("IPSwitcher started, data directory {Directory}", paths.Root);

            var settings = _services.GetRequiredService<SettingsService>();
            var corruptSettings = await settings.LoadAsync();
            Loc.SetLanguage(settings.Current.Language);
            var corruptProfiles = await _services.GetRequiredService<ProfileService>().LoadAsync();

            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
            _singleInstance.Activated += (_, _) => Dispatcher.BeginInvoke(window.BringToFront);

            var ui = _services.GetRequiredService<IUserInterface>();
            foreach (var file in new[] { corruptSettings, corruptProfiles }.OfType<string>())
            {
                _logger.LogWarning("Unreadable data file was preserved as {File}", file);
                await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Format("Error_CorruptFile", file));
            }

            var monitor = _services.GetRequiredService<NetworkMonitor>();
            await monitor.RefreshAsync();
            monitor.Start();
        }
        catch (Exception exception)
        {
            _logger?.LogCritical(exception, "Startup failed");
            MessageBox.Show(Loc.Format("Error_Startup", exception.Message), "IPSwitcher", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>"--data-dir" keeps test data apart from the user's own.</summary>
    private static AppPaths GetPaths(string[] args)
    {
        var index = Array.IndexOf(args, DataDirectoryOption);
        return index >= 0 && index + 1 < args.Length ? new AppPaths(args[index + 1]) : AppPaths.ForCurrentUser();
    }

    private static ServiceCollection ConfigureServices(AppPaths paths)
    {
        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => AppLogging.Create(paths.Logs));
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));

        services.AddSingleton<IDocumentStore<List<NetworkProfile>>>(_ => new JsonDocumentStore<List<NetworkProfile>>(paths.Profiles, () => []));
        services.AddSingleton<IDocumentStore<AppSettings>>(_ => new JsonDocumentStore<AppSettings>(paths.Settings, () => new AppSettings()));
        services.AddSingleton<IBackupStore>(p => new BackupStore(paths.Backups, p.GetRequiredService<ILogger<BackupStore>>()));

        services.AddSingleton<INetworkReader, WindowsNetworkReader>();
        services.AddSingleton<NetworkMonitor>();
        services.AddSingleton<INetworkMonitor>(p => p.GetRequiredService<NetworkMonitor>());
        services.AddSingleton<IRemoteSessionDetector, RemoteSessionDetector>();
        services.AddSingleton<IPrivilegedNetworkClient>(p => new ElevatedHelperClient(
            Path.Combine(AppContext.BaseDirectory, HelperFileName), p.GetRequiredService<ILogger<ElevatedHelperClient>>()));

        services.AddSingleton<ProfileService>();
        services.AddSingleton<ChangeService>();
        services.AddSingleton<ConflictAnalyzer>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<AdapterActions>();
        services.AddSingleton<IUserInterface, WindowsUserInterface>();
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<INavigationViewPageProvider, PageProvider>();

        services.AddSingleton<MainWindow>();
        services.AddSingleton<OverviewPage>().AddSingleton<OverviewViewModel>();
        services.AddSingleton<InterfacesPage>().AddSingleton<InterfacesViewModel>();
        services.AddSingleton<ProfilesPage>().AddSingleton<ProfilesViewModel>();
        services.AddSingleton<BackupsPage>().AddSingleton<BackupsViewModel>();
        services.AddSingleton<SettingsPage>().AddSingleton<SettingsViewModel>();
        services.AddSingleton<AboutPage>().AddSingleton<AboutViewModel>();
        return services;
    }

    /// <summary>Keeps the app running: a failed save or read is no reason to lose the rest.</summary>
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled exception");
        if (MainWindow?.IsLoaded != true)
        {
            return;
        }

        e.Handled = true;
        MessageBox.Show(Loc.Format("Error_Unexpected", e.Exception.Message), "IPSwitcher", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private sealed class PageProvider(IServiceProvider services) : INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => services.GetService(pageType);
    }
}
