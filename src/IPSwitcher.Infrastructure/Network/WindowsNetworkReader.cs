using System.ComponentModel;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Management.Infrastructure;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>Reads adapters and their configuration through CIM.</summary>
public sealed class WindowsNetworkReader(ILogger<WindowsNetworkReader> logger, TimeProvider timeProvider) : INetworkReader
{
    private const string Ipv4DefaultRoute = "0.0.0.0/0";
    private const string Ipv6DefaultRoute = "::/0";

    /// <summary>Everything that Windows did not derive from the interface's own addresses.</summary>
    private const int ProtocolNetworkManagement = 3;

    public Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken = default) =>
        Task.Run(Read, cancellationToken);

    public async Task<NetworkAdapterInfo?> GetAdapterAsync(Guid interfaceGuid, CancellationToken cancellationToken = default)
    {
        var adapters = await GetAdaptersAsync(cancellationToken).ConfigureAwait(false);
        return adapters.FirstOrDefault(a => a.Id == interfaceGuid);
    }

    private IReadOnlyList<NetworkAdapterInfo> Read()
    {
        using var session = CimSession.Create(null);
        var data = new SystemData(
            ByInterface(session.Enumerate(CimAccess.InterfaceClass)),
            ByInterface(session.Enumerate(CimAccess.AddressClass)),
            ByInterface(session.Enumerate(CimAccess.AddressClass, persistent: true)),
            ByInterface(session.Enumerate(CimAccess.RouteClass)),
            ByInterface(session.Enumerate(CimAccess.RouteClass, persistent: true)),
            ByInterface(session.Enumerate(CimAccess.DnsServerClass)));

        var adapters = new List<NetworkAdapterInfo>();
        foreach (var adapter in session.Enumerate(CimAccess.AdapterClass))
        {
            if (!adapter.GetBoolean("Hidden") && Guid.TryParse(adapter.GetString("InterfaceGuid"), out var guid))
            {
                adapters.Add(ReadAdapter(adapter, guid, data));
            }
        }

        return adapters;
    }

    private NetworkAdapterInfo ReadAdapter(CimInstance adapter, Guid guid, SystemData data)
    {
        var index = adapter.GetInterfaceIndex();
        var identity = new InterfaceIdentity(
            guid,
            FormatMac(adapter.GetString("PermanentAddress")),
            adapter.GetString("Name") ?? string.Empty,
            adapter.GetString("InterfaceDescription") ?? string.Empty);
        var status = GetStatus(adapter);
        var currentMac = (adapter.CimInstanceProperties["NetworkAddresses"]?.Value as string[])?.FirstOrDefault();

        return new NetworkAdapterInfo
        {
            Identity = identity,
            InterfaceIndex = index,
            Kind = GetKind(adapter),
            Status = status,
            MacAddress = FormatMac(currentMac) ?? identity.PermanentMacAddress,
            SpeedBitsPerSecond = status == AdapterStatus.Connected && adapter.GetNumber("Speed") is > 0 and var speed ? (ulong)speed : null,
            Ipv4Addresses = [.. OfFamily(data.Addresses[index], CimAccess.FamilyIpv4).Select(ToActiveAddress)],
            Ipv4Gateways = [.. Gateways(data.Routes[index], Ipv4DefaultRoute).Select(g => g.NextHop).Distinct()],
            DnsServers = [.. data.DnsServers[index]
                .OrderBy(i => i.GetNumber("AddressFamily"))
                .SelectMany(i => i.CimInstanceProperties["ServerAddresses"]?.Value as string[] ?? [])
                .Distinct()],
            Configuration = status is AdapterStatus.Connected or AdapterStatus.Disconnected
                ? ReadConfiguration(identity, index, data)
                : null,
        };
    }

    private InterfaceSnapshot? ReadConfiguration(InterfaceIdentity identity, uint index, SystemData data)
    {
        var ipv4 = OfFamily(data.Interfaces[index], CimAccess.FamilyIpv4).FirstOrDefault();
        if (ipv4 is null)
        {
            return null;
        }

        DnsState dns;
        try
        {
            dns = InterfaceDns.Read(identity.InterfaceGuid);
        }
        catch (Win32Exception exception)
        {
            // Without the DNS part a backup would be incomplete, so the interface counts as not configurable.
            logger.LogWarning(exception, "DNS settings of {Interface} could not be read", identity.Name);
            return null;
        }

        var ipv6 = OfFamily(data.Interfaces[index], CimAccess.FamilyIpv6).FirstOrDefault();
        var staticRoutes = data.PersistentRoutes[index].Where(IsStaticRoute).Select(r => ToRoute(r, persistent: true)).Distinct().ToList();
        return new InterfaceSnapshot
        {
            Interface = identity,
            CapturedAt = timeProvider.GetUtcNow(),
            Ipv4 = ReadIpv4(ipv4, index, data),
            Ipv6 = ipv6 is null ? null : ReadIpv6(ipv6, index, data),
            Dns = dns,
            StaticRoutes = staticRoutes,
            TemporaryRoutes = [.. data.Routes[index]
                .Where(r => IsStaticRoute(r) && r.GetNumber("Protocol") == ProtocolNetworkManagement)
                .Select(r => ToRoute(r, persistent: false))
                .Where(r => !staticRoutes.Any(r.HasSamePath))
                .Distinct()],
        };
    }

    private static bool IsStaticRoute(CimInstance route) =>
        route.GetString("DestinationPrefix") is not (null or Ipv4DefaultRoute or Ipv6DefaultRoute);

    private static StaticRoute ToRoute(CimInstance route, bool persistent) =>
        new(route.GetString("DestinationPrefix")!, route.GetString("NextHop") ?? string.Empty, (int)(route.GetNumber("RouteMetric") ?? 0))
        {
            Persistent = persistent,
        };

    private static Ipv4State ReadIpv4(CimInstance ipv4, uint index, SystemData data)
    {
        var dhcp = ipv4.GetNumber("Dhcp") == 1;

        // With DHCP on, everything that is not manual belongs to the lease. With DHCP off, a remaining lease
        // address or gateway is a leftover that has to show up here so that it gets removed.
        var active = OfFamily(data.Addresses[index], CimAccess.FamilyIpv4)
            .Where(a => dhcp ? GetOrigin(a) == AddressOrigin.Manual : GetOrigin(a) != AddressOrigin.LinkLocal);
        var persistent = OfFamily(data.PersistentAddresses[index], CimAccess.FamilyIpv4);
        var gateways = Gateways(data.PersistentRoutes[index], Ipv4DefaultRoute);
        if (!dhcp)
        {
            gateways = gateways.Concat(Gateways(data.Routes[index], Ipv4DefaultRoute));
        }

        return new Ipv4State
        {
            DhcpEnabled = dhcp,
            StaticAddresses = [.. active.Concat(persistent)
                .Where(a => Ipv4.TryParse(a.GetString("IPAddress"), out _))
                .Select(a => new AddressEntry(a.GetString("IPAddress")!, (int)(a.GetNumber("PrefixLength") ?? 32))
                {
                    SkipAsSource = a.GetBoolean("SkipAsSource"),
                })
                .DistinctBy(a => a.Address)],
            Gateways = [.. gateways.DistinctBy(g => g.NextHop)],
            InterfaceMetric = (int)(ipv4.GetNumber("InterfaceMetric") ?? 0),
            AutomaticMetric = ipv4.GetNumber("AutomaticMetric") != 0,
        };
    }

    private static Ipv6State ReadIpv6(CimInstance ipv6, uint index, SystemData data) => new()
    {
        DhcpEnabled = ipv6.GetNumber("Dhcp") == 1,
        Addresses = [.. OfFamily(data.Addresses[index], CimAccess.FamilyIpv6)
            .Select(a => new Ipv6AddressEntry(a.GetString("IPAddress") ?? string.Empty, (int)(a.GetNumber("PrefixLength") ?? 128), GetOrigin(a)) { State = GetState(a) })
            .Concat(OfFamily(data.PersistentAddresses[index], CimAccess.FamilyIpv6)
                .Select(a => new Ipv6AddressEntry(a.GetString("IPAddress") ?? string.Empty, (int)(a.GetNumber("PrefixLength") ?? 128), AddressOrigin.Manual)))
            .DistinctBy(a => a.Address.Split('%')[0])],
        StaticGateways = [.. Gateways(data.PersistentRoutes[index], Ipv6DefaultRoute).DistinctBy(g => g.NextHop)],
        Gateways = [.. Gateways(data.Routes[index].Concat(data.PersistentRoutes[index]), Ipv6DefaultRoute).DistinctBy(g => g.NextHop)],
        InterfaceMetric = (int)(ipv6.GetNumber("InterfaceMetric") ?? 0),
        AutomaticMetric = ipv6.GetNumber("AutomaticMetric") != 0,
    };

    private static ILookup<uint, CimInstance> ByInterface(List<CimInstance> instances) =>
        instances.ToLookup(i => i.GetInterfaceIndex());

    private static IEnumerable<CimInstance> OfFamily(IEnumerable<CimInstance> instances, ushort family) =>
        instances.Where(i => i.GetNumber("AddressFamily") == family);

    private static IEnumerable<GatewayEntry> Gateways(IEnumerable<CimInstance> routes, string defaultRoute) => routes
        .Where(r => r.GetString("DestinationPrefix") == defaultRoute)
        .Select(r => new GatewayEntry(r.GetString("NextHop") ?? string.Empty, (int?)r.GetNumber("RouteMetric")));

    private static ActiveIpv4Address ToActiveAddress(CimInstance address) => new(
        address.GetString("IPAddress") ?? string.Empty,
        (int)(address.GetNumber("PrefixLength") ?? 32),
        GetOrigin(address),
        GetState(address));

    private static AddressState GetState(CimInstance address) => address.GetNumber("AddressState") switch
    {
        1 => AddressState.Tentative,
        2 => AddressState.Duplicate,
        3 or 4 => AddressState.Active,
        _ => AddressState.Unknown,
    };

    private static AddressOrigin GetOrigin(CimInstance address) => address.GetNumber("PrefixOrigin") switch
    {
        1 => AddressOrigin.Manual,
        2 => AddressOrigin.LinkLocal,
        3 => AddressOrigin.Dhcp,
        4 => AddressOrigin.RouterAdvertisement,
        _ => AddressOrigin.Other,
    };

    /// <summary>Same derivation as the Status column of Get-NetAdapter.</summary>
    private static AdapterStatus GetStatus(CimInstance adapter) => adapter.GetNumber("InterfaceOperationalStatus") switch
    {
        1 => AdapterStatus.Connected,
        6 => AdapterStatus.NotPresent,
        _ when adapter.GetNumber("InterfaceAdminStatus") == 2 => AdapterStatus.Disabled,
        _ => AdapterStatus.Disconnected,
    };

    private static AdapterKind GetKind(CimInstance adapter) => adapter.GetNumber("NdisPhysicalMedium") switch
    {
        10 => AdapterKind.Bluetooth,
        _ when adapter.GetBoolean("Virtual") => AdapterKind.Virtual,
        1 or 9 => AdapterKind.Wireless,
        8 => AdapterKind.Cellular,
        14 => AdapterKind.Ethernet,
        _ when adapter.GetNumber("InterfaceType") == 6 => AdapterKind.Ethernet,
        _ => AdapterKind.Other,
    };

    private static string? FormatMac(string? address)
    {
        var digits = address?.Replace("-", string.Empty, StringComparison.Ordinal);
        return digits is not { Length: 12 } || digits.All(c => c == '0')
            ? null
            : string.Join('-', digits.ToUpperInvariant().Chunk(2).Select(c => new string(c)));
    }

    private sealed record SystemData(
        ILookup<uint, CimInstance> Interfaces,
        ILookup<uint, CimInstance> Addresses,
        ILookup<uint, CimInstance> PersistentAddresses,
        ILookup<uint, CimInstance> Routes,
        ILookup<uint, CimInstance> PersistentRoutes,
        ILookup<uint, CimInstance> DnsServers);
}
