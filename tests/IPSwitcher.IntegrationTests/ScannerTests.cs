using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Infrastructure.Diagnostics;
using IPSwitcher.Infrastructure.Network;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.IntegrationTests;

/// <summary>
/// Sends packets to other addresses and therefore runs only where the tests that change the configuration may run.
/// </summary>
[Collection(ChangeGuard.Collection)]
public class ScannerTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finds_the_gateway_and_itself()
    {
        using var monitor = await CreateMonitorAsync();
        var (adapter, source) = Find(monitor);
        var gateway = adapter.Ipv4Gateways[0];
        var results = new ConcurrentDictionary<string, ScanResult>();
        var end = await Scan(monitor, adapter, source, $"{gateway}/28, {source.Address}", r => results[r.Address] = r, Cancel);
        foreach (var result in results.Values.Where(r => r.Status != HostStatus.NoAnswer))
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{result.Address} {result.Status} {result.MacAddress} {result.Milliseconds} ms {string.Join('+', result.DetectedBy)} {result.FullName}");
        }

        Assert.Equal(ScanEnd.Completed, end);
        Assert.Equal(HostStatus.Reachable, results[gateway].Status);
        Assert.Contains(DetectionMethod.Arp, results[gateway].DetectedBy);
        Assert.True(MacAddress.IsDevice(results[gateway].MacAddress));
        Assert.Equal(HostStatus.Reachable, results[source.Address].Status);
        Assert.Contains(results.Values, r => r.Status == HostStatus.NoAnswer);
    }

    [Fact]
    public async Task Arp_fails_for_a_source_address_of_nobody()
    {
        using var monitor = await CreateMonitorAsync();
        var gateway = IPAddress.Parse(Find(monitor).Adapter.Ipv4Gateways[0]);
        Assert.Null(await new NetworkProbe().GetMacAddressAsync(gateway, IPAddress.Parse("192.0.2.99"), Cancel));
    }

    [Fact]
    public async Task Cancelling_does_not_wait_for_windows()
    {
        using var monitor = await CreateMonitorAsync();
        var (adapter, source) = Find(monitor);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var scan = Scan(monitor, adapter, source, $"{source.Address}/24", _ => { }, stop.Token);
        await Task.Delay(700, Cancel);
        var elapsed = Stopwatch.StartNew();
        await stop.CancelAsync();
        Assert.Equal(ScanEnd.Cancelled, await scan);
        Assert.True(elapsed.ElapsedMilliseconds < 1000, $"{elapsed.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Tells_open_and_closed_ports_apart()
    {
        using var monitor = await CreateMonitorAsync();
        var (adapter, source) = Find(monitor);
        using var listener = new TcpListener(IPAddress.Parse(source.Address), 0);
        listener.Start();
        var open = ((IPEndPoint)listener.LocalEndpoint).Port;
        var closed = open == 65_535 ? open - 1 : open + 1;
        var results = new ConcurrentQueue<ScanResult>();
        var options = new ScanOptions { ChecksPorts = true, Ports = $"{open}, {closed}", UsesNetBios = true };
        Assert.Equal(ScanEnd.Completed, await Scan(monitor, adapter, source, $"{source.Address}, {adapter.Ipv4Gateways[0]}", results.Enqueue, Cancel, options));
        foreach (var result in results)
        {
            Write($"{result.Address} {result.IsComplete} open {PortList.Format(result.Ports!.Open)} closed {result.Ports.Closed} silent {result.Ports.NoAnswer} unchecked {result.Ports.NotChecked} NetBIOS {result.NetBios}");
        }

        var own = results.Last(r => r.Address == source.Address);
        Assert.Equal([open], own.Ports!.Open);
        Assert.Equal(closed.ToString(System.Globalization.CultureInfo.InvariantCulture), own.Ports.Closed);
        Assert.Contains(DetectionMethod.Tcp, own.DetectedBy);
    }

    [Fact]
    public async Task Checks_many_ports_quickly_and_completely()
    {
        using var monitor = await CreateMonitorAsync();
        var (adapter, source) = Find(monitor);
        var results = new ConcurrentQueue<ScanResult>();
        var elapsed = Stopwatch.StartNew();
        var options = new ScanOptions { ChecksPorts = true, Ports = "1-5000", PortParallelism = ScanOptions.MaxPortParallelism, PortsPerSecond = 5000 };
        Assert.Equal(ScanEnd.Completed, await Scan(monitor, adapter, source, source.Address, results.Enqueue, Cancel, options));
        var ports = results.Last().Ports!;
        Write($"{elapsed.Elapsed} open {PortList.Format(ports.Open)} silent {ports.NoAnswer} unchecked {ports.NotChecked}");

        // Windows does not let programs connect to this port.
        Assert.True(ports.NotChecked is "" or "137", ports.NotChecked);
        Assert.NotEmpty(ports.Open);
    }

    /// <summary>The device is simulated on this computer, but the packets are real.</summary>
    [Fact]
    public async Task Finds_announced_services()
    {
        using var monitor = await CreateMonitorAsync();
        var (adapter, source) = Find(monitor);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var answering = AnswerMulticastAsync(IPAddress.Parse(source.Address), stop.Token);
        var results = new ConcurrentQueue<ScanResult>();
        var options = new ScanOptions { UsesMdns = true, ResolvesNames = false };
        Assert.Equal(ScanEnd.Completed, await Scan(monitor, adapter, source, $"{source.Address}, {adapter.Ipv4Gateways[0]}", results.Enqueue, Cancel, options));
        await stop.CancelAsync();
        await answering;
        foreach (var result in results)
        {
            Write($"{result.Address} {string.Join('+', result.DetectedBy)} {result.MdnsName} {string.Join(", ", result.Services)}");
        }

        Assert.Contains(new AnnouncedService("_ipsw-test._tcp", "Printer", 631), results.Last(r => r.Address == source.Address).Services);
    }

    private static async Task AnswerMulticastAsync(IPAddress source, CancellationToken cancellationToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        // Windows itself listens on this port as well.
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(new IPEndPoint(IPAddress.Any, 5353));
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(IPAddress.Parse("224.0.0.251"), source));
        var buffer = new byte[2048];
        try
        {
            while (true)
            {
                var received = await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), cancellationToken);
                var question = Encoding.Latin1.GetString(buffer, 0, received.ReceivedBytes);
                var isQuestion = (buffer[2] & 0x80) == 0;
                byte[] type = [.. Name("_ipsw-test", "_tcp", "local")];
                byte[] instance = [.. Name("Printer", "_ipsw-test", "_tcp", "local")];
                byte[] host = [.. Name("ipsw-printer", "local")];
                byte[]? answer = !isQuestion ? null
                    : question.Contains("_services", StringComparison.Ordinal) ? [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, .. Record(Name("_services", "_dns-sd", "_udp", "local"), 12, type)]
                    : question.Contains("_ipsw-test", StringComparison.Ordinal) ?
                    [
                        0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 2,
                        .. Record(type, 12, instance),
                        .. Record(instance, 33, [0, 0, 0, 0, 0x02, 0x77, .. host]),
                        .. Record(host, 1, source.GetAddressBytes()),
                    ]
                    : null;
                if (answer is not null)
                {
                    await socket.SendToAsync(answer, received.RemoteEndPoint, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The test is over.
        }
    }

    private static byte[] Name(params string[] labels) => [.. labels.SelectMany(l => Encoding.ASCII.GetBytes(l).Prepend((byte)l.Length)), 0];

    private static byte[] Record(byte[] name, byte type, byte[] data) => [.. name, 0, type, 0, 1, 0, 0, 0, 10, 0, (byte)data.Length, .. data];

    private static void Write(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    private static async Task<NetworkMonitor> CreateMonitorAsync()
    {
        ChangeGuard.GetInterfaceOrSkip();
        var monitor = new NetworkMonitor(new WindowsNetworkReader(NullLogger<WindowsNetworkReader>.Instance, TimeProvider.System), NullLogger<NetworkMonitor>.Instance);
        await monitor.RefreshAsync();
        return monitor;
    }

    private static (NetworkAdapterInfo Adapter, AddressEntry Source) Find(NetworkMonitor monitor)
    {
        var id = ChangeGuard.GetInterfaceOrSkip();
        var adapter = monitor.Adapters.Single(a => a.Id == id);
        Assert.SkipUnless(adapter is { IsConnected: true, Ipv4Gateways.Count: > 0, Ipv4Addresses.Count: > 0 }, "Needs a connection with a gateway.");
        return (adapter, new AddressEntry(adapter.Ipv4Addresses[0].Address, adapter.Ipv4Addresses[0].PrefixLength));
    }

    private static Task<ScanEnd> Scan(
        NetworkMonitor monitor,
        NetworkAdapterInfo adapter,
        AddressEntry source,
        string ranges,
        Action<ScanResult> report,
        CancellationToken cancellationToken,
        ScanOptions? options = null)
    {
        Assert.True(ScanRanges.TryParse(ranges, out var parsed, out _));
        var scanner = new NetworkScanner(new NetworkProbe(), new DnsClient(), new NetworkTables(), new LocalDiscovery(), monitor, TimeProvider.System);
        return scanner.RunAsync(new ScanRequest(adapter.Id, source, parsed, options ?? new ScanOptions()), report, cancellationToken);
    }
}
