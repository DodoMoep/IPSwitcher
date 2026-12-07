using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Infrastructure.Network;
using Microsoft.Management.Infrastructure;

namespace IPSwitcher.Infrastructure.Diagnostics;

public sealed class NetworkTables : INetworkTables
{
    private const string NeighborClass = "MSFT_NetNeighbor";

    public Task<IReadOnlyList<RouteRow>> GetRoutesAsync() => Task.Run<IReadOnlyList<RouteRow>>(() =>
    {
        using var session = CimSession.Create(null);
        var metrics = session.Enumerate(CimAccess.InterfaceClass)
            .ToLookup(i => (i.GetInterfaceIndex(), i.GetNumber("AddressFamily")), i => i.GetNumber("InterfaceMetric") ?? 0);
        var persistent = session.Enumerate(CimAccess.RouteClass, persistent: true).Select(GetKey).ToHashSet();
        return [.. session.Enumerate(CimAccess.RouteClass).Select(r => new RouteRow(
            r.GetString("DestinationPrefix") ?? string.Empty,
            r.GetString("NextHop") ?? string.Empty,
            r.GetString("InterfaceAlias") ?? string.Empty,
            (r.GetNumber("RouteMetric") ?? 0) + metrics[(r.GetInterfaceIndex(), r.GetNumber("AddressFamily"))].FirstOrDefault(),
            r.GetNumber("AddressFamily") == CimAccess.FamilyIpv6,
            persistent.Contains(GetKey(r))))];
    });

    public Task<IReadOnlyList<NeighborRow>> GetNeighborsAsync() => Task.Run<IReadOnlyList<NeighborRow>>(() =>
    {
        using var session = CimSession.Create(null);
        return [.. session.Enumerate(NeighborClass).Select(n => new NeighborRow(
            n.GetString("IPAddress") ?? string.Empty,
            n.GetString("LinkLayerAddress") ?? string.Empty,
            n.GetString("InterfaceAlias") ?? string.Empty,
            n.GetNumber("State") switch
            {
                0 => NeighborState.Unreachable,
                1 => NeighborState.Incomplete,
                2 => NeighborState.Probe,
                3 => NeighborState.Delay,
                4 => NeighborState.Stale,
                5 => NeighborState.Reachable,
                6 => NeighborState.Permanent,
                _ => NeighborState.Unknown,
            },
            n.GetNumber("AddressFamily") == CimAccess.FamilyIpv6))];
    });

    private static (uint Index, string? Destination, string? NextHop) GetKey(CimInstance route) =>
        (route.GetInterfaceIndex(), route.GetString("DestinationPrefix"), route.GetString("NextHop"));
}
