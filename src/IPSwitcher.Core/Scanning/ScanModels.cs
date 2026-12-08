using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Scanning;

public enum HostStatus
{
    Reachable,

    /// <summary>Says nothing about whether the address is free.</summary>
    NoAnswer,

    /// <summary>None of the chosen methods can be used for the address.</summary>
    NotChecked,

    /// <summary>Windows could not send the packets.</summary>
    Failed,
}

public enum DetectionMethod
{
    Ping,
    Arp,

    /// <summary>At least one open port. A refused connection is no proof, because firewalls refuse them as well.</summary>
    Tcp,
    NetBios,
    Mdns,
}

public enum ScanEnd
{
    Completed,
    Cancelled,

    /// <summary>The interface lost its connection or the source address.</summary>
    InterfaceChanged,
}

public sealed record ScanOptions
{
    public const int MaxParallelism = 128;
    public const int MaxPortParallelism = 64;

    public bool UsesPing { get; init; } = true;

    public bool UsesArp { get; init; } = true;

    public bool ResolvesNames { get; init; } = true;

    /// <summary>Empty means a server of the interface.</summary>
    public string DnsServer { get; init; } = string.Empty;

    public int PingTimeoutMilliseconds { get; init; } = 1000;

    public int PingAttempts { get; init; } = 2;

    public int DnsTimeoutMilliseconds { get; init; } = 2000;

    public bool ChecksPorts { get; init; }

    /// <summary>In the notation of <see cref="PortList"/>.</summary>
    public string Ports { get; init; } = string.Empty;

    public bool UsesNetBios { get; init; }

    /// <summary>Multicast DNS reaches all devices of the local network, not only those in the chosen ranges.</summary>
    public bool UsesMdns { get; init; }

    /// <summary>Check ports and NetBIOS even if neither ping nor ARP found a device. Takes much longer.</summary>
    public bool ChecksSilentAddresses { get; init; }

    public int PortTimeoutMilliseconds { get; init; } = 1000;

    /// <summary>How many ports of one device are checked at the same time.</summary>
    public int PortParallelism { get; init; } = 8;

    /// <summary>How many connections are started per second at most, for all devices together.</summary>
    public int PortsPerSecond { get; init; } = 500;

    /// <summary>How many addresses are checked at the same time.</summary>
    public int Parallelism { get; init; } = 64;

    /// <summary>How many addresses are started per second at most.</summary>
    public int AddressesPerSecond { get; init; } = 200;

    /// <summary>The values can come from a file that was edited by hand.</summary>
    public ScanOptions Sanitize() => this with
    {
        PingTimeoutMilliseconds = Math.Clamp(PingTimeoutMilliseconds, 100, 10_000),
        PingAttempts = Math.Clamp(PingAttempts, 1, 5),
        DnsTimeoutMilliseconds = Math.Clamp(DnsTimeoutMilliseconds, 100, 10_000),
        PortTimeoutMilliseconds = Math.Clamp(PortTimeoutMilliseconds, 100, 10_000),
        PortParallelism = Math.Clamp(PortParallelism, 1, MaxPortParallelism),
        PortsPerSecond = Math.Clamp(PortsPerSecond, 1, 5000),
        Parallelism = Math.Clamp(Parallelism, 1, MaxParallelism),
        AddressesPerSecond = Math.Clamp(AddressesPerSecond, 1, 1000),
    };
}

/// <param name="Source">Address of the interface to send from, with the prefix length of its subnet.</param>
public sealed record ScanRequest(Guid InterfaceGuid, AddressEntry Source, IReadOnlyList<Ipv4Range> Ranges, ScanOptions Options);

/// <summary>
/// The checked ports of one device. Apart from the open ones they are kept as text in the notation of
/// <see cref="PortList"/>, because there can be tens of thousands for every device.
/// </summary>
public sealed record PortResults
{
    public IReadOnlyList<int> Open { get; init; } = [];

    /// <summary>The device, or a firewall in its name, refused the connection.</summary>
    public string Closed { get; init; } = string.Empty;

    /// <summary>Says nothing about whether the port is closed.</summary>
    public string NoAnswer { get; init; } = string.Empty;

    public string NotChecked { get; init; } = string.Empty;
}

/// <summary>What is known about one address.</summary>
public sealed record ScanResult
{
    public required string Address { get; init; }

    public required HostStatus Status { get; init; }

    public required DateTimeOffset CheckedAt { get; init; }

    public required string InterfaceName { get; init; }

    /// <summary>Methods that were tried for this address, with or without success.</summary>
    public IReadOnlyList<DetectionMethod> UsedMethods { get; init; } = [];

    public IReadOnlyList<DetectionMethod> DetectedBy { get; init; } = [];

    public long? Milliseconds { get; init; }

    public string? MacAddress { get; init; }

    /// <summary>Complete name from the DNS.</summary>
    public string? FullName { get; init; }

    public NetBiosInfo? NetBios { get; init; }

    /// <summary>Name the device announces itself, for example "printer.local".</summary>
    public string? MdnsName { get; init; }

    public IReadOnlyList<AnnouncedService> Services { get; init; } = [];

    /// <summary>Null if no ports were to be checked.</summary>
    public PortResults? Ports { get; init; }

    /// <summary>False while ports and names are still being checked, or if that was cancelled.</summary>
    public bool IsComplete { get; init; } = true;

    public string? HostName => FullName?.Split('.')[0] ?? NetBios?.ComputerName ?? MdnsName?.Split('.')[0];
}

/// <param name="Name">Text instead of an enumeration, so that columns of a newer version do no harm.</param>
public sealed record ColumnSetting(string Name, bool IsVisible);

/// <summary>Stored in scanner\settings.json.</summary>
public sealed record ScannerSettings
{
    /// <summary>More results could not be kept in memory reasonably.</summary>
    public const int AbsoluteMaxAddresses = 262_144;

    public ScanOptions Options { get; init; } = new();

    /// <summary>Ask before scanning more addresses than this.</summary>
    public int WarningThreshold { get; init; } = 1024;

    public int MaxAddresses { get; init; } = 65_536;

    /// <summary>The port profile chosen last; null if the ports were typed in.</summary>
    public Guid? PortProfileId { get; init; }

    /// <summary>Columns of the table in their order; empty means the default.</summary>
    public IReadOnlyList<ColumnSetting> Columns { get; init; } = [];

    /// <summary>Chosen when the scanner is opened; null means the interface with a gateway.</summary>
    public InterfaceIdentity? DefaultInterface { get; init; }

    public bool SavesScans { get; init; } = true;

    /// <summary>Also keep scans that were cancelled or ended because the interface changed.</summary>
    public bool SavesCancelledScans { get; init; }

    public int MaxScans { get; init; } = 100;

    /// <summary>Zero keeps scans of any age.</summary>
    public int MaxScanAgeDays { get; init; } = 365;

    public ScanExportFormat ExportFormat { get; init; }

    /// <summary>Off by default: without consent the app does not connect to anything.</summary>
    public bool UpdatesVendorsAutomatically { get; init; }

    public DateTimeOffset LastVendorCheck { get; init; }

    public ScannerSettings Sanitize() => this with
    {
        Options = Options.Sanitize(),
        WarningThreshold = Math.Clamp(WarningThreshold, 1, AbsoluteMaxAddresses),
        MaxScans = Math.Clamp(MaxScans, 1, 1000),
        MaxScanAgeDays = Math.Clamp(MaxScanAgeDays, 0, 3650),
        MaxAddresses = Math.Clamp(MaxAddresses, 1, AbsoluteMaxAddresses),
    };
}
