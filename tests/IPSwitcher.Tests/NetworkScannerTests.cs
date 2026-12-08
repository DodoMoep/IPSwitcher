using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>Scans only a simulated network.</summary>
public class NetworkScannerTests
{
    private const string Own = "192.168.1.5";
    private const string Mac = "00-11-22-33-44-66";

    private static readonly NetworkAdapterInfo _adapter = TestData.Adapter() with
    {
        Ipv4Addresses = [new(Own, 24, AddressOrigin.Dhcp, AddressState.Active)],
        DnsServers = ["fd00::53", "192.168.1.1"],
    };

    private readonly FakeLan _lan = new();
    private readonly FakeMonitor _monitor = new(_adapter);
    private readonly ConcurrentQueue<ScanResult> _results = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Merges_the_findings_of_all_methods()
    {
        _lan.AddHost("192.168.1.10", 7);
        _lan.Macs["192.168.1.10"] = Mac;
        _lan.Names["10.1.168.192.in-addr.arpa"] = "printer.office.example.";
        Assert.Equal(ScanEnd.Completed, await ScanAsync("192.168.1.10"));
        var result = Assert.Single(_results);
        Assert.Equal((HostStatus.Reachable, 7L, Mac, "printer", "printer.office.example"), (result.Status, result.Milliseconds, result.MacAddress, result.HostName, result.FullName));
        Assert.Equal([DetectionMethod.Ping, DetectionMethod.Arp], result.DetectedBy);
    }

    [Fact]
    public async Task A_device_that_ignores_ping_is_found_by_arp()
    {
        _lan.Macs["192.168.1.10"] = Mac;
        await ScanAsync("192.168.1.10");
        var result = Assert.Single(_results);
        Assert.Equal(HostStatus.Reachable, result.Status);
        Assert.Equal([DetectionMethod.Arp], result.DetectedBy);
        Assert.Null(result.Milliseconds);
    }

    [Fact]
    public async Task Every_address_is_reported_once()
    {
        _lan.AddHost("192.168.1.7");
        await ScanAsync("192.168.1.0/24, 192.168.1.20");
        Assert.Equal(254, _results.Count);
        Assert.Equal(254, _results.Select(r => r.Address).Distinct().Count());
        Assert.Equal("192.168.1.7", Assert.Single(_results, r => r.Status == HostStatus.Reachable).Address);
    }

    [Fact]
    public async Task Everything_is_sent_from_the_chosen_address()
    {
        _lan.AddHost("192.168.1.10");
        await ScanAsync("192.168.1.9 - 192.168.1.11");
        Assert.All(_lan.Sources, s => Assert.Equal(Own, s));
        Assert.Equal(("192.168.1.1", Own), (_lan.Questions.Single().Server, _lan.Questions.Single().Source));
    }

    /// <summary>Otherwise the MAC address of the router would be assigned to the remote device.</summary>
    [Fact]
    public async Task Arp_is_not_used_beyond_the_subnet()
    {
        _lan.AddHost("10.0.0.10");
        _lan.Macs["10.0.0.10"] = Mac;
        _lan.Neighbors.Add(new("10.0.0.10", Mac, _adapter.Name, NeighborState.Reachable, false));
        await ScanAsync("10.0.0.10");
        Assert.Empty(_lan.ArpTargets);
        Assert.Null(Assert.Single(_results).MacAddress);
    }

    [Fact]
    public async Task An_answer_from_somebody_else_is_no_detection()
    {
        _lan.Pings["192.168.1.255"] = new(PingStatus.Success, IPAddress.Parse("192.168.1.20"), 1);
        _lan.Macs["192.168.1.255"] = "FF-FF-FF-FF-FF-FF";
        _lan.Pings["192.168.1.30"] = new(PingStatus.Unreachable, IPAddress.Parse("192.168.1.1"), 1);
        await ScanAsync("192.168.1.255, 192.168.1.30");
        Assert.All(_results, r => Assert.Equal((HostStatus.NoAnswer, null, null), (r.Status, r.MacAddress, r.Milliseconds)));
    }

    [Theory]
    [InlineData("192.168.1.10", true, true, PingStatus.TimedOut, HostStatus.NoAnswer)]
    [InlineData("192.168.1.10", true, true, PingStatus.Failed, HostStatus.Failed)]
    [InlineData("10.0.0.10", false, true, PingStatus.Success, HostStatus.NotChecked)]
    [InlineData("192.168.1.10", false, true, PingStatus.Success, HostStatus.NoAnswer)]
    [InlineData("192.168.1.10", false, false, PingStatus.Success, HostStatus.NotChecked)]
    public async Task Classifies_addresses_without_an_answer(string address, bool ping, bool arp, PingStatus reply, HostStatus expected)
    {
        _lan.Pings[address] = new(reply, IPAddress.Parse(address), 1);
        await ScanAsync(address, new ScanOptions { UsesPing = ping, UsesArp = arp });
        Assert.Equal(expected, Assert.Single(_results).Status);
    }

    [Fact]
    public async Task Ping_is_repeated_only_until_there_is_an_answer()
    {
        _lan.AddHost("192.168.1.10");
        await ScanAsync("192.168.1.10 - 192.168.1.11", new ScanOptions { PingAttempts = 3 });
        Assert.Single(_lan.PingTargets, "192.168.1.10");
        Assert.Equal(3, _lan.PingTargets.Count(t => t == "192.168.1.11"));
    }

    [Fact]
    public async Task A_missing_mac_address_is_taken_from_the_neighbor_table_of_the_same_interface()
    {
        _lan.AddHost("192.168.1.10");
        _lan.AddHost("192.168.1.11");
        _lan.AddHost("192.168.1.12");
        _lan.Neighbors.Add(new("192.168.1.10", Mac, _adapter.Name, NeighborState.Stale, false));
        _lan.Neighbors.Add(new("192.168.1.11", Mac, "Other", NeighborState.Reachable, false));
        _lan.Neighbors.Add(new("192.168.1.12", "00-00-00-00-00-00", _adapter.Name, NeighborState.Unreachable, false));
        _lan.Neighbors.Add(new("192.168.1.13", Mac, _adapter.Name, NeighborState.Stale, false));
        await ScanAsync("192.168.1.10 - 192.168.1.13");
        Assert.Equal("192.168.1.10", Assert.Single(_results, r => r.MacAddress == Mac).Address);
        Assert.Equal(HostStatus.NoAnswer, _results.Single(r => r.Address == "192.168.1.13").Status);
    }

    [Fact]
    public async Task Names_are_asked_for_only_if_something_was_found()
    {
        await ScanAsync("192.168.1.10");
        Assert.Empty(_lan.Questions);

        _lan.Names["10.1.168.192.in-addr.arpa"] = "old.example";
        await ScanAsync("192.168.1.10", new ScanOptions { UsesPing = false, UsesArp = false });
        Assert.Equal((HostStatus.NotChecked, "old.example"), (_results.Last().Status, _results.Last().FullName));
    }

    [Theory]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(IOException))]
    public async Task A_failing_dns_server_does_not_affect_the_rest(Type error)
    {
        _lan.AddHost("192.168.1.10");
        _lan.DnsError = (Exception)Activator.CreateInstance(error)!;
        Assert.Equal(ScanEnd.Completed, await ScanAsync("192.168.1.10"));
        Assert.Equal((HostStatus.Reachable, null), (_results.Single().Status, _results.Single().FullName));
    }

    [Theory]
    [InlineData("", "fd00::53,192.168.1.1", "192.168.1.1")]
    [InlineData("", "fd00::53", "fd00::53")]
    [InlineData("", "", null)]
    [InlineData(" 9.9.9.9 ", "192.168.1.1", "9.9.9.9")]
    [InlineData("nonsense", "192.168.1.1", null)]
    public void Chooses_the_dns_server(string custom, string servers, string? expected) =>
        Assert.Equal(
            expected,
            NetworkScanner.GetDnsServer(
                _adapter with { DnsServers = servers.Split(',', StringSplitOptions.RemoveEmptyEntries) }, new ScanOptions { DnsServer = custom })?.ToString());

    [Fact]
    public async Task The_number_of_simultaneous_checks_is_limited()
    {
        _lan.Wait = token => Task.Delay(5, token);
        await ScanAsync("192.168.1.0/24", new ScanOptions { Parallelism = 8, PingAttempts = 1, AddressesPerSecond = 1000 });
        Assert.InRange(_lan.MaxRunning, 2, 8);
    }

    [Fact]
    public async Task The_rate_is_limited()
    {
        var elapsed = Stopwatch.StartNew();
        await ScanAsync("192.168.1.1 - 192.168.1.21", new ScanOptions { AddressesPerSecond = 50 });

        // 20 intervals of 20 ms; timers can fire marginally early.
        Assert.True(elapsed.ElapsedMilliseconds >= 380, $"{elapsed.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Can_be_cancelled_while_waiting_for_answers()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        _lan.Wait = token => Task.Delay(Timeout.Infinite, token);
        var scan = ScanAsync("192.168.1.0/24", token: stop.Token);
        await WaitUntilAsync(() => !_lan.PingTargets.IsEmpty);
        await stop.CancelAsync();
        Assert.Equal(ScanEnd.Cancelled, await scan.WaitAsync(TimeSpan.FromSeconds(5), Cancel));
        Assert.False(_monitor.HasSubscribers);
    }

    [Theory]
    [InlineData("disconnected")]
    [InlineData("other address")]
    [InlineData("other prefix")]
    [InlineData("removed")]
    public async Task Ends_when_the_interface_changes(string change)
    {
        _lan.Wait = token => Task.Delay(Timeout.Infinite, token);
        var scan = ScanAsync("192.168.1.0/24");
        await WaitUntilAsync(() => !_lan.PingTargets.IsEmpty);
        _monitor.Change(_adapter with { MacAddress = "irrelevant" });
        Assert.False(scan.IsCompleted);

        _monitor.Change(change switch
        {
            "disconnected" => [_adapter with { Status = AdapterStatus.Disconnected }],
            "other address" => [_adapter with { Ipv4Addresses = [new("192.168.1.6", 24, AddressOrigin.Dhcp, AddressState.Active)] }],
            "other prefix" => [_adapter with { Ipv4Addresses = [new(Own, 25, AddressOrigin.Dhcp, AddressState.Active)] }],
            _ => [],
        });
        Assert.Equal(ScanEnd.InterfaceChanged, await scan.WaitAsync(TimeSpan.FromSeconds(5), Cancel));
    }

    [Fact]
    public async Task Does_not_send_anything_through_a_disabled_interface()
    {
        _monitor.Change(_adapter with { Status = AdapterStatus.Disabled });
        Assert.Equal(ScanEnd.InterfaceChanged, await ScanAsync("192.168.1.0/24"));
        Assert.Empty(_lan.PingTargets);
        Assert.Empty(_lan.ArpTargets);
    }

    [Fact]
    public void Options_from_a_file_are_limited()
    {
        var settings = new ScannerSettings { Options = new ScanOptions { Parallelism = 100_000, PingAttempts = 0, AddressesPerSecond = 0, PingTimeoutMilliseconds = -1 }, MaxAddresses = int.MaxValue }.Sanitize();
        Assert.Equal((ScanOptions.MaxParallelism, 1, 1, 100), (settings.Options.Parallelism, settings.Options.PingAttempts, settings.Options.AddressesPerSecond, settings.Options.PingTimeoutMilliseconds));
        Assert.Equal(ScannerSettings.AbsoluteMaxAddresses, settings.MaxAddresses);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        while (!condition())
        {
            await Task.Delay(5, Cancel);
        }
    }

    private Task<ScanEnd> ScanAsync(string ranges, ScanOptions? options = null, CancellationToken? token = null)
    {
        Assert.True(ScanRanges.TryParse(ranges, out var parsed, out _));
        return new NetworkScanner(_lan, _lan, _lan, _lan, _monitor, TimeProvider.System).RunAsync(
            new ScanRequest(_adapter.Id, new AddressEntry(Own, 24), parsed, options ?? new ScanOptions { AddressesPerSecond = 1000 }), _results.Enqueue, token ?? Cancel);
    }
}
