using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class ConfigurationPlannerTests
{
    [Fact]
    public void Switches_from_dhcp_to_static_in_a_safe_order() =>
        Assert.Equal(
            [
                new SetDhcpStep(false),
                new AddAddressStep(new("192.168.1.10", 24)),
                new AddGatewayStep(new("192.168.1.1")),
                new SetDnsServersStep(false, "192.168.1.1"),
            ],
            ConfigurationPlanner.Plan(TestData.DhcpSnapshot(), TestData.StaticTarget()));

    [Fact]
    public void Switches_from_static_to_dhcp() =>
        Assert.Equal(
            [
                new RemoveGatewayStep(new("192.168.10.1", 256)),
                new SetDhcpStep(true),
                new RemoveAddressStep(new("192.168.10.50", 24)),
                new RemoveAddressStep(new("172.16.0.5", 16)),
                new SetDnsServersStep(false, string.Empty),
            ],
            ConfigurationPlanner.Plan(TestData.StaticSnapshot(), InterfaceTarget.Dhcp()));

    [Fact]
    public void Keeps_addresses_that_are_already_correct()
    {
        var target = new InterfaceTarget
        {
            Ipv4Mode = Ipv4Mode.Static,
            Addresses = [new("172.16.0.5", 16), new("172.16.0.6", 16)],
            Gateways = [new("192.168.10.1")],
        };
        Assert.Equal(
            [new RemoveAddressStep(new("192.168.10.50", 24)), new AddAddressStep(new("172.16.0.6", 16))],
            ConfigurationPlanner.Plan(TestData.StaticSnapshot(), target));
    }

    [Fact]
    public void Replaces_an_address_whose_prefix_differs()
    {
        var target = InterfaceTarget.FromSnapshot(TestData.StaticSnapshot()) with { Addresses = [new("192.168.10.50", 16), new("172.16.0.5", 16)] };
        Assert.Equal(
            [new RemoveAddressStep(new("192.168.10.50", 24)), new AddAddressStep(new("192.168.10.50", 16))],
            ConfigurationPlanner.Plan(TestData.StaticSnapshot(), target));
    }

    [Fact]
    public void An_empty_target_changes_nothing() =>
        Assert.Empty(ConfigurationPlanner.Plan(TestData.StaticSnapshot(), new InterfaceTarget()));

    [Fact]
    public void Dns_only_leaves_addresses_alone() =>
        Assert.Equal(
            [new SetDnsServersStep(false, "9.9.9.9")],
            ConfigurationPlanner.Plan(TestData.StaticSnapshot(), new InterfaceTarget { DnsIpv4Servers = ["9.9.9.9"] }));

    [Fact]
    public void The_order_of_dns_servers_matters() =>
        Assert.Single(ConfigurationPlanner.Plan(TestData.StaticSnapshot(), new InterfaceTarget { DnsIpv4Servers = ["1.1.1.1", "192.168.10.1"] }));

    [Theory]
    [InlineData(null, 0)]
    [InlineData(256, 0)]
    [InlineData(10, 2)]
    public void Compares_the_gateway_metric_only_if_given(int? metric, int expectedSteps)
    {
        var target = InterfaceTarget.FromSnapshot(TestData.StaticSnapshot()) with { Gateways = [new("192.168.10.1", metric)] };
        Assert.Equal(expectedSteps, ConfigurationPlanner.Plan(TestData.StaticSnapshot(), target).Count);
    }

    [Fact]
    public void Sets_manual_and_automatic_metric()
    {
        Assert.Equal(
            [new SetInterfaceMetricStep(5)],
            ConfigurationPlanner.Plan(TestData.DhcpSnapshot(), new InterfaceTarget { InterfaceMetric = new(MetricMode.Manual, 5) }));
        Assert.Equal(
            [new SetInterfaceMetricStep(null)],
            ConfigurationPlanner.Plan(TestData.StaticSnapshot(), new InterfaceTarget { InterfaceMetric = new(MetricMode.Automatic) }));
    }

    [Fact]
    public void A_snapshot_is_its_own_target()
    {
        Assert.Empty(ConfigurationPlanner.Plan(TestData.StaticSnapshot(), InterfaceTarget.FromSnapshot(TestData.StaticSnapshot())));
        Assert.Empty(ConfigurationPlanner.Plan(TestData.DhcpSnapshot(), InterfaceTarget.FromSnapshot(TestData.DhcpSnapshot())));
    }

    [Fact]
    public void Manual_dns_leaves_the_other_family_unchanged()
    {
        var target = InterfaceTarget.FromSettings(new(), new DnsSettings { Mode = DnsMode.Manual, Servers = ["1.1.1.1"] });
        Assert.Equal(["1.1.1.1"], target.DnsIpv4Servers);
        Assert.Null(target.DnsIpv6Servers);
    }

    [Fact]
    public void Settings_of_an_inactive_mode_are_not_applied()
    {
        var settings = new Ipv4Settings { Mode = Ipv4Mode.Dhcp, Addresses = [new("10.0.0.1", 24)], Gateway = "10.0.0.2" };
        var target = InterfaceTarget.FromSettings(settings, new DnsSettings { Servers = ["1.1.1.1"] });
        Assert.Empty(target.Addresses);
        Assert.Empty(target.Gateways);
        Assert.Null(target.DnsIpv4Servers);
    }
}
