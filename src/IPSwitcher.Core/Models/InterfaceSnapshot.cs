namespace IPSwitcher.Core.Models;

/// <summary>An IPv4 or IPv6 address in canonical form, without a scope ID.</summary>
public sealed record AddressEntry(string Address, int PrefixLength)
{
    public bool IsIpv6 => Address.Contains(':');

    /// <summary>Windows never picks such an address as the source of outgoing connections.</summary>
    public bool SkipAsSource { get; init; }

    public override string ToString() => $"{Address}/{PrefixLength}";
}

/// <param name="Metric">Null means the Windows default when adding, and any metric when comparing.</param>
public sealed record GatewayEntry(string NextHop, int? Metric = null)
{
    public bool IsIpv6 => NextHop.Contains(':');
}

/// <summary>An IPv4 or IPv6 route in canonical form, for example "10.20.0.0/16" via "192.168.1.254".</summary>
public sealed record StaticRoute(string DestinationPrefix, string NextHop, int Metric)
{
    /// <summary>What Windows uses if no metric is given.</summary>
    public const int DefaultMetric = 256;

    /// <summary>False if the route disappears when Windows restarts.</summary>
    public bool Persistent { get; init; } = true;

    public bool IsIpv6 => DestinationPrefix.Contains(':');

    /// <summary>Windows allows only one route per destination and next hop on an interface, whatever its metric.</summary>
    public bool HasSamePath(StaticRoute other) => DestinationPrefix == other.DestinationPrefix && NextHop == other.NextHop;
}

public enum AddressOrigin
{
    Other,
    Manual,
    Dhcp,
    LinkLocal,
    RouterAdvertisement,
}

public sealed record Ipv6AddressEntry(string Address, int PrefixLength, AddressOrigin Origin)
{
    /// <summary>Tells whether another device on the network uses the address; not part of the configuration.</summary>
    public AddressState State { get; init; }
}

public sealed record Ipv4State
{
    public required bool DhcpEnabled { get; init; }

    /// <summary>Configured addresses. A DHCP lease is not part of the configuration.</summary>
    public IReadOnlyList<AddressEntry> StaticAddresses { get; init; } = [];

    /// <summary>Configured default gateways, not those provided by DHCP.</summary>
    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    public int InterfaceMetric { get; init; }

    public bool AutomaticMetric { get; init; } = true;
}

public sealed record Ipv6State
{
    public required bool DhcpEnabled { get; init; }

    /// <summary>All addresses in effect, including automatically configured ones.</summary>
    public IReadOnlyList<Ipv6AddressEntry> Addresses { get; init; } = [];

    /// <summary>All default gateways in effect, including those from router advertisements.</summary>
    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    /// <summary>Manually configured gateways. Null in backups from phase 1, which did not record them.</summary>
    public IReadOnlyList<GatewayEntry>? StaticGateways { get; init; }

    /// <summary>The scope ID of a link-local address is an interface index and therefore not part of the configuration.</summary>
    public IReadOnlyList<AddressEntry> StaticAddresses =>
        [.. Addresses.Where(a => a.Origin == AddressOrigin.Manual).Select(a => new AddressEntry(a.Address.Split('%')[0], a.PrefixLength))];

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

    /// <summary>Persistent routes of this interface except default routes.</summary>
    public IReadOnlyList<StaticRoute> StaticRoutes { get; init; } = [];

    /// <summary>
    /// Other routes that do not stem from the interface's own addresses. They may come from a user, but also from DHCP,
    /// router advertisements or a VPN. Needed to recognize routes, never restored as a whole.
    /// </summary>
    public IReadOnlyList<StaticRoute> TemporaryRoutes { get; init; } = [];

    /// <summary>Whether the interface has a route with this destination and next hop.</summary>
    public bool HasRoute(StaticRoute route) => StaticRoutes.Any(route.HasSamePath) || TemporaryRoutes.Any(route.HasSamePath);
}
