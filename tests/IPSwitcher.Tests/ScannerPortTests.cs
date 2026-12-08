using System.Collections.Concurrent;
using System.Diagnostics;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>Ports, NetBIOS and mDNS in the course of a scan, in a simulated network.</summary>
public class ScannerPortTests
{
    private const string Own = "192.168.1.5";
    private const string Host = "192.168.1.10";

    private static readonly ScanOptions _options = new() { ChecksPorts = true, Ports = "22, 80, 443", AddressesPerSecond = 1000, PortsPerSecond = 5000 };

    private readonly NetworkAdapterInfo _adapter = TestData.Adapter() with
    {
        Ipv4Addresses = [new(Own, 24, AddressOrigin.Dhcp, AddressState.Active)],
        DnsServers = ["192.168.1.1"],
    };

    private readonly FakeLan _lan = new();
    private readonly ConcurrentQueue<ScanResult> _results = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tells_the_states_of_ports_apart()
    {
        _lan.AddHost(Host);
        _lan.Ports[(Host, 22)] = PortStatus.Open;
        _lan.Ports[(Host, 80)] = PortStatus.Refused;
        _lan.Ports[(Host, 81)] = PortStatus.Unreachable;
        _lan.Ports[(Host, 82)] = PortStatus.Failed;
        await ScanAsync(Host, _options with { Ports = "22, 80-83" });
        Assert.Equal([false, true], _results.Select(r => r.IsComplete));
        Assert.Equal("22, 80-83", _results.First().Ports!.NotChecked);
        var ports = _results.Last().Ports!;
        Assert.Equal([22], ports.Open);
        Assert.Equal(("80", "81, 83", "82"), (ports.Closed, ports.NoAnswer, ports.NotChecked));
        Assert.Equal([DetectionMethod.Ping, DetectionMethod.Tcp], _results.Last().DetectedBy);
        Assert.All(_lan.Sources, s => Assert.Equal(Own, s));
    }

    [Fact]
    public async Task Silent_addresses_are_not_bothered_unless_requested()
    {
        _lan.Ports[(Host, 443)] = PortStatus.Open;
        _lan.NetBios[Host] = new("PC", null);
        await ScanAsync(Host, _options with { UsesNetBios = true });
        Assert.Empty(_lan.PortTargets);
        Assert.Equal((HostStatus.NoAnswer, "22, 80, 443", null), (_results.Single().Status, _results.Single().Ports!.NotChecked, _results.Single().NetBios));

        _lan.Names["10.1.168.192.in-addr.arpa"] = "pc.example";
        await ScanAsync(Host, _options with { UsesNetBios = true, ChecksSilentAddresses = true });
        var found = _results.Last();
        Assert.Equal((HostStatus.Reachable, "pc.example", "pc"), (found.Status, found.FullName, found.HostName));
        Assert.Equal([DetectionMethod.Tcp, DetectionMethod.NetBios], found.DetectedBy);
    }

    /// <summary>Firewalls refuse connections in the name of addresses that nobody uses.</summary>
    [Theory]
    [InlineData(PortStatus.Open, HostStatus.Reachable)]
    [InlineData(PortStatus.Refused, HostStatus.NoAnswer)]
    [InlineData(PortStatus.TimedOut, HostStatus.NoAnswer)]
    public async Task Only_an_open_port_proves_a_device(PortStatus port, HostStatus expected)
    {
        _lan.Ports[(Host, 80)] = port;
        await ScanAsync(Host, _options with { UsesPing = false, UsesArp = false });
        Assert.Equal(expected, Assert.Single(_results).Status);
    }

    [Fact]
    public async Task Arp_alone_says_nothing_about_remote_addresses()
    {
        _lan.Ports[("10.0.0.10", 80)] = PortStatus.Open;
        await ScanAsync("10.0.0.10", _options with { UsesPing = false });
        Assert.Equal([DetectionMethod.Tcp], Assert.Single(_results).DetectedBy);
    }

    [Fact]
    public async Task Names_fall_back_from_dns_to_netbios()
    {
        _lan.AddHost(Host);
        _lan.NetBios[Host] = new("FILESERVER", "OFFICE");
        await ScanAsync(Host, new ScanOptions { UsesNetBios = true });
        Assert.Equal(("FILESERVER", null, "OFFICE"), (_results.Last().HostName, _results.Last().FullName, _results.Last().NetBios!.Group));
        Assert.Empty(_lan.PortTargets);
    }

    [Fact]
    public async Task Connections_are_limited_per_device_and_in_total()
    {
        _lan.PortWait = token => Task.Delay(30, token);
        _lan.AddHost(Host);
        await ScanAsync(Host, _options with { Ports = "1-40", PortParallelism = 4 });
        Assert.InRange(_lan.MaxConnections, 2, 4);

        for (var i = 1; i < 255; i++)
        {
            _lan.AddHost($"192.168.1.{i}");
        }

        _lan.PortWait = token => Task.Delay(100, token);
        await ScanAsync("192.168.1.1 - 192.168.1.40", _options with { Ports = "1-20", PortParallelism = 64, Parallelism = 128 });
        Assert.InRange(_lan.MaxConnections, 5, 256);
    }

    [Fact]
    public async Task The_rate_of_connections_is_limited()
    {
        _lan.AddHost(Host);
        var elapsed = Stopwatch.StartNew();
        await ScanAsync(Host, _options with { Ports = "1-21", PortsPerSecond = 50, PortParallelism = 64 });
        Assert.True(elapsed.ElapsedMilliseconds >= 380, $"{elapsed.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Cancelling_keeps_the_open_ports_found_so_far()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        _lan.AddHost(Host);
        _lan.Ports[(Host, 1)] = PortStatus.Open;
        _lan.PortWait = token => _lan.PortTargets.Count > 1 ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
        var scan = ScanAsync(Host, _options with { Ports = "1-100", PortParallelism = 1 }, stop.Token);
        while (_lan.PortTargets.Count < 2)
        {
            await Task.Delay(5, Cancel);
        }

        await stop.CancelAsync();
        Assert.Equal(ScanEnd.Cancelled, await scan);
        var last = _results.Last();
        Assert.Equal([1], last.Ports!.Open);
        Assert.Equal(("2-100", false), (last.Ports.NotChecked, last.IsComplete));
    }

    [Fact]
    public async Task Announcements_complete_the_results()
    {
        const string type = "_ipp._tcp.local";
        _lan.AddHost(Host);
        _lan.Announce(Host, "_services._dns-sd._udp.local", new DnsRecord("_services._dns-sd._udp.local", "PTR", default, type));
        _lan.Announce(Host, type, new DnsRecord(type, "PTR", default, $"P.{type}"), new DnsRecord("p.local", "A", default, Host));
        _lan.Announce("192.168.1.11", type, new DnsRecord("q.local", "A", default, "192.168.1.11"));
        _lan.Announce("192.168.1.99", type, new DnsRecord("outside.local", "A", default, "192.168.1.99"), new DnsRecord("remote.local", "A", default, "10.0.0.1"));
        Assert.Equal(ScanEnd.Completed, await ScanAsync("192.168.1.10 - 192.168.1.12, 10.0.0.1", new ScanOptions { UsesMdns = true, AddressesPerSecond = 1000 }));
        var latest = _results.GroupBy(r => r.Address).ToDictionary(g => g.Key, g => g.Last());
        Assert.Equal(("p", "P", 1L), (latest[Host].HostName, latest[Host].Services.Single().Name, latest[Host].Milliseconds));
        Assert.Equal([DetectionMethod.Ping, DetectionMethod.Mdns], latest[Host].DetectedBy);
        Assert.Equal((HostStatus.Reachable, "q.local"), (latest["192.168.1.11"].Status, latest["192.168.1.11"].MdnsName));
        Assert.Equal(HostStatus.NoAnswer, latest["10.0.0.1"].Status);
        Assert.Equal(4, latest.Count);
        Assert.Equal(Own, _lan.MulticastSource);
    }

    [Fact]
    public async Task Nothing_is_sent_that_was_not_chosen()
    {
        _lan.AddHost(Host);
        await ScanAsync(Host, new ScanOptions { Ports = "80" });
        Assert.Empty(_lan.PortTargets);
        Assert.Empty(_lan.NetBiosTargets);
        Assert.Empty(_lan.MulticastNames);
        Assert.Null(_results.Single().Ports);
    }

    private Task<ScanEnd> ScanAsync(string ranges, ScanOptions options, CancellationToken? token = null)
    {
        Assert.True(ScanRanges.TryParse(ranges, out var parsed, out _));
        return new NetworkScanner(_lan, _lan, _lan, _lan, new FakeMonitor(_adapter), TimeProvider.System).RunAsync(
            new ScanRequest(_adapter.Id, new AddressEntry(Own, 24), parsed, options), _results.Enqueue, token ?? Cancel);
    }
}
