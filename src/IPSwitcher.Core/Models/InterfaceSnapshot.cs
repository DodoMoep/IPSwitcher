namespace IPSwitcher.Core.Models;

public sealed record Ipv4AddressEntry(string Address, int PrefixLength)
{
    /// <summary>Windows never picks such an address as the source of outgoing connections.</summary>
    public bool SkipAsSource { get; init; }

    public override string ToString() => $"{Address}/{PrefixLength}";
}

/// <param name="Metric">Null means the Windows default when adding, and any metric when comparing.</param>
public sealed record GatewayEntry(string NextHop, int? Metric = null);

public sealed record StaticRoute(string DestinationPrefix, string NextHop, int Metric);

public enum AddressOrigin
{
    Other,
    Manual,
    Dhcp,
    LinkLocal,
    RouterAdvertisement,
}

public sealed record Ipv6AddressEntry(string Address, int PrefixLength, AddressOrigin Origin);

public sealed record Ipv4State
{
    public required bool DhcpEnabled { get; init; }

    /// <summary>Configured addresses. A DHCP lease is not part of the configuration.</summary>
    public IReadOnlyList<Ipv4AddressEntry> StaticAddresses { get; init; } = [];

    /// <summary>Configured default gateways, not those provided by DHCP.</summary>
    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    public int InterfaceMetric { get; init; }

    public bool AutomaticMetric { get; init; } = true;
}

public sealed record Ipv6State
{
    public required bool DhcpEnabled { get; init; }

    public IReadOnlyList<Ipv6AddressEntry> Addresses { get; init; } = [];

    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    public int InterfaceMetric { get; init; }

    public bool AutomaticMetric { get; init; } = true;
}

public sealed record DnsState
{
    /// <summary>Statically configured servers; empty means they are obtained automatically.</summary>
    public IReadOnlyList<string> StaticIpv4Servers { get; init; } = [];

    /// <inheritdoc cref="StaticIpv4Servers"/>
    public IReadOnlyList<string> StaticIpv6Servers { get; init; } = [];

    public string Suffix { get; init; } = string.Empty;

    public bool RegisterAddresses { get; init; } = true;
}

/// <summary>The restorable configuration of one interface at one point in time.</summary>
public sealed record InterfaceSnapshot
{
    public required InterfaceIdentity Interface { get; init; }

    public required DateTimeOffset CapturedAt { get; init; }

    public required Ipv4State Ipv4 { get; init; }

    /// <summary>Null if IPv6 is not bound to the interface.</summary>
    public Ipv6State? Ipv6 { get; init; }

    public required DnsState Dns { get; init; }

    /// <summary>Persistent IPv4 routes of this interface except default routes.</summary>
    public IReadOnlyList<StaticRoute> StaticRoutes { get; init; } = [];
}
