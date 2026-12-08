using System.IO;
using System.Windows;
using System.Windows.Threading;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.ViewModels.Tools;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Updates;
using IPSwitcher.Infrastructure.Diagnostics;
using IPSwitcher.Infrastructure.Logging;
using IPSwitcher.Infrastructure.Network;
using IPSwitcher.Infrastructure.Privileged;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Infrastructure.Updates;
using IPSwitcher.Infrastructure.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace IPSwitcher.App;

public partial class App : Application
{
    private const string DataDirectoryOption = "--data-dir";
    private const string TrayOption = "--tray";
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
            var corruptCategories = await _services.GetRequiredService<CategoryService>().LoadAsync();

            var corruptRoutes = await _services.GetRequiredService<ManagedRouteService>().LoadAsync();

            var corruptScanner = await _services.GetRequiredService<ScannerSettingsService>().LoadAsync();
            var corruptPorts = await _services.GetRequiredService<PortProfileService>().LoadAsync();
            var corruptScans = await _services.GetRequiredService<ScanProfileService>().LoadAsync();
            var corruptNotes = await _services.GetRequiredService<DeviceNoteService>().LoadAsync();

            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            _services.GetRequiredService<TrayIcon>();
            if (!e.Args.Contains(TrayOption))
            {
                window.Show();
            }
            else if (!settings.Current.CloseToTray)
            {
                window.WindowState = WindowState.Minimized;
                window.Show();
            }

            _singleInstance.Activated += (_, _) => Dispatcher.BeginInvoke(window.BringToFront);

            var ui = _services.GetRequiredService<IUserInterface>();
            foreach (var file in new[] { corruptSettings, corruptProfiles, corruptCategories, corruptRoutes, corruptScanner, corruptPorts, corruptScans, corruptNotes }.OfType<string>())
            {
                _logger.LogWarning("Unreadable data file was preserved as {File}", file);
                await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Format("Error_CorruptFile", file));
            }

            var monitor = _services.GetRequiredService<NetworkMonitor>();
            await monitor.RefreshAsync();
            monitor.Start();
            await OfferUnresolvedChangeAsync(monitor, ui);
            await _services.GetRequiredService<UpdateViewModel>().CheckAutomaticallyAsync();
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

    /// <summary>The previous run ended while a change was waiting for its confirmation.</summary>
    private async Task OfferUnresolvedChangeAsync(NetworkMonitor monitor, IUserInterface ui)
    {
        var backup = await _services!.GetRequiredService<ChangeService>().TakeUnresolvedAsync(monitor.Adapters);
        if (backup is not null && await ui.ConfirmAsync(
            Loc.Get("Unresolved_Title"), Loc.Format("Unresolved_Text", backup.Snapshot.Interface.Name), Loc.Get("History_Restore")))
        {
            await _services!.GetRequiredService<RestoreActions>().RestoreAsync(backup.Snapshot);
        }
    }

    /// <summary>The entry must lead to the same data directory as the running app.</summary>
    private static AutoStart CreateAutoStart(AppPaths paths)
    {
        var command = $"\"{Environment.ProcessPath}\" {TrayOption}";
        return new AutoStart("IPSwitcher", paths.Root == AppPaths.ForProgram(AppContext.BaseDirectory).Root ? command : $"{command} {DataDirectoryOption} \"{paths.Root}\"");
    }

    /// <summary>"--data-dir" keeps test data apart from the user's own.</summary>
    private static AppPaths GetPaths(string[] args)
    {
        var index = Array.IndexOf(args, DataDirectoryOption);
        return index >= 0 && index + 1 < args.Length ? new AppPaths(args[index + 1]) : AppPaths.ForProgram(AppContext.BaseDirectory);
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
        services.AddSingleton<IDocumentStore<List<ProfileCategory>>>(_ => new JsonDocumentStore<List<ProfileCategory>>(paths.Categories, () => []));
        services.AddSingleton<IDocumentStore<PendingChange>>(_ => new JsonDocumentStore<PendingChange>(paths.PendingChange, () => new PendingChange()));
        services.AddSingleton<IDocumentStore<List<ManagedRoute>>>(_ => new JsonDocumentStore<List<ManagedRoute>>(paths.ManagedRoutes, () => []));
        services.AddSingleton(p => RecordStores.Backups(paths, p.GetRequiredService<ILogger<App>>()));
        services.AddSingleton(p => RecordStores.History(paths, p.GetRequiredService<ILogger<App>>()));
        services.AddSingleton<IPackageFile, PackageFile>();
        services.AddSingleton(_ => CreateAutoStart(paths));

        services.AddSingleton<INetworkReader, WindowsNetworkReader>();
        services.AddSingleton<NetworkMonitor>();
        services.AddSingleton<INetworkMonitor>(p => p.GetRequiredService<NetworkMonitor>());
        services.AddSingleton<IRemoteSessionDetector, RemoteSessionDetector>();
        services.AddSingleton<IPrivilegedNetworkClient>(p => new ElevatedHelperClient(
            Path.Combine(AppContext.BaseDirectory, HelperFileName), p.GetRequiredService<ILogger<ElevatedHelperClient>>()));

        services.AddSingleton<ProfileService>();
        services.AddSingleton<CategoryService>();
        services.AddSingleton<TransferService>();
        services.AddSingleton<ManagedRouteService>();
        services.AddSingleton<ChangeService>();
        services.AddSingleton<ConflictAnalyzer>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<AdapterActions>();
        services.AddSingleton<TransferActions>();
        services.AddSingleton<RestoreActions>();
        services.AddSingleton<WindowsUserInterface>();
        services.AddSingleton<IUserInterface>(p => p.GetRequiredService<WindowsUserInterface>());
        services.AddSingleton<TrayIcon>();
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<INavigationViewPageProvider, PageProvider>();

        services.AddSingleton<IUpdateService>(_ => new GitHubUpdateService(new UpdateOptions(
            BuildInfo.Repository,
            BuildInfo.Version,
            AppPaths.IsPortable(AppContext.BaseDirectory) ? PackageKind.Portable : PackageKind.Installer,
            BuildInfo.Architecture,
            paths.Updates)));
        services.AddSingleton<UpdateViewModel>();

        services.AddSingleton<IProbe, NetworkProbe>();
        services.AddSingleton<IDnsClient, DnsClient>();
        services.AddSingleton<INetworkTables, NetworkTables>();
        services.AddSingleton<ILocalDiscovery, LocalDiscovery>();
        services.AddSingleton<PingViewModel>().AddSingleton<TracerouteViewModel>().AddSingleton<PortTestViewModel>().AddSingleton<DnsLookupViewModel>();
        services.AddSingleton<SubnetViewModel>().AddSingleton<RoutesViewModel>().AddSingleton<NeighborsViewModel>();

        services.AddSingleton<IDocumentStore<ScannerSettings>>(_ => new JsonDocumentStore<ScannerSettings>(paths.ScannerSettings, () => new ScannerSettings()));
        services.AddSingleton<IDocumentStore<List<PortProfile>>>(_ => new JsonDocumentStore<List<PortProfile>>(paths.PortProfiles, () => []));
        services.AddSingleton<PortProfileService>();
        services.AddSingleton<IDocumentStore<List<ScanProfile>>>(_ => new JsonDocumentStore<List<ScanProfile>>(paths.ScanProfiles, () => []));
        services.AddSingleton<IDocumentStore<List<DeviceNote>>>(_ => new JsonDocumentStore<List<DeviceNote>>(paths.DeviceNotes, () => []));
        services.AddSingleton<IScanHistoryStore>(p => new ScanHistoryStore(paths.ScanHistory, p.GetRequiredService<ILogger<ScanHistoryStore>>()));
        services.AddSingleton<ScanProfileService>().AddSingleton<DeviceNoteService>().AddSingleton<ScanHistoryService>();
        services.AddSingleton<IExportFile, ExportFile>();
        services.AddSingleton<ScannerStorage>().AddSingleton<ScannerActions>().AddSingleton<ScannerSettingsViewModel>();
        services.AddSingleton<IDocumentStore<VendorData>>(_ => new JsonDocumentStore<VendorData>(paths.Vendors, () => new VendorData()));
        services.AddSingleton<IVendorSource>(_ => new IeeeVendorSource(BuildInfo.Version.ToString()));
        services.AddSingleton<ScannerSettingsService>().AddSingleton<VendorService>().AddSingleton<NetworkScanner>();

        services.AddSingleton<MainWindow>();
        services.AddSingleton<OverviewPage>().AddSingleton<OverviewViewModel>();
        services.AddSingleton<InterfacesPage>().AddSingleton<InterfacesViewModel>();
        services.AddSingleton<ProfilesPage>().AddSingleton<ProfilesViewModel>();
        services.AddSingleton<CategoriesPage>().AddSingleton<CategoriesViewModel>();
        services.AddSingleton<ScannerPage>().AddSingleton<ScannerViewModel>().AddSingleton<VendorViewModel>();
        services.AddSingleton<PortSelectionViewModel>().AddSingleton<PortProfilesViewModel>().AddSingleton<DeviceActions>().AddSingleton<IDeviceLauncher, DeviceLauncher>();
        services.AddSingleton<ToolsPage>().AddSingleton<ToolsViewModel>();
        services.AddSingleton<HistoryPage>().AddSingleton<HistoryViewModel>();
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
