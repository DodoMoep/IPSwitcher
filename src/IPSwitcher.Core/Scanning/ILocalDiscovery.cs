using System.Net;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.Core.Scanning;

public sealed record MulticastAnswer(IPAddress Sender, IReadOnlyList<DnsRecord> Records);

/// <summary>Asks devices for their names without a server. Runs only on request of the user.</summary>
public interface ILocalDiscovery
{
    /// <returns>Null if the device did not answer.</returns>
    Task<NetBiosInfo?> GetNetBiosAsync(IPAddress target, IPAddress source, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Sends PTR questions to all devices of the local network and collects the answers.</summary>
    /// <returns>Empty if nobody answered or Windows could not send.</returns>
    Task<IReadOnlyList<MulticastAnswer>> AskMulticastAsync(
        IPAddress source, IReadOnlyCollection<string> names, TimeSpan wait, CancellationToken cancellationToken);
}
