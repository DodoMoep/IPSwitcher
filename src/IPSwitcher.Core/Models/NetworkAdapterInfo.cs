namespace IPSwitcher.Core.Models;

public enum AdapterKind
{
    Other,
    Ethernet,
    Wireless,
    Cellular,
    Bluetooth,
    Virtual,
}

public enum AdapterStatus
{
    Connected,
    Disconnected,
    Disabled,

    /// <summary>Known to Windows, but the hardware is missing.</summary>
    NotPresent,
}

public enum AddressState
{
    Unknown,
    Tentative,
    Duplicate,
    Active,
}

/// <summary>An IPv4 address in effect right now, including DHCP leases.</summary>
public sealed record ActiveIpv4Address(string Address, int PrefixLength, AddressOrigin Origin, AddressState State);

/// <summary>Live view of an adapter: what is in effect plus the underlying <see cref="Configuration"/>.</summary>
public sealed record NetworkAdapterInfo
{
    public required InterfaceIdentity Identity { get; init; }

    /// <summary>Only valid until the adapter list changes; never persist it.</summary>
    public required uint InterfaceIndex { get; init; }

    public required AdapterKind Kind { get; init; }

    public required AdapterStatus Status { get; init; }

    public string? MacAddress { get; init; }

    public ulong? SpeedBitsPerSecond { get; init; }

    public IReadOnlyList<ActiveIpv4Address> Ipv4Addresses { get; init; } = [];

    public IReadOnlyList<string> Ipv4Gateways { get; init; } = [];

    public IReadOnlyList<string> DnsServers { get; init; } = [];

    /// <summary>Null if no IPv4 stack is active, for example because the adapter is disabled.</summary>
    public InterfaceSnapshot? Configuration { get; init; }

    public Guid Id => Identity.InterfaceGuid;

    public string Name => Identity.Name;

    public bool IsConnected => Status == AdapterStatus.Connected;
}
