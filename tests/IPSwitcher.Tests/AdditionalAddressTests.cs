using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class AdditionalAddressTests
{
    private static readonly AddressEntry _extra = new("192.168.1.10", 24);

    private readonly FakeNetwork _network = new();

    [Fact]
    public async Task Adding_keeps_dhcp_lease_gateway_and_dns()
    {
        _network.Adapter = _network.Adapter with { Ipv4Addresses = [FakeNetwork.Lease] };
        var result = await ApplyAsync(InterfaceTarget.AddAddressesOf(TestData.Profile()));

        Assert.True(result.IsSuccess);
        Assert.Equal([new AddAddressStep(_extra)], _network.Executed);
        Assert.True(_network.Adapter.Configuration!.Ipv4.DhcpEnabled);
        Assert.Contains(FakeNetwork.Lease, _network.Adapter.Ipv4Addresses);
    }

    /// <summary>This is what the official cmdlets do, and what must never go unnoticed.</summary>
    [Fact]
    public async Task Fails_and_restores_if_windows_switches_dhcp_off()
    {
        _network.AddingDisablesDhcp = true;
        var result = await ApplyAsync(InterfaceTarget.AddAddressesOf(TestData.Profile()));

        Assert.False(result.IsSuccess);
        Assert.True(_network.Adapter.Configuration!.Ipv4.DhcpEnabled);
        Assert.Empty(_network.Adapter.Configuration.Ipv4.StaticAddresses);
    }

    [Fact]
    public async Task Adding_and_removing_leaves_a_static_configuration_as_it_was()
    {
        var before = TestData.StaticSnapshot();
        _network.Adapter = TestData.Adapter(before);
        Assert.True((await ApplyAsync(InterfaceTarget.AddAddressesOf(TestData.Profile()))).IsSuccess);
        Assert.Equal([.. before.Ipv4.StaticAddresses, _extra], _network.Adapter.Configuration!.Ipv4.StaticAddresses);

        Assert.True((await ApplyAsync(InterfaceTarget.RemoveAddressesOf(TestData.Profile()))).IsSuccess);
        Assert.Equivalent(before, _network.Adapter.Configuration, strict: true);
    }

    [Fact]
    public void Removing_touches_only_exact_matches()
    {
        var target = new InterfaceTarget { RemovedAddresses = [new("192.168.10.50", 16), new("10.9.9.9", 24)] };
        Assert.Empty(ConfigurationPlanner.Plan(TestData.StaticSnapshot(), target));
    }

    [Fact]
    public void An_address_that_already_exists_is_left_alone()
    {
        var target = new InterfaceTarget { AddedAddresses = [new("192.168.10.50", 16)] };
        Assert.Empty(ConfigurationPlanner.Plan(TestData.StaticSnapshot(), target));
    }

    [Fact]
    public void Ipv6_addresses_do_not_affect_ipv4()
    {
        var target = new InterfaceTarget { AddedAddresses = [new("2001:db8::10", 64)] }.Resolve(TestData.StaticSnapshot());
        Assert.Equal((Ipv4Mode.Unchanged, Ipv6Mode.Static), (target.Ipv4Mode, target.Ipv6Mode));
    }

    private Task<OperationResult> ApplyAsync(InterfaceTarget target) =>
        new ConfigurationExecutor(_network, _network, new ExecutorTimings { Settle = TimeSpan.Zero, MaxPasses = 3, LeaseCheckAttempts = 1 })
            .ApplyAsync(TestData.AdapterId, target, _ => Task.FromResult(true));
}
