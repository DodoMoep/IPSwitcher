using System.Net;
using System.Runtime.CompilerServices;

namespace IPSwitcher.Core.Diagnostics;

/// <param name="Address">Null if no router answered at this distance.</param>
/// <param name="Times">One entry per attempt; null where no answer arrived.</param>
public sealed record TraceHop(int Number, IPAddress? Address, IReadOnlyList<long?> Times, bool IsTarget);

/// <summary>Finds the routers on the way by sending packets with an increasing hop limit.</summary>
public sealed class Traceroute(IProbe probe)
{
    private const int Attempts = 3;

    public async IAsyncEnumerable<TraceHop> RunAsync(
        IPAddress target, int maxHops, TimeSpan timeout, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var hop = 1; hop <= maxHops; hop++)
        {
            IPAddress? address = null;
            var times = new List<long?>();
            var reached = false;
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var outcome = await probe.PingAsync(target, null, hop, timeout, cancellationToken).ConfigureAwait(false);
                var answered = outcome.Status is PingStatus.Success or PingStatus.HopLimitReached or PingStatus.Unreachable;
                address ??= answered ? outcome.Address : null;
                times.Add(answered ? outcome.Milliseconds : null);

                // Beyond a router that reports "unreachable" there is nothing more to find.
                reached |= outcome.Status is PingStatus.Success or PingStatus.Unreachable;
            }

            yield return new TraceHop(hop, address, times, reached && target.Equals(address));
            if (reached)
            {
                yield break;
            }
        }
    }
}
