using System.Net;

namespace IPSwitcher.Core.Diagnostics;

public enum PingStatus
{
    Success,
    TimedOut,

    /// <summary>A router on the way answered because the hop limit was reached.</summary>
    HopLimitReached,
    Unreachable,
    Failed,
}

/// <param name="Address">Who answered; null if nobody did.</param>
public sealed record PingOutcome(PingStatus Status, IPAddress? Address = null, long? Milliseconds = null);

public enum PortStatus
{
    Open,

    /// <summary>The host answered that nothing is listening.</summary>
    Refused,

    /// <summary>No answer, typically because of a firewall.</summary>
    TimedOut,
    Unreachable,

    /// <summary>Windows could not try to connect.</summary>
    Failed,
}

public sealed record PortOutcome(PortStatus Status, double Milliseconds);

public enum AddressPreference
{
    Automatic,
    Ipv4,
    Ipv6,
}

/// <summary>Sends single test packets. Runs only on request of the user.</summary>
public interface IProbe
{
    /// <returns>Null if the name cannot be resolved in the requested family.</returns>
    Task<IPAddress?> ResolveAsync(string host, AddressPreference preference, CancellationToken cancellationToken);

    /// <returns>Null if there is no name for the address.</returns>
    Task<string?> GetNameAsync(IPAddress address, CancellationToken cancellationToken);

    /// <param name="source">Local IPv4 address to send from, or null to let Windows choose.</param>
    Task<PingOutcome> PingAsync(IPAddress target, IPAddress? source, int hopLimit, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Asks for the MAC address of a device in the subnet of the source address.</summary>
    /// <returns>Null if nobody answered.</returns>
    Task<string?> GetMacAddressAsync(IPAddress target, IPAddress source, CancellationToken cancellationToken);

    /// <param name="source">Local address to connect from, or null to let Windows choose. Must have the family of the target.</param>
    Task<PortOutcome> TestPortAsync(IPAddress target, int port, IPAddress? source, TimeSpan timeout, CancellationToken cancellationToken);
}
