using System.Management;
using System.Text.Json;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Serialization;
using IPSwitcher.Infrastructure.Diagnostics;
using IPSwitcher.Infrastructure.Network;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.IntegrationTests;

/// <summary>Changes a real interface and restores it afterwards. Skipped unless <see cref="ChangeGuard"/> permits it.</summary>
[Collection(ChangeGuard.Collection)]
public sealed class WriterTests : IAsyncLifetime
{
    private static readonly InterfaceTarget _static = new()
    {
        Ipv4Mode = Ipv4Mode.Static,
        Addresses = [new("192.0.2.10", 24), new("198.51.100.10", 25)],
        Gateways = [new("192.0.2.1", 50)],
        Ipv6Mode = Ipv6Mode.Static,
        Ipv6Addresses = [new("2001:db8::10", 64), new("fe80::abcd", 64)],
        Ipv6Gateways = [new("fe80::1", 50)],
        InterfaceMetric = new(MetricMode.Manual, 42),
        DnsIpv4Servers = ["192.0.2.53", "192.0.2.54"],
        DnsIpv6Servers = ["2001:db8::53"],
        DnsSuffix = "ipswitcher.test",
        RegisterAddresses = false,
    };

    private readonly WindowsNetworkReader _reader = new(NullLogger<WindowsNetworkReader>.Instance, TimeProvider.System);
    private readonly WindowsNetworkWriter _writer = new();
    private Guid _id;
    private InterfaceSnapshot? _original;
    private bool _hasDhcpServer;

    public async ValueTask InitializeAsync()
    {
        _id = ChangeGuard.GetInterfaceOrSkip();
        var adapter = await _reader.GetAdapterAsync(_id);
        _original = adapter?.Configuration;
        _hasDhcpServer = adapter?.Ipv4Addresses.Any(a => a.Origin == AddressOrigin.Dhcp) == true;
        Assert.NotNull(_original);
    }

    public async ValueTask DisposeAsync()
    {
        if (_original is not null)
        {
            await ApplyAsync(InterfaceTarget.FromSnapshot(_original));
        }
    }

    [Fact]
    public async Task Switches_to_static_and_back()
    {
        await AssertAppliedAsync(_static);
        await AssertAppliedAsync(InterfaceTarget.FromSnapshot(_original!));
    }

    [Fact]
    public async Task Switches_between_static_dhcp_and_static()
    {
        await AssertAppliedAsync(_static);
        await AssertAppliedAsync(InterfaceTarget.Dhcp());
        await AssertAppliedAsync(_static);
    }

    [Fact]
    public async Task Gets_a_lease_after_returning_to_dhcp()
    {
        Assert.SkipUnless(_hasDhcpServer, "The interface had no DHCP lease to begin with.");
        await AssertAppliedAsync(_static);
        Assert.Empty((await ApplyAsync(InterfaceTarget.Dhcp())).Warnings);
        var adapter = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        Assert.Contains(adapter!.Ipv4Addresses, a => a.Origin == AddressOrigin.Dhcp);
        Assert.NotEmpty(adapter.Ipv4Gateways);
    }

    [Fact]
    public async Task Adds_and_removes_an_address_without_touching_dhcp()
    {
        Assert.SkipUnless(_hasDhcpServer, "The interface had no DHCP lease to begin with.");
        await AssertAppliedAsync(InterfaceTarget.Dhcp());
        var before = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        AddressEntry extra = new("192.0.2.77", 24);

        await AssertAppliedAsync(new InterfaceTarget { AddedAddresses = [extra, new("2001:db8::77", 64)] });
        var during = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        Assert.True(during!.Configuration!.Ipv4.DhcpEnabled);
        Assert.Contains(extra, during.Configuration.Ipv4.StaticAddresses);
        Assert.Equal(before!.Ipv4Gateways, during.Ipv4Gateways);
        Assert.Contains(before.Ipv4Addresses.Single(a => a.Origin == AddressOrigin.Dhcp), during.Ipv4Addresses);

        await AssertAppliedAsync(new InterfaceTarget { RemovedAddresses = [extra, new("2001:db8::77", 64)] });
        var after = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        Assert.Equal(before.Ipv4Addresses, after!.Ipv4Addresses);
        Assert.Empty(after.Configuration!.Ipv6!.StaticAddresses);
    }

    [Fact]
    public async Task An_additional_address_does_not_affect_a_static_configuration()
    {
        await AssertAppliedAsync(_static);
        await AssertAppliedAsync(new InterfaceTarget { AddedAddresses = [new("203.0.113.9", 28)] });
        await AssertAppliedAsync(new InterfaceTarget { RemovedAddresses = [new("203.0.113.9", 28)] });
        await AssertStateAsync(_static);
    }

    [Fact]
    public async Task Pins_the_current_lease_as_a_static_address()
    {
        Assert.SkipUnless(_hasDhcpServer, "The interface had no DHCP lease to begin with.");
        await AssertAppliedAsync(InterfaceTarget.Dhcp());
        var adapter = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        var lease = adapter!.Ipv4Addresses.First(a => a.Origin == AddressOrigin.Dhcp);
        await AssertAppliedAsync(new InterfaceTarget
        {
            Ipv4Mode = Ipv4Mode.Static,
            Addresses = [new(lease.Address, lease.PrefixLength)],
            Gateways = [.. adapter.Ipv4Gateways.Select(g => new GatewayEntry(g))],
        });
    }

    [Fact]
    public async Task Dns_only_does_not_touch_the_addresses()
    {
        await AssertAppliedAsync(new InterfaceTarget { DnsIpv4Servers = ["192.0.2.53"] });
        var current = (await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken))!.Configuration!;
        Assert.Equivalent(_original!.Ipv4, current.Ipv4, strict: true);
        Assert.Equal(_original.Dns.StaticIpv6Servers, current.Dns.StaticIpv6Servers);
    }

    [Fact]
    public async Task Other_adapters_stay_unchanged()
    {
        var before = await DescribeOthersAsync();
        await AssertAppliedAsync(_static);
        Assert.Equal(before, await DescribeOthersAsync());
    }

    [Fact]
    public async Task Static_routes_survive_a_switch()
    {
        await AssertAppliedAsync(_static);
        var route = new StaticRoute("203.0.113.0/24", "192.0.2.254", 7);
        await _writer.ExecuteAsync(_id, new AddRouteStep(route));
        await AssertAppliedAsync(_static with { Addresses = [new("192.0.2.11", 24)] });
        Assert.Contains(route, (await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken))!.Configuration!.StaticRoutes);
    }

    [Fact]
    public async Task Adds_changes_and_removes_routes()
    {
        StaticRoute persistent = new("203.0.113.0/24", "192.0.2.254", 7);
        StaticRoute temporary = new("198.18.0.0/15", "192.0.2.253", 8) { Persistent = false };
        StaticRoute ipv6 = new("2001:db8:1::/48", "fe80::1", 9);
        await AssertAppliedAsync(_static with { Routes = [persistent, temporary, ipv6] });
        var current = await GetConfigurationAsync();
        Assert.Contains(persistent, current.StaticRoutes);
        Assert.Contains(ipv6, current.StaticRoutes);
        Assert.Contains(temporary, current.TemporaryRoutes);

        var changed = persistent with { Metric = 70 };
        await AssertAppliedAsync(_static with { Routes = [changed], RemovedRoutes = [persistent, temporary, ipv6] });
        current = await GetConfigurationAsync();
        Assert.Equal([changed], current.StaticRoutes);
        Assert.DoesNotContain(current.TemporaryRoutes, temporary.HasSamePath);

        await AssertAppliedAsync(InterfaceTarget.Dhcp() with { RemovedRoutes = [changed] });
        Assert.Empty((await GetConfigurationAsync()).StaticRoutes);
    }

    /// <summary>Such entries exist while the cable is unplugged, for example.</summary>
    [Fact]
    public async Task Removes_a_route_that_is_only_stored()
    {
        await AssertAppliedAsync(_static);
        StaticRoute route = new("203.0.113.0/24", "192.0.2.254", 7);
        await _writer.ExecuteAsync(_id, new AddRouteStep(route));
        using (var active = CimAccess.Connect().Enumerate(CimAccess.RouteClass).Single(r => r.GetString("DestinationPrefix") == route.DestinationPrefix))
        {
            active.Delete(new DeleteOptions { Context = new() { { "PolicyStore", "ActiveStore" } } });
        }

        Assert.DoesNotContain(await new NetworkTables().GetRoutesAsync(), r => r.Destination == route.DestinationPrefix);
        Assert.Contains(route, (await GetConfigurationAsync()).StaticRoutes);
        await _writer.ExecuteAsync(_id, new RemoveRouteStep(route));
        Assert.DoesNotContain(route, (await GetConfigurationAsync()).StaticRoutes);
    }

    [Fact]
    public async Task Renews_the_lease()
    {
        Assert.SkipUnless(_hasDhcpServer, "The interface had no DHCP lease to begin with.");
        await AssertAppliedAsync(InterfaceTarget.Dhcp());
        await _writer.RenewDhcpLeaseAsync(_id);
        await WaitForAsync(a => a.Ipv4Addresses.Any(i => i.Origin == AddressOrigin.Dhcp));
    }

    [Fact]
    public async Task Flushes_the_dns_cache() => await new DnsClient().FlushCacheAsync();

    [Fact]
    public async Task Renames_and_toggles_the_adapter()
    {
        var name = _original!.Interface.Name;
        await _writer.RenameAdapterAsync(_id, "IPSwitcher test");
        Assert.Equal("IPSwitcher test", (await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken))!.Name);
        await _writer.RenameAdapterAsync(_id, name);

        await _writer.SetAdapterEnabledAsync(_id, false);
        await WaitForAsync(a => a.Status == AdapterStatus.Disabled);
        await _writer.SetAdapterEnabledAsync(_id, true);
        await WaitForAsync(a => a.Configuration is not null);
    }

    private async Task WaitForAsync(Func<NetworkAdapterInfo, bool> condition)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (await _reader.GetAdapterAsync(_id) is { } adapter && condition(adapter))
            {
                return;
            }

            await Task.Delay(500);
        }

        Assert.Fail("The adapter did not reach the expected state.");
    }

    private async Task AssertAppliedAsync(InterfaceTarget target)
    {
        var result = await ApplyAsync(target);
        Assert.True(result.IsSuccess, $"{result.Status} {result.Error} {result.ErrorDetail}\n{string.Join('\n', result.Log)}");
        await AssertStateAsync(target);
    }

    private async Task<InterfaceSnapshot> GetConfigurationAsync() =>
        (await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken))!.Configuration!;

    private async Task AssertStateAsync(InterfaceTarget target)
    {
        var adapter = await _reader.GetAdapterAsync(_id, TestContext.Current.CancellationToken);
        Assert.Empty(ConfigurationPlanner.Plan(adapter!.Configuration!, target));
    }

    private Task<OperationResult> ApplyAsync(InterfaceTarget target) =>
        new ConfigurationExecutor(_reader, _writer).ApplyAsync(_id, target, _ => Task.FromResult(true));

    private async Task<string> DescribeOthersAsync()
    {
        var adapters = await _reader.GetAdaptersAsync(TestContext.Current.CancellationToken);
        return JsonSerializer.Serialize(
            adapters.Where(a => a.Id != _id).Select(a => a.Configuration is { } c ? c with { CapturedAt = default } : null), JsonDefaults.Storage);
    }
}
