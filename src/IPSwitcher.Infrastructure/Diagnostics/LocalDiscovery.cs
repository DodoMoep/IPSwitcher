using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Infrastructure.Diagnostics;

public sealed class LocalDiscovery : ILocalDiscovery
{
    private const int NetBiosPort = 137;
    private const int MulticastDnsPort = 5353;
    private const int MulticastHopLimit = 255;
    private const int Attempts = 2;

    /// <summary>
    /// Enough for thousands of devices. Names in a packet can refer to each other, so a hostile one takes up much more
    /// memory than its size.
    /// </summary>
    private const int MaxReceivedBytes = 4 * 1024 * 1024;

    /// <summary>After this many packets there is a short break, so that slow devices can keep up.</summary>
    private const int PacketsAtOnce = 10;

    private static readonly IPAddress _multicastGroup = IPAddress.Parse("224.0.0.251");
    private static readonly TimeSpan _break = TimeSpan.FromMilliseconds(20);

    public async Task<NetBiosInfo?> GetNetBiosAsync(IPAddress target, IPAddress source, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var id = CreateId();
        var question = NetBiosMessage.EncodeQuestion(id);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        var buffer = new byte[2048];
        try
        {
            socket.Bind(new IPEndPoint(source, 0));

            // Connecting makes Windows drop packets from anyone but this device.
            await socket.ConnectAsync(new IPEndPoint(target, NetBiosPort), cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return null;
        }

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout / Attempts);
            try
            {
                await socket.SendAsync(question, limit.Token).ConfigureAwait(false);
                while (true)
                {
                    var length = await socket.ReceiveAsync(buffer, limit.Token).ConfigureAwait(false);
                    if (NetBiosMessage.Decode(buffer.AsSpan(0, length), id) is { } info)
                    {
                        return info;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The packet may have been lost.
            }
            catch (SocketException)
            {
                // The device reports that nobody listens, or it cannot be reached at all.
                return null;
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<MulticastAnswer>> AskMulticastAsync(
        IPAddress source, IReadOnlyCollection<string> names, TimeSpan wait, CancellationToken cancellationToken)
    {
        var answers = new List<MulticastAnswer>();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            // With a port other than 5353, devices send their answers to us alone instead of to everybody.
            socket.Bind(new IPEndPoint(source, 0));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, source.GetAddressBytes());
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, MulticastHopLimit);
            var receiving = ReceiveAsync(socket, answers, stop.Token);
            try
            {
                for (var attempt = 0; attempt < Attempts; attempt++)
                {
                    await SendAsync(socket, names, cancellationToken).ConfigureAwait(false);
                    await Task.Delay(wait / Attempts, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await stop.CancelAsync().ConfigureAwait(false);
                await receiving.ConfigureAwait(false);
            }
        }
        catch (SocketException)
        {
            // For example an interface without multicast. What has been received so far is still valid.
        }

        return answers;
    }

    private static ushort CreateId() => (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);

    private static async Task SendAsync(Socket socket, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        var group = new IPEndPoint(_multicastGroup, MulticastDnsPort);
        foreach (var batch in names.Chunk(PacketsAtOnce))
        {
            foreach (var name in batch)
            {
                var question = DnsMessage.EncodeQuestion(CreateId(), name, DnsRecordType.PTR, isMulticast: true);
                await socket.SendToAsync(question, group, cancellationToken).ConfigureAwait(false);
            }

            await Task.Delay(_break, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ReceiveAsync(Socket socket, List<MulticastAnswer> answers, CancellationToken cancellationToken)
    {
        var buffer = new byte[ushort.MaxValue];
        var anyone = new IPEndPoint(IPAddress.Any, 0);
        var total = 0;
        while (total < MaxReceivedBytes)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, anyone, cancellationToken).ConfigureAwait(false);
                var sender = (IPEndPoint)received.RemoteEndPoint;
                total += received.ReceivedBytes;

                // Genuine answers always come from this port.
                if (sender.Port == MulticastDnsPort)
                {
                    answers.Add(new(sender.Address, DnsMessage.DecodeMulticast(buffer.AsSpan(0, received.ReceivedBytes))));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (InvalidDataException)
            {
                // One broken device must not hide the others.
            }
            catch (SocketException exception) when (exception.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
            {
                // Concerns a single packet only.
            }
        }
    }
}
