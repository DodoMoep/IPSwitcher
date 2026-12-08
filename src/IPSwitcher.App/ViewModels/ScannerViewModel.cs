using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

public enum ScanFilter
{
    /// <summary>Also devices that were found earlier and do not answer any more.</summary>
    Found,

    /// <summary>In none of the stored scans.</summary>
    New,
    All,
    Reachable,
    NoAnswer,
    OpenPorts,
    WithName,
    WithoutName,
}

public sealed partial class ScannerViewModel : ObservableObject
{
    /// <summary>Ask before trying to open more connections than this.</summary>
    private const long ConnectionWarning = 100_000;

    /// <summary>From here on it is faster to build the table anew than to change single rows.</summary>
    private const int MaxSingleUpdates = 50;

    private static readonly Option<string?> _allVendors = new(null, Loc.Get("Scan_AllVendors"));

    /// <summary>Results are shown in batches; a list that changes hundreds of times per second would block the window.</summary>
    private static readonly TimeSpan _refreshInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Stored as soon as they change, so that the settings show the same.</summary>
    private static readonly HashSet<string?> _storedProperties =
    [
        nameof(UsesPing), nameof(UsesArp), nameof(ResolvesNames), nameof(UsesNetBios), nameof(UsesMdns), nameof(ChecksSilentAddresses), nameof(DnsServer),
        nameof(PingTimeout), nameof(PingAttempts), nameof(DnsTimeout), nameof(PortTimeout), nameof(PortParallelism), nameof(PortsPerSecond),
        nameof(Parallelism), nameof(AddressesPerSecond), nameof(WarningThreshold), nameof(MaxAddresses),
    ];

    private readonly NetworkScanner _scanner;
    private readonly ScannerStorage _storage;
    private readonly ScannerSettingsService _settings;
    private readonly INetworkMonitor _monitor;
    private readonly IUserInterface _ui;
    private readonly TimeProvider _time;
    private IReadOnlyList<Ipv4Range> _ranges = [];
    private string _proposedRange = string.Empty;
    private CancellationTokenSource? _stop;
    private IReadOnlyList<int> _portFilter = [];
    private IReadOnlyDictionary<string, KnownDevice> _known = new Dictionary<string, KnownDevice>();
    private (DateTimeOffset StartedAt, string Ranges, AddressEntry Source)? _shown;
    private bool _isUpdating;
    private bool _isLoading = true;
    private bool _isFromHistory;

    public ScannerViewModel(
        NetworkScanner scanner,
        ScannerStorage storage,
        VendorViewModel vendor,
        PortSelectionViewModel ports,
        DeviceActions devices,
        INetworkMonitor monitor,
        IUserInterface ui,
        TimeProvider time)
    {
        _scanner = scanner;
        _storage = storage;
        _settings = storage.Settings;
        _monitor = monitor;
        _ui = ui;
        _time = time;
        Vendor = vendor;
        Ports = ports;
        Devices = devices;
        vendor.Changed += (_, _) => ShowVendors();
        ports.PropertyChanged += (_, _) =>
        {
            NotifyCanScan();
            OnChoiceChanged();
        };
        devices.IsFound = address => Items.Find(address) is { WasFound: true };

        Columns = ScanColumn.Create(_settings.Current.Columns);
        foreach (var column in Columns)
        {
            column.PropertyChanged += async (_, _) => await SaveColumnsAsync();
        }

        LoadSettings();
        Profiles = new ScanProfilesViewModel(this, storage, ui);
        History = new ScanHistoryViewModel(this, storage.History, ui);
        _settings.Replaced += (_, _) => ui.Post(OnSettingsReplaced);
        storage.Notes.Changed += (_, _) => ui.Post(ShowNotes);
        monitor.Changed += (_, _) => ui.Post(UpdateInterfaces);
        UpdateInterfaces();
        _isLoading = false;
    }

    /// <summary>Raised when the visible rows have to be determined again.</summary>
    public event EventHandler? FilterChanged;

    public VendorViewModel Vendor { get; }

    public PortSelectionViewModel Ports { get; }

    public DeviceActions Devices { get; }

    public ScanProfilesViewModel Profiles { get; }

    public ScanHistoryViewModel History { get; }

    public IReadOnlyList<ScanColumn> Columns { get; private set; }

    public IReadOnlyList<Option<ScanFilter>> Filters { get; } = Options.Of<ScanFilter>();

    /// <summary>Vendors that occur in the results.</summary>
    public ObservableCollection<Option<string?>> Vendors { get; } = [_allVendors];

    /// <summary>All results, including those hidden by the filter.</summary>
    public ScanItemCollection Items { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> PingTimeouts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> AttemptCounts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> DnsTimeouts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> PortTimeouts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> PortParallelismValues { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> PortRates { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> ParallelismValues { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> Rates { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> Thresholds { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<int>> Limits { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<NetworkAdapterInfo>> Interfaces { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InterfaceText), nameof(DnsNote))]
    public partial Option<NetworkAdapterInfo>? Interface { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Option<AddressEntry>> Sources { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand))]
    public partial Option<AddressEntry>? Source { get; set; }

    [ObservableProperty]
    public partial string RangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RangeSummary { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string RangeError { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand))]
    public partial bool UsesPing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand))]
    public partial bool UsesArp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DnsNote))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand))]
    public partial bool ResolvesNames { get; set; }

    [ObservableProperty]
    public partial bool UsesNetBios { get; set; }

    [ObservableProperty]
    public partial bool UsesMdns { get; set; }

    [ObservableProperty]
    public partial bool ChecksSilentAddresses { get; set; }

    [ObservableProperty]
    public partial int PortTimeout { get; set; }

    [ObservableProperty]
    public partial int PortParallelism { get; set; }

    [ObservableProperty]
    public partial int PortsPerSecond { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DnsError), nameof(DnsNote))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand))]
    public partial string DnsServer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int PingTimeout { get; set; }

    [ObservableProperty]
    public partial int PingAttempts { get; set; }

    [ObservableProperty]
    public partial int DnsTimeout { get; set; }

    [ObservableProperty]
    public partial int Parallelism { get; set; }

    [ObservableProperty]
    public partial int AddressesPerSecond { get; set; }

    [ObservableProperty]
    public partial int WarningThreshold { get; set; }

    [ObservableProperty]
    public partial int MaxAddresses { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(RecheckCommand), nameof(RecheckPortsCommand), nameof(StopCommand), nameof(ClearCommand), nameof(ExportCommand))]
    public partial bool IsScanning { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    /// <summary>Most addresses of a network usually do not answer, so they are hidden at first.</summary>
    [ObservableProperty]
    public partial ScanFilter Filter { get; set; }

    /// <summary>Null only for a moment while the list is being changed.</summary>
    [ObservableProperty]
    public partial Option<string?>? VendorFilter { get; set; } = _allVendors;

    /// <summary>Shows only devices at which one of these ports is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortFilterError))]
    public partial string PortFilter { get; set; } = string.Empty;

    public string PortFilterError => string.IsNullOrWhiteSpace(PortFilter) ? string.Empty : PortSelectionViewModel.GetError(PortFilter);

    public bool IsIdle => !IsScanning;

    public string InterfaceText
    {
        get
        {
            if (Interface?.Value is not { } adapter)
            {
                return Loc.Get("Scan_NoInterface");
            }

            var parts = new List<string> { adapter.Identity.Description, Loc.Of(adapter.Status) };
            parts.AddRange(adapter.Ipv4Addresses.Select(Describe.AddressWithMask));
            if (adapter.Ipv4Gateways.Count > 0)
            {
                parts.Add(Loc.Format("Scan_Gateway", string.Join(", ", adapter.Ipv4Gateways)));
            }

            parts.AddRange(adapter.Configuration?.Ipv6?.Addresses.Select(Describe.Ipv6Address) ?? []);
            return string.Join(" · ", parts);
        }
    }

    public string DnsError =>
        string.IsNullOrWhiteSpace(DnsServer) || AnyIpAddress.TryNormalize(DnsServer, out _, out _) ? string.Empty : Loc.Of(Core.Validation.ValidationCode.InvalidDnsServer);

    /// <summary>Tells when names cannot be asked for, or not reliably through the chosen interface.</summary>
    public string DnsNote
    {
        get
        {
            if (!ResolvesNames || DnsError.Length > 0 || Interface?.Value is not { } adapter)
            {
                return string.Empty;
            }

            return NetworkScanner.GetDnsServer(adapter, CreateOptions()) switch
            {
                null => Loc.Get("Scan_NoDnsServer"),
                { AddressFamily: System.Net.Sockets.AddressFamily.InterNetworkV6 } server => Loc.Format("Scan_DnsUnbound", server),
                _ => string.Empty,
            };
        }
    }

    private bool CanScan => !IsScanning && Source is not null && (UsesPing || UsesArp || ResolvesNames || UsesNetBios || UsesMdns || Ports.IsEnabled)
        && DnsError.Length == 0 && (!Ports.IsEnabled || Ports.Error.Length == 0);

    private bool CanStart => CanScan && RangeError.Length == 0 && _ranges.Count > 0;

    private bool CanClear => !IsScanning && Items.Count > 0;

    public bool Matches(ScanItem item) =>
        MatchesFilter(item)
        && (VendorFilter?.Value is not { } vendor || item.Vendor == vendor)
        && (_portFilter.Count == 0 || (item.Result.Ports?.Open ?? []).Intersect(_portFilter).Any())
        && item.Contains(Search.Trim());

    /// <summary>What is chosen at the moment.</summary>
    public ScanConfiguration GetConfiguration() => new()
    {
        Interface = Interface?.Value.Identity,
        SourceAddress = Source?.Value.Address,
        Ranges = RangeText.Trim(),
        Options = CreateOptions(),
        PortProfileId = Ports.Profile?.Value?.Id,
    };

    /// <summary>The interface does not count, because a profile can be used with another one if its own is missing.</summary>
    public bool IsChosen(ScanConfiguration configuration) =>
        CreateOptions() == configuration.Options && RangeText.Trim() == (configuration.Ranges.Length == 0 ? _proposedRange : configuration.Ranges);

    /// <summary>Fills everything in, but does not start a scan.</summary>
    public void Apply(ScanConfiguration configuration)
    {
        _isLoading = true;
        var adapter = configuration.Interface?.FindIn([.. Interfaces.Select(i => i.Value)]);
        if (adapter is not null)
        {
            Interface = Interfaces.First(i => i.Value.Id == adapter.Id);
        }

        Source = Sources.FirstOrDefault(s => s.Value.Address == configuration.SourceAddress) ?? (adapter is null ? Source : Sources.FirstOrDefault());
        RangeText = configuration.Ranges;
        ProposeRange();
        LoadOptions(configuration.Options, configuration.PortProfileId);
        _isLoading = false;
        OnChoiceChanged();
        if (configuration.Interface is { } wanted && adapter is null)
        {
            Status = Loc.Format("Scan_InterfaceMissing", wanted.Name, Interface?.Text ?? "–");
        }
    }

    public async Task RepeatAsync(ScanConfiguration configuration)
    {
        Apply(configuration);

        // Through another interface it would not be the same scan.
        if (configuration.Interface is { } wanted && wanted.FindIn([.. Interfaces.Select(i => i.Value)]) is null)
        {
            return;
        }

        if (StartCommand.CanExecute(null))
        {
            await StartCommand.ExecuteAsync(null);
        }
    }

    /// <summary>Shows the results of an earlier scan instead of the current ones.</summary>
    public async Task ShowAsync(ScanRecord record)
    {
        Status = Loc.Get("Scan_ReadingHistory");
        _known = await _storage.History.GetKnownDevicesAsync(record.StartedAt);
        Clear();
        _isFromHistory = true;
        var source = new AddressEntry(record.Configuration.SourceAddress ?? string.Empty, record.PrefixLength);
        _shown = (record.StartedAt, record.Configuration.Ranges, source);
        Devices.Ranges = record.Configuration.Ranges;
        Devices.Origin = Interfaces.Select(i => i.Value).FirstOrDefault(a => a.Ipv4Addresses.Any(i => i.Address == source.Address && i.PrefixLength == source.PrefixLength)) is { } adapter
            ? (adapter, source)
            : null;
        Refresh(record.Results);
        Status = Loc.Format("Scan_FromHistory", record.StartedAt.LocalDateTime, Loc.Of(record.End), record.FoundCount, Describe.Duration(record.Duration));
        NotifyResults();
    }

    /// <param name="names">All columns in their new order.</param>
    public Task SetColumnOrderAsync(IList<string> names)
    {
        Columns = [.. Columns.OrderBy(c => names.IndexOf(c.Name))];
        OnPropertyChanged(nameof(Columns));
        return SaveColumnsAsync();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_storedProperties.Contains(e.PropertyName) || e.PropertyName == nameof(RangeText))
        {
            OnChoiceChanged();
        }
    }

    partial void OnSearchChanged(string value) => FilterChanged?.Invoke(this, EventArgs.Empty);

    partial void OnFilterChanged(ScanFilter value) => FilterChanged?.Invoke(this, EventArgs.Empty);

    partial void OnVendorFilterChanged(Option<string?>? value) => FilterChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Incomplete input does not hide anything.</summary>
    partial void OnPortFilterChanged(string value)
    {
        _portFilter = PortList.TryParse(value, out var ports, out _) ? ports : [];
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnUsesNetBiosChanged(bool value) => NotifyCanScan();

    partial void OnUsesMdnsChanged(bool value) => NotifyCanScan();

    partial void OnInterfaceChanged(Option<NetworkAdapterInfo>? value) => UpdateSources();

    partial void OnSourceChanged(Option<AddressEntry>? value) => ProposeRange();

    partial void OnRangeTextChanged(string value) => UpdateRanges();

    partial void OnMaxAddressesChanged(int value) => UpdateRanges();

    private static IReadOnlyList<Option<int>> Numbers(int current, string format, params int[] values) =>
        [.. values.Append(current).Distinct().Order().Select(v => new Option<int>(v, string.Format(CultureInfo.CurrentCulture, format, v)))];

    private void LoadSettings()
    {
        WarningThreshold = _settings.Current.WarningThreshold;
        MaxAddresses = _settings.Current.MaxAddresses;
        Thresholds = Numbers(WarningThreshold, "{0:N0}", 256, 1024, 4096, 65_536);
        Limits = Numbers(MaxAddresses, "{0:N0}", 1024, 4096, 65_536, ScannerSettings.AbsoluteMaxAddresses);
        LoadOptions(_settings.Current.Options, _settings.Current.PortProfileId);
    }

    private void LoadOptions(ScanOptions options, Guid? portProfileId)
    {
        // The lists first: a combo box can only select what it offers.
        PingTimeouts = Numbers(options.PingTimeoutMilliseconds, "{0} ms", 250, 500, 1000, 2000, 5000);
        AttemptCounts = Numbers(options.PingAttempts, "{0}", 1, 2, 3, 4, 5);
        DnsTimeouts = Numbers(options.DnsTimeoutMilliseconds, "{0} ms", 500, 1000, 2000, 5000);
        PortTimeouts = Numbers(options.PortTimeoutMilliseconds, "{0} ms", 250, 500, 1000, 2000, 5000);
        PortParallelismValues = Numbers(options.PortParallelism, "{0}", 1, 4, 8, 16, 32, ScanOptions.MaxPortParallelism);
        PortRates = Numbers(options.PortsPerSecond, "{0:N0}", 50, 100, 250, 500, 1000, 5000);
        ParallelismValues = Numbers(options.Parallelism, "{0}", 8, 16, 32, 64, ScanOptions.MaxParallelism);
        Rates = Numbers(options.AddressesPerSecond, "{0}", 10, 25, 50, 100, 200, 500, 1000);

        UsesPing = options.UsesPing;
        UsesArp = options.UsesArp;
        ResolvesNames = options.ResolvesNames;
        UsesNetBios = options.UsesNetBios;
        UsesMdns = options.UsesMdns;
        ChecksSilentAddresses = options.ChecksSilentAddresses;
        DnsServer = options.DnsServer;
        PingTimeout = options.PingTimeoutMilliseconds;
        PingAttempts = options.PingAttempts;
        DnsTimeout = options.DnsTimeoutMilliseconds;
        PortTimeout = options.PortTimeoutMilliseconds;
        PortParallelism = options.PortParallelism;
        PortsPerSecond = options.PortsPerSecond;
        Parallelism = options.Parallelism;
        AddressesPerSecond = options.AddressesPerSecond;
        Ports.Load(options, portProfileId);
    }

    private void OnSettingsReplaced()
    {
        _isLoading = true;
        LoadSettings();
        var restored = ScanColumn.Create(_settings.Current.Columns);
        Columns = [.. restored.Select(r => Columns.Single(c => c.Name == r.Name))];
        foreach (var column in restored)
        {
            Columns.Single(c => c.Name == column.Name).IsVisible = column.IsVisible;
        }

        OnPropertyChanged(nameof(Columns));
        _isLoading = false;
        OnChoiceChanged();
    }

    private async void OnChoiceChanged()
    {
        if (_isLoading)
        {
            return;
        }

        Profiles.Check();

        // Half of an address or port is not worth remembering.
        if (DnsError.Length == 0 && Ports.Error.Length == 0)
        {
            await SaveOptionsAsync();
        }
    }

    private Task SaveOptionsAsync()
    {
        var options = CreateOptions();
        var (portProfile, threshold, limit) = (Ports.Profile?.Value?.Id, WarningThreshold, MaxAddresses);
        return _settings.UpdateAsync(s => s with { Options = options, PortProfileId = portProfile, WarningThreshold = threshold, MaxAddresses = limit });
    }

    private void NotifyCanScan()
    {
        StartCommand.NotifyCanExecuteChanged();
        RecheckCommand.NotifyCanExecuteChanged();
        RecheckPortsCommand.NotifyCanExecuteChanged();
    }

    private bool MatchesFilter(ScanItem item) => Filter switch
    {
        ScanFilter.Found => item.WasFound,
        ScanFilter.New => item.IsNew,
        ScanFilter.Reachable => item.Result.Status == HostStatus.Reachable,
        ScanFilter.NoAnswer => item.Result.Status == HostStatus.NoAnswer,
        ScanFilter.OpenPorts => item.OpenPortCount > 0,
        ScanFilter.WithName => item.HostName.Length > 0,
        ScanFilter.WithoutName => item.WasFound && item.HostName.Length == 0,
        _ => true,
    };

    private Task SaveColumnsAsync()
    {
        if (_isLoading)
        {
            return Task.CompletedTask;
        }

        IReadOnlyList<ColumnSetting> columns = [.. Columns.Select(c => new ColumnSetting(c.Name, c.IsVisible))];
        return _settings.UpdateAsync(s => s with { Columns = columns });
    }

    private void UpdateInterfaces()
    {
        var selected = Interface?.Value.Id;
        var source = Source?.Value;

        // Replacing the list makes the combo box clear the selection for a moment, which must not change the range.
        _isUpdating = true;
        Interfaces =
        [
            .. _monitor.Adapters
                .Where(a => a.IsConnected && a.Ipv4Addresses.Count > 0)
                .OrderByDescending(a => a.Ipv4Gateways.Count > 0)
                .ThenBy(a => a.Kind == AdapterKind.Virtual)
                .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new Option<NetworkAdapterInfo>(a, a.Name)),
        ];
        var preferred = _settings.Current.DefaultInterface?.FindIn([.. Interfaces.Select(i => i.Value)])?.Id;
        Interface = Interfaces.FirstOrDefault(i => i.Value.Id == selected) ?? Interfaces.FirstOrDefault(i => i.Value.Id == preferred) ?? Interfaces.FirstOrDefault();
        _isUpdating = false;
        UpdateSources(source);
        OnPropertyChanged(nameof(InterfaceText));
    }

    private void UpdateSources(AddressEntry? preferred = null)
    {
        if (_isUpdating)
        {
            return;
        }

        _isUpdating = true;
        Sources = [.. (Interface?.Value.Ipv4Addresses ?? []).Select(a => new Option<AddressEntry>(new(a.Address, a.PrefixLength), $"{a.Address}/{a.PrefixLength}"))];
        Source = Sources.FirstOrDefault(s => s.Value == preferred) ?? Sources.FirstOrDefault();
        _isUpdating = false;
        ProposeRange();
    }

    /// <summary>Suggests the subnet of the source address, but never replaces what the user has typed.</summary>
    private void ProposeRange()
    {
        if (_isUpdating || Source?.Value is not { } source || !Ipv4.TryParse(source.Address, out var address))
        {
            return;
        }

        var proposal = $"{Ipv4.Format(Ipv4.NetworkAddress(address, source.PrefixLength))}/{source.PrefixLength}";
        if (string.IsNullOrWhiteSpace(RangeText) || RangeText == _proposedRange)
        {
            RangeText = proposal;
        }

        _proposedRange = proposal;
    }

    private void UpdateRanges()
    {
        RangeSummary = string.Empty;
        if (!ScanRanges.TryParse(RangeText, out _ranges, out var invalid))
        {
            RangeError = invalid.Length == 0 ? Loc.Get("Scan_RangeMissing") : Loc.Format("Scan_RangeInvalid", invalid);
            StartCommand.NotifyCanExecuteChanged();
            return;
        }

        var count = ScanRanges.Count(_ranges);
        RangeError = count > MaxAddresses ? Loc.Format("Scan_RangeTooLarge", count, MaxAddresses) : string.Empty;
        RangeSummary = SubnetInfo.TryCalculate(RangeText, string.Empty, out var subnet, out _)
            ? Loc.Format("Scan_SubnetSummary", subnet!.Network, subnet.Broadcast ?? "–", subnet.FirstHost, subnet.LastHost, count)
            : Loc.Format("Scan_RangeSummary", string.Join(", ", _ranges.Take(3)) + (_ranges.Count > 3 ? ", …" : string.Empty), count);
        StartCommand.NotifyCanExecuteChanged();
    }

    private ScanOptions CreateOptions() => new ScanOptions
    {
        UsesPing = UsesPing,
        UsesArp = UsesArp,
        ResolvesNames = ResolvesNames,
        ChecksPorts = Ports.IsEnabled,
        Ports = Ports.Text.Trim(),
        UsesNetBios = UsesNetBios,
        UsesMdns = UsesMdns,
        ChecksSilentAddresses = ChecksSilentAddresses,
        PortTimeoutMilliseconds = PortTimeout,
        PortParallelism = PortParallelism,
        PortsPerSecond = PortsPerSecond,
        DnsServer = DnsServer.Trim(),
        PingTimeoutMilliseconds = PingTimeout,
        PingAttempts = PingAttempts,
        DnsTimeoutMilliseconds = DnsTimeout,
        Parallelism = Parallelism,
        AddressesPerSecond = AddressesPerSecond,
    }.Sanitize();

    private async Task<bool> ConfirmAsync(AddressEntry source, IReadOnlyList<Ipv4Range> ranges)
    {
        var warnings = new List<string>();
        var count = ScanRanges.Count(ranges);
        if (count > WarningThreshold)
        {
            warnings.Add(Loc.Format("Scan_WarnLarge", count));
        }

        if (Ipv4.TryParse(source.Address, out var own)
            && ranges.Any(r => !Ipv4.Contains(own, source.PrefixLength, r.First) || !Ipv4.Contains(own, source.PrefixLength, r.Last)))
        {
            warnings.Add(Loc.Format("Scan_WarnOutside", source));
        }

        if (Ports.IsEnabled && count * Ports.Count > ConnectionWarning)
        {
            warnings.Add(Loc.Format("Scan_WarnConnections", count * Ports.Count));
        }

        return warnings.Count == 0
            || await _ui.ConfirmAsync(Loc.Get("Scan_WarnTitle"), string.Join(Environment.NewLine + Environment.NewLine, warnings), Loc.Get("Scan_Start"));
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        // The dialog does not stop the network from changing, so everything is fixed before.
        var (adapter, source, ranges) = (Interface!.Value, Source!.Value, _ranges);
        var configuration = GetConfiguration();
        var profile = Profiles.Selected?.Value;
        if (!await ConfirmAsync(source, ranges))
        {
            return;
        }

        var started = _time.GetUtcNow();
        Clear();
        Status = Loc.Get("Scan_ReadingHistory");
        _known = await _storage.History.GetKnownDevicesAsync(started);
        _isFromHistory = false;
        _shown = (started, configuration.Ranges, source);
        Devices.Ranges = configuration.Ranges;
        if (profile is not null)
        {
            await _storage.ScanProfiles.MarkUsedAsync(profile.Id);
        }

        var (end, duration, results) = await ScanAsync(adapter, source, ranges, configuration.Options);
        await SaveAsync(ScanRecord.Create(started, duration, configuration, source.PrefixLength, profile?.Name, end, results));
    }

    private async Task SaveAsync(ScanRecord record)
    {
        try
        {
            await _storage.History.SaveAsync(record);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The results are still on display and can be exported.
            Status = $"{Status} · {Loc.Format("Scan_NotSaved", exception.Message)}";
        }
    }

    /// <param name="selection">Selected rows of the table.</param>
    [RelayCommand(CanExecute = nameof(CanRecheck))]
    private Task RecheckAsync(IList? selection) => RecheckAsync(selection!, CreateOptions());

    /// <summary>Checks ports this one time, even if they are not part of the chosen methods.</summary>
    [RelayCommand(CanExecute = nameof(CanRecheckPorts))]
    private Task RecheckPortsAsync(IList? selection) => RecheckAsync(selection!, CreateOptions() with { ChecksPorts = true, ChecksSilentAddresses = true });

    private async Task RecheckAsync(IList selection, ScanOptions options)
    {
        var (adapter, source) = (Interface!.Value, Source!.Value);
        var ranges = ScanRanges.Merge(selection.Cast<ScanItem>().Select(i => new Ipv4Range(i.SortKey, i.SortKey)));

        // An earlier scan may belong to a network that is not connected now.
        if (!_isFromHistory || await ConfirmAsync(source, ranges))
        {
            await ScanAsync(adapter, source, ranges, options);
        }
    }

    private bool CanRecheckPorts(IList? selection) => CanRecheck(selection) && Ports.Error.Length == 0;

    private bool CanRecheck(IList? selection) => CanScan && selection is { Count: > 0 };

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void Stop() => _stop?.Cancel();

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        Items.Clear();
        VendorFilter = _allVendors;
        while (Vendors.Count > 1)
        {
            Vendors.RemoveAt(1);
        }

        Status = string.Empty;
        Percent = 0;
        NotifyResults();
    }

    private void NotifyResults()
    {
        ClearCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    /// <param name="selection">Selected rows of the table.</param>
    [RelayCommand(CanExecute = nameof(CanClear))]
    private async Task ExportAsync(IList? selection)
    {
        var export = new ScanExportViewModel(_settings.Current.ExportFormat, Items, Matches, [.. (selection ?? Array.Empty<ScanItem>()).Cast<ScanItem>()]);
        if (!_ui.ShowScanExport(export))
        {
            return;
        }

        var started = _shown?.StartedAt;
        var name = $"IPSwitcher-Scan-{started?.LocalDateTime.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}";
        if (_ui.ChooseExportFile(name, export.Format) is not { } path)
        {
            return;
        }

        IReadOnlyList<ScanColumn> columns = [.. Columns.Where(c => c.IsVisible)];
        var ranges = _shown?.Ranges ?? string.Empty;
        try
        {
            var text = await Task.Run(() => export.CreateText(_time.GetUtcNow(), started, ranges, columns, GetPrefixLength));
            await _storage.Files.WriteAsync(path, text, withByteOrderMark: export.Format == ScanExportFormat.Csv);
            _ui.NotifySuccess(Loc.Format("ScanExport_Done", path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await _ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Format("ScanExport_Failed", exception.Message));
        }
    }

    private int? GetPrefixLength(ScanItem item) =>
        _shown is { } scan && Ipv4.TryParse(scan.Source.Address, out var own) && Ipv4.Contains(own, scan.Source.PrefixLength, item.SortKey) ? scan.Source.PrefixLength : null;

    private async Task<(ScanEnd End, TimeSpan Duration, IReadOnlyCollection<ScanResult> Results)> ScanAsync(NetworkAdapterInfo adapter, AddressEntry source, IReadOnlyList<Ipv4Range> ranges, ScanOptions options)
    {
        var total = ScanRanges.Count(ranges);
        var started = _time.GetTimestamp();
        var pending = new ConcurrentQueue<ScanResult>();
        var latest = new Dictionary<string, ScanResult>();
        using var stop = new CancellationTokenSource();
        _stop = stop;
        Devices.Origin = (adapter, source);
        IsScanning = true;
        try
        {
            await SaveOptionsAsync();
            var scan = Task.Run(() => _scanner.RunAsync(new ScanRequest(adapter.Id, source, ranges, options), pending.Enqueue, stop.Token));
            while (!scan.IsCompleted)
            {
                await Task.WhenAny(scan, Task.Delay(_refreshInterval));
                Show(pending, latest);
                ShowProgress(Loc.Get("Scan_Running"), latest, total, started, isRunning: true);
            }

            var end = await scan;
            Show(pending, latest);
            ShowProgress(Loc.Of(end), latest, total, started, isRunning: false);
            return (end, _time.GetElapsedTime(started), latest.Values);
        }
        finally
        {
            _stop = null;
            IsScanning = false;
        }
    }

    private void Show(ConcurrentQueue<ScanResult> pending, Dictionary<string, ScanResult> latest)
    {
        while (pending.TryDequeue(out var result))
        {
            latest[result.Address] = result;
            Set(result);
        }
    }

    private void Set(ScanResult result)
    {
        var item = CreateItem(result);
        var isOnlySelection = Devices.Selected is { } selected && selected.Address == item.Address;
        Items.Set(item);
        AddVendor(item.Vendor);
        if (isOnlySelection && Devices.Selected is null)
        {
            // Replacing a row removes it from the selection, which would disable an open menu.
            Devices.Selected = item;
        }
    }

    private ScanItem CreateItem(ScanResult result) => new(
        result, Vendor.Find(result.MacAddress), Items.Find(result.Address), _storage.Notes.Find(result), _known.GetValueOrDefault(DeviceKey.Get(result)));

    private void Refresh(IEnumerable<ScanResult> results)
    {
        var changed = results.ToList();
        if (changed.Count <= MaxSingleUpdates)
        {
            changed.ForEach(Set);
            return;
        }

        List<ScanItem> items = [.. changed.Select(CreateItem)];
        var selected = Devices.Selected?.Address;
        Items.SetAll(items);
        foreach (var vendor in items.Select(i => i.Vendor).Distinct())
        {
            AddVendor(vendor);
        }

        Devices.Selected = selected is null ? null : Items.Find(selected);
    }

    private void AddVendor(string vendor)
    {
        if (vendor.Length == 0 || Vendors.Any(v => v.Value == vendor))
        {
            return;
        }

        var index = 1;
        while (index < Vendors.Count && string.Compare(Vendors[index].Text, vendor, StringComparison.CurrentCultureIgnoreCase) < 0)
        {
            index++;
        }

        Vendors.Insert(index, new(vendor, vendor));
    }

    private void ShowProgress(string state, Dictionary<string, ScanResult> latest, long total, long started, bool isRunning)
    {
        var elapsed = _time.GetElapsedTime(started);
        var done = latest.Values.Count(r => r.IsComplete);
        Percent = 100.0 * done / total;
        var text = Loc.Format(
            "Scan_Progress",
            state,
            done,
            total,
            latest.Values.Count(r => r.Status == HostStatus.Reachable),
            latest.Values.Count(r => r.Status == HostStatus.Failed),
            Describe.Duration(elapsed),
            Percent);
        Status = isRunning && done > 0 ? $"{text} · {Loc.Format("Scan_Remaining", Describe.Duration(elapsed * ((double)(total - done) / done)))}" : text;
    }

    private void ShowNotes() => Refresh(Items.Where(i => i.Note != _storage.Notes.Find(i.Result)).Select(i => i.Result));

    /// <summary>The vendor data can be loaded after a scan.</summary>
    private void ShowVendors() => Refresh(Items.Where(i => i.Result.MacAddress is not null).Select(i => i.Result));
}
