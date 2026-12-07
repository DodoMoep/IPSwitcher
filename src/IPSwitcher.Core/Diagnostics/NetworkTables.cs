namespace IPSwitcher.Core.Diagnostics;

/// <param name="TotalMetric">Sum of route and interface metric; Windows prefers the lowest.</param>
public sealed record RouteRow(string Destination, string NextHop, string InterfaceName, long TotalMetric, bool IsIpv6, bool IsPersistent);

public enum NeighborState
{
    Unknown,
    Unreachable,
    Incomplete,
    Probe,
    Delay,
    Stale,
    Reachable,
    Permanent,
}

public sealed record NeighborRow(string Address, string MacAddress, string InterfaceName, NeighborState State, bool IsIpv6);

/// <summary>Reads system tables; works without administrator rights.</summary>
public interface INetworkTables
{
    Task<IReadOnlyList<RouteRow>> GetRoutesAsync();

    /// <summary>The ARP table for IPv4 and its counterpart for IPv6.</summary>
    Task<IReadOnlyList<NeighborRow>> GetNeighborsAsync();
}
