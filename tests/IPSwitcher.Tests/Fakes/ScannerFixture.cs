using System.Net;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.ViewModels.Tools;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.Tests.Fakes;

internal sealed class FakeLauncher : IDeviceLauncher
{
    public List<(RemoteService Service, string Address, int? Port, string User)> Opened { get; } = [];

    public Exception? Error { get; set; }

    public void Open(RemoteService service, IPAddress address, int? port = null, string user = "")
    {
        if (Error is not null)
        {
            throw Error;
        }

        Opened.Add((service, address.ToString(), port, user));
    }
}

/// <summary>The scanner with everything it depends on; only the network, files and windows are simulated.</summary>
internal sealed class ScannerFixture : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CategoryService _categories;
    private readonly ScannerStorage _storage;
    private readonly SettingsService _appSettings = new(new MemoryDocument<AppSettings>(new AppSettings()));

    public ScannerFixture(params NetworkAdapterInfo[] adapters)
    {
        Monitor = new FakeMonitor(adapters);
        Settings = new ScannerSettingsService(Stored);
        Vendors = new VendorService(new MemoryDocument<VendorData>(new VendorData()), VendorSource, TimeProvider.System);
        Profiles = new ProfileService(new MemoryDocument<List<NetworkProfile>>([]), TimeProvider.System);
        _categories = new CategoryService(new MemoryDocument<List<ProfileCategory>>([]), Profiles);
        History = new ScanHistoryService(new ScanHistoryStore(_directory.Path, NullLogger<ScanHistoryStore>.Instance), Settings, TimeProvider.System);
        _storage = new ScannerStorage(Settings, PortProfiles, ScanProfiles, Notes, History, _categories, new ExportFile());
        Tools = new ToolsViewModel(
            new PingViewModel(Lan, Monitor, Ui),
            new TracerouteViewModel(Lan),
            new PortTestViewModel(Lan),
            new DnsLookupViewModel(Lan, Monitor, Ui),
            new SubnetViewModel(),
            new RoutesViewModel(Lan),
            new NeighborsViewModel(Lan),
            Monitor,
            Ui);
    }

    public FakeLan Lan { get; } = new();

    public FakeMonitor Monitor { get; }

    public FakeUserInterface Ui { get; } = new();

    public FakeLauncher Launcher { get; } = new();

    public FakeVendorSource VendorSource { get; } = new();

    public MemoryDocument<ScannerSettings> Stored { get; } = new(new ScannerSettings());

    public ScannerSettingsService Settings { get; }

    public VendorService Vendors { get; }

    public PortProfileService PortProfiles { get; } = new(new MemoryDocument<List<PortProfile>>([]));

    public ScanProfileService ScanProfiles { get; } = new(new MemoryDocument<List<ScanProfile>>([]), TimeProvider.System);

    public DeviceNoteService Notes { get; } = new(new MemoryDocument<List<DeviceNote>>([]), TimeProvider.System);

    public ScanHistoryService History { get; }

    public ProfileService Profiles { get; }

    public ToolsViewModel Tools { get; }

    public PortProfilesViewModel CreatePortProfiles() => new(PortProfiles, CreateTransfer(_directory.Path), Ui);

    public TransferActions CreateTransfer(string dataDirectory) => new(
        new TransferService(Profiles, _categories, TimeProvider.System), Profiles, _categories, _storage, _appSettings, new PackageFile(), new AppPaths(dataDirectory), Ui);

    /// <summary>Can be called again to simulate a restart.</summary>
    public ScannerViewModel Create() => new(
        new NetworkScanner(Lan, Lan, Lan, Lan, Monitor, TimeProvider.System),
        _storage,
        new VendorViewModel(Vendors, Settings, Ui, TimeProvider.System, NullLogger<VendorViewModel>.Instance),
        new PortSelectionViewModel(PortProfiles, CreatePortProfiles(), Settings, Ui),
        new DeviceActions(Tools, Launcher, Profiles, _storage, Monitor, Ui),
        Monitor,
        Ui,
        TimeProvider.System);

    public void Dispose()
    {
        Settings.Dispose();
        Vendors.Dispose();
        PortProfiles.Dispose();
        ScanProfiles.Dispose();
        Notes.Dispose();
        _directory.Dispose();
        _categories.Dispose();
        Profiles.Dispose();
        _appSettings.Dispose();
    }
}
