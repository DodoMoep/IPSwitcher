using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Infrastructure.Network;
using Microsoft.Management.Infrastructure;

namespace IPSwitcher.Infrastructure.Diagnostics;

/// <summary>Asks one DNS server directly, bypassing the cache and configuration of Windows.</summary>
public sealed class DnsClient : IDnsClient
{
    public async Task<DnsResponse> QueryAsync(
        IPEndPoint server, string name, DnsRecordType type, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var id = (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
        var question = DnsMessage.EncodeQuestion(id, name, type);
        try
        {
            // An answer that does not fit into one packet is fetched again over TCP.
            var response = await QueryUdpAsync(server, question, id, limit.Token).ConfigureAwait(false);
            return response.IsTruncated ? await QueryTcpAsync(server, question, id, limit.Token).ConfigureAwait(false) : response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The DNS server did not answer in time.");
        }
        catch (Exception exception) when (exception is SocketException or InvalidDataException)
        {
            throw new IOException(exception.Message, exception);
        }
    }

    public Task FlushCacheAsync() => Task.Run(() =>
    {
        using var session = CimSession.Create(null);
        using var parameters = new CimMethodParametersCollection();
        session.InvokeMethod(CimAccess.Namespace, "MSFT_DNSClientCache", "Clear", parameters);
    });

    private static async Task<DnsResponse> QueryUdpAsync(IPEndPoint server, byte[] question, ushort id, CancellationToken cancellationToken)
    {
        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);

        // Connecting makes Windows drop packets from anyone but this server.
        await socket.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
        await socket.SendAsync(question, cancellationToken).ConfigureAwait(false);
        var buffer = new byte[ushort.MaxValue];
        while (true)
        {
            var length = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);

            // A late answer to an earlier question is ignored.
            if (length >= 2 && BinaryPrimitives.ReadUInt16BigEndian(buffer) == id)
            {
                return DnsMessage.Decode(buffer.AsSpan(0, length), id);
            }
        }
    }

    private static async Task<DnsResponse> QueryTcpAsync(IPEndPoint server, byte[] question, ushort id, CancellationToken cancellationToken)
    {
        using var socket = new Socket(server.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
        await using var stream = new NetworkStream(socket);
        var request = new byte[question.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(request, (ushort)question.Length);
        question.CopyTo(request, 2);
        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);

        var header = new byte[2];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var message = new byte[BinaryPrimitives.ReadUInt16BigEndian(header)];
        await stream.ReadExactlyAsync(message, cancellationToken).ConfigureAwait(false);
        return DnsMessage.Decode(message, id);
    }
}
