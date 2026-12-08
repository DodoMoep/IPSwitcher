using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Infrastructure.Diagnostics;

namespace IPSwitcher.Tests;

/// <summary>Uses only the loopback interface.</summary>
public class DiagnosticsTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    private readonly NetworkProbe _probe = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void Statistics_count_losses()
    {
        var statistics = new PingStatistics();
        Assert.Equal((0, null), (statistics.LossPercent, statistics.Average));
        foreach (var outcome in new PingOutcome[] { new(PingStatus.Success, null, 10), new(PingStatus.TimedOut), new(PingStatus.Success, null, 4), new(PingStatus.Unreachable, null, 1) })
        {
            statistics = statistics.Add(outcome);
        }

        Assert.Equal((4, 2, 50, 4, 10, 7), (statistics.Sent, statistics.Received, statistics.LossPercent, statistics.Minimum, statistics.Maximum, statistics.Average));
    }

    [Theory]
    [InlineData("127.0.0.1", null)]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("::1", null)]
    public async Task Pings_the_local_machine(string target, string? source)
    {
        var outcome = await _probe.PingAsync(IPAddress.Parse(target), source is null ? null : IPAddress.Parse(source), 64, _timeout, Cancel);
        Assert.Equal((PingStatus.Success, target), (outcome.Status, outcome.Address?.ToString()));
        Assert.NotNull(outcome.Milliseconds);
    }

    [Fact]
    public async Task A_source_address_that_does_not_exist_is_reported_as_failure() =>
        Assert.Equal(
            PingStatus.Failed,
            (await _probe.PingAsync(IPAddress.Loopback, IPAddress.Parse("192.0.2.99"), 64, _timeout, Cancel)).Status);

    [Theory]
    [InlineData("127.0.0.1", AddressPreference.Automatic, "127.0.0.1")]
    [InlineData(" [::1] ", AddressPreference.Automatic, "::1")]
    [InlineData("127.0.0.1", AddressPreference.Ipv6, null)]
    [InlineData("localhost", AddressPreference.Ipv4, "127.0.0.1")]
    [InlineData("", AddressPreference.Automatic, null)]
    public async Task Resolves_hosts(string host, AddressPreference preference, string? expected) =>
        Assert.Equal(expected, (await _probe.ResolveAsync(host, preference, Cancel))?.ToString());

    [Fact]
    public async Task Distinguishes_open_and_closed_ports()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.Equal(PortStatus.Open, (await _probe.TestPortAsync(IPAddress.Loopback, port, null, _timeout, Cancel)).Status);
        listener.Stop();

        // Must not be mistaken for a timeout, even with a limit of one second.
        var refused = await _probe.TestPortAsync(IPAddress.Loopback, port, IPAddress.Loopback, TimeSpan.FromSeconds(1), Cancel);
        Assert.Equal(PortStatus.Refused, refused.Status);
    }

    [Fact]
    public async Task Traceroute_lists_silent_routers_and_stops_at_the_target()
    {
        var target = IPAddress.Parse("192.0.2.9");
        var router = IPAddress.Parse("10.0.0.1");
        var probe = new FakeProbe(hop => hop switch
        {
            1 => new(PingStatus.HopLimitReached, router, 1),
            2 => new(PingStatus.TimedOut),
            _ => new(PingStatus.Success, target, 9),
        });
        var hops = await CollectAsync(probe, target);
        Assert.Equal([(1, router, false), (2, null, false), (3, target, true)], hops.Select(h => (h.Number, h.Address, h.IsTarget)));
        Assert.Equal([null, null, null], hops[1].Times);
    }

    [Fact]
    public async Task Traceroute_ends_where_the_target_is_reported_unreachable()
    {
        var router = IPAddress.Parse("10.0.0.1");
        var hops = await CollectAsync(new FakeProbe(_ => new(PingStatus.Unreachable, router, 1)), IPAddress.Parse("192.0.2.9"));
        Assert.False(Assert.Single(hops).IsTarget);
    }

    [Fact]
    public async Task Traceroute_gives_up_after_the_maximum() =>
        Assert.Equal(30, (await CollectAsync(new FakeProbe(_ => new(PingStatus.TimedOut)), IPAddress.Parse("192.0.2.9"))).Count);

    [Fact]
    public async Task Asks_again_over_tcp_if_the_answer_was_truncated()
    {
        var (udp, tcp) = ListenOnSamePort();
        using var udpScope = udp;
        using var tcpScope = tcp;
        var endPoint = (IPEndPoint)udp.Client.LocalEndPoint!;
        var server = Task.Run(
            async () =>
            {
                var question = await udp.ReceiveAsync(Cancel);

                // A stray packet with a wrong ID has to be ignored.
                await udp.SendAsync(Answer([0, 0], 0x8180), question.RemoteEndPoint, Cancel);
                await udp.SendAsync(Answer(question.Buffer, 0x8380), question.RemoteEndPoint, Cancel);
                using var client = await tcp.AcceptTcpClientAsync(Cancel);
                var stream = client.GetStream();
                var header = new byte[2];
                await stream.ReadExactlyAsync(header, Cancel);
                var request = new byte[BinaryPrimitives.ReadUInt16BigEndian(header)];
                await stream.ReadExactlyAsync(request, Cancel);
                var answer = Answer(request, 0x8183);
                await stream.WriteAsync((byte[])[(byte)(answer.Length >> 8), (byte)answer.Length, .. answer], Cancel);
            },
            Cancel);

        var response = await new DnsClient().QueryAsync(endPoint, "ab.de", DnsRecordType.A, _timeout, IPAddress.Loopback, Cancel);
        await server;
        Assert.Equal(DnsResponseCode.NameDoesNotExist, response.Code);
    }

    [Fact]
    public async Task Reports_a_silent_dns_server()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await Assert.ThrowsAsync<TimeoutException>(() => new DnsClient().QueryAsync(
            (IPEndPoint)udp.Client.LocalEndPoint!, "ab.de", DnsRecordType.A, TimeSpan.FromMilliseconds(200), null, Cancel));
    }

    /// <summary>Windows reserves ranges of ports per protocol, so a port that is free for one may be refused for the other.</summary>
    private static (UdpClient Udp, TcpListener Tcp) ListenOnSamePort()
    {
        for (var attempt = 0; ; attempt++)
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            try
            {
                return (new UdpClient((IPEndPoint)tcp.LocalEndpoint), tcp);
            }
            catch (SocketException) when (attempt < 50)
            {
                tcp.Dispose();
            }
        }
    }

    private static byte[] Answer(byte[] question, ushort flags)
    {
        var answer = DnsMessageTests.Message(flags);
        question.AsSpan(0, 2).CopyTo(answer);
        return answer;
    }

    private static async Task<List<TraceHop>> CollectAsync(IProbe probe, IPAddress target)
    {
        var hops = new List<TraceHop>();
        await foreach (var hop in new Traceroute(probe).RunAsync(target, 30, _timeout, Cancel))
        {
            hops.Add(hop);
        }

        return hops;
    }

    private sealed class FakeProbe(Func<int, PingOutcome> reply) : IProbe
    {
        public Task<PingOutcome> PingAsync(IPAddress target, IPAddress? source, int hopLimit, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(reply(hopLimit));

        public Task<IPAddress?> ResolveAsync(string host, AddressPreference preference, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> GetNameAsync(IPAddress address, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> GetMacAddressAsync(IPAddress target, IPAddress source, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PortOutcome> TestPortAsync(IPAddress target, int port, IPAddress? source, TimeSpan timeout, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
