using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.Infrastructure.Diagnostics;

public sealed class NetworkProbe : IProbe
{
    /// <summary>SIO_TCP_INITIAL_RTO from mstcpip.h.</summary>
    private const uint ControlInitialRto = 0x98000011;

    private static readonly byte[] _payload = new byte[32];

    public async Task<IPAddress?> ResolveAsync(string host, AddressPreference preference, CancellationToken cancellationToken)
    {
        host = host.Trim().Trim('[', ']');
        if (host.Length == 0)
        {
            return null;
        }

        var family = preference switch
        {
            AddressPreference.Ipv4 => AddressFamily.InterNetwork,
            AddressPreference.Ipv6 => AddressFamily.InterNetworkV6,
            _ => AddressFamily.Unspecified,
        };
        if (IPAddress.TryParse(host, out var address))
        {
            return family == AddressFamily.Unspecified || address.AddressFamily == family ? address : null;
        }

        try
        {
            return (await Dns.GetHostAddressesAsync(host, family, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            return null;
        }
    }

    public async Task<string?> GetNameAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            var name = (await Dns.GetHostEntryAsync(address.ToString(), cancellationToken).ConfigureAwait(false)).HostName;
            return name == address.ToString() ? null : name;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    public async Task<PingOutcome> PingAsync(IPAddress target, IPAddress? source, int hopLimit, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (source is { AddressFamily: AddressFamily.InterNetwork } && target.AddressFamily == AddressFamily.InterNetwork)
        {
            // The framework offers no way to choose the source address.
            return await BlockingCalls.RunAsync(() => NativePing.Send(source, target, hopLimit, timeout, _payload), cancellationToken).ConfigureAwait(false);
        }

        var elapsed = Stopwatch.StartNew();
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(target, timeout, _payload, new PingOptions(hopLimit, dontFragment: false), cancellationToken).ConfigureAwait(false);
            return reply.Status switch
            {
                IPStatus.Success => new(PingStatus.Success, reply.Address, reply.RoundtripTime),

                // The framework reports a time only for successful replies.
                IPStatus.TtlExpired or IPStatus.TimeExceeded => new(PingStatus.HopLimitReached, reply.Address, elapsed.ElapsedMilliseconds),
                IPStatus.TimedOut => new(PingStatus.TimedOut),
                IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable or IPStatus.DestinationPortUnreachable
                    or IPStatus.DestinationProhibited or IPStatus.DestinationUnreachable => new(PingStatus.Unreachable, reply.Address, elapsed.ElapsedMilliseconds),
                _ => new(PingStatus.Failed),
            };
        }
        catch (PingException exception) when (exception.InnerException is Win32Exception or SocketException)
        {
            return new(PingStatus.Failed);
        }
    }

    public Task<string?> GetMacAddressAsync(IPAddress target, IPAddress source, CancellationToken cancellationToken) =>
        BlockingCalls.RunAsync(() => NativeArp.Send(target, source), cancellationToken);

    public async Task<PortOutcome> TestPortAsync(
        IPAddress target, int port, IPAddress? source, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            using var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            DisableRetransmission(socket);
            try
            {
                if (source is not null)
                {
                    socket.Bind(new IPEndPoint(source, 0));
                }

                await socket.ConnectAsync(new IPEndPoint(target, port), limit.Token).ConfigureAwait(false);
                return new(PortStatus.Open, elapsed.Elapsed.TotalMilliseconds);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new(PortStatus.TimedOut, elapsed.Elapsed.TotalMilliseconds);
            }
            catch (SocketException exception) when (exception.SocketErrorCode == SocketError.TimedOut)
            {
                // A single lost packet proves nothing, so try again until the user's own limit is reached.
            }
            catch (SocketException exception)
            {
                var status = exception.SocketErrorCode switch
                {
                    SocketError.ConnectionRefused => PortStatus.Refused,
                    SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.HostDown => PortStatus.Unreachable,
                    _ => PortStatus.Failed,
                };
                return new(status, elapsed.Elapsed.TotalMilliseconds);
            }
        }
    }

    /// <summary>
    /// By default Windows repeats a refused connection for two seconds. That would falsify the time and, with a short
    /// limit, make a closed port look like one behind a firewall.
    /// </summary>
    private static void DisableRetransmission(Socket socket)
    {
        // TCP_INITIAL_RTO_PARAMETERS: keep the default round trip time (0xFFFF), no retransmissions (0xFE), padding.
        byte[] parameters = [0xFF, 0xFF, 0xFE, 0];
        socket.IOControl(unchecked((int)ControlInitialRto), parameters, null);
    }
}
