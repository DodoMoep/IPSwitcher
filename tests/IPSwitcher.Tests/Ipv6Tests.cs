using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class Ipv6Tests
{
    private static readonly InterfaceSnapshot _automatic = TestData.DhcpSnapshot() with
    {
        Ipv6 = new Ipv6State
        {
            DhcpEnabled = true,
            Addresses = [new("fe80::1234%7", 64, AddressOrigin.LinkLocal), new("2001:db8:1::5", 64, AddressOrigin.RouterAdvertisement)],
            Gateways = [new("fe80::1", 256)],
            StaticGateways = [],
        },
    };

    [Theory]
    [InlineData("", 64, ValidationCode.InvalidIpv6Address)]
    [InlineData("192.168.1.1", 64, ValidationCode.InvalidIpv6Address)]
    [InlineData("2001:db8::10/64", 64, ValidationCode.InvalidIpv6Address)]
    [InlineData("fe80::10%12", 64, ValidationCode.InvalidIpv6Address)]
    [InlineData("::", 64, ValidationCode.AddressNotAssignable)]
    [InlineData("::1", 128, ValidationCode.AddressNotAssignable)]
    [InlineData("ff02::1", 64, ValidationCode.AddressNotAssignable)]
    [InlineData("::ffff:1.2.3.4", 64, ValidationCode.AddressNotAssignable)]
    [InlineData("2001:db8::10", 0, ValidationCode.InvalidIpv6PrefixLength)]
    [InlineData("2001:db8::10", 129, ValidationCode.InvalidIpv6PrefixLength)]
    public void Reports_invalid_addresses(string address, int prefix, ValidationCode expected) =>
        Assert.Equal(expected, Assert.Single(Validate([new(address, prefix)])).Code);

    [Fact]
    public void Recognizes_duplicates_in_different_notation() =>
        Assert.Equal(ValidationCode.DuplicateAddress, Assert.Single(Validate([new("2001:db8::10", 64), new("2001:0DB8:0::0010", 64)])).Code);

    [Theory]
    [InlineData("fe80::1", null)]
    [InlineData("2001:db8::1", null)]
    [InlineData("2001:db8:1::1", ValidationCode.GatewayOutsideSubnets)]
    [InlineData("2001:db8::10", ValidationCode.GatewayEqualsAddress)]
    [InlineData("10.0.0.1", ValidationCode.InvalidIpv6Gateway)]
    public void Checks_the_gateway(string gateway, ValidationCode? expected) =>
        Assert.Equal(expected, Validate([new("2001:db8::10", 64)], gateway).SingleOrDefault()?.Code);

    [Fact]
    public void Static_addresses_are_added_next_to_automatic_ones()
    {
        var profile = TestData.Profile() with
        {
            Ipv4 = new Ipv4Settings(),
            Dns = new DnsSettings(),
            Ipv6 = new Ipv6Settings { Mode = Ipv6Mode.Static, Addresses = [new("2001:0DB8::0010", 64)], Gateway = "FE80::1" },
        };
        Assert.Equal(
            [new AddAddressStep(new("2001:db8::10", 64)), new AddGatewayStep(new("fe80::1"))],
            ConfigurationPlanner.Plan(_automatic, InterfaceTarget.FromProfile(profile)));
    }

    [Fact]
    public void Automatic_removes_only_manual_entries()
    {
        var current = _automatic with
        {
            Ipv6 = _automatic.Ipv6! with
            {
                Addresses = [.. _automatic.Ipv6.Addresses, new("2001:db8::10", 64, AddressOrigin.Manual)],
                StaticGateways = [new("fe80::99", 256)],
            },
        };
        Assert.Equal(
            [new RemoveGatewayStep(new("fe80::99", 256)), new RemoveAddressStep(new("2001:db8::10", 64))],
            ConfigurationPlanner.Plan(current, new InterfaceTarget { Ipv6Mode = Ipv6Mode.Automatic }));
    }

    [Fact]
    public void A_profile_with_only_ipv4_never_touches_ipv6()
    {
        var steps = ConfigurationPlanner.Plan(_automatic, InterfaceTarget.FromProfile(TestData.Profile()));
        Assert.DoesNotContain(steps, s => s is AddAddressStep { Address.IsIpv6: true } or RemoveAddressStep { Address.IsIpv6: true }
            or AddGatewayStep { Gateway.IsIpv6: true } or RemoveGatewayStep { Gateway.IsIpv6: true });
    }

    /// <summary>Phase 1 did not record which gateways were manual, so restoring must not guess.</summary>
    [Fact]
    public void An_old_backup_leaves_ipv6_unchanged()
    {
        var old = _automatic with { Ipv6 = _automatic.Ipv6! with { StaticGateways = null } };
        Assert.Equal(Ipv6Mode.Unchanged, InterfaceTarget.FromSnapshot(old).Ipv6Mode);
    }

    [Fact]
    public async Task Restores_ipv6_after_a_failure()
    {
        var network = new FakeNetwork { Adapter = TestData.Adapter(_automatic), Fails = step => step is AddGatewayStep { Gateway.IsIpv6: true } };
        var target = new InterfaceTarget { Ipv6Mode = Ipv6Mode.Static, Ipv6Addresses = [new("2001:db8::10", 64)], Ipv6Gateways = [new("fe80::1")] };
        var result = await new ConfigurationExecutor(network, network, new ExecutorTimings { Settle = TimeSpan.Zero })
            .ApplyAsync(TestData.AdapterId, target, _ => Task.FromResult(true));

        Assert.Equal(OperationStatus.FailedRolledBack, result.Status);
        Assert.Empty(network.Adapter.Configuration!.Ipv6!.StaticAddresses);
        Assert.Equal(2, network.Adapter.Configuration.Ipv6.Addresses.Count);
    }

    [Fact]
    public async Task Reports_an_address_conflict_on_the_network()
    {
        var network = new FakeNetwork { Adapter = TestData.Adapter(_automatic), NewAddressState = AddressState.Duplicate };
        var result = await new ConfigurationExecutor(network, network, new ExecutorTimings { Settle = TimeSpan.Zero })
            .ApplyAsync(TestData.AdapterId, new InterfaceTarget { Ipv6Mode = Ipv6Mode.Static, Ipv6Addresses = [new("2001:db8::10", 64)] }, _ => Task.FromResult(true));
        Assert.True(result.IsSuccess);
        Assert.Equal(new OperationWarning(OperationWarningCode.DuplicateAddress, "2001:db8::10"), Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task Is_rejected_if_ipv6_is_not_bound()
    {
        var network = new FakeNetwork();
        var result = await new ConfigurationExecutor(network, network)
            .ApplyAsync(TestData.AdapterId, new InterfaceTarget { Ipv6Mode = Ipv6Mode.Automatic }, _ => Task.FromResult(true));
        Assert.Equal((OperationStatus.FailedNothingChanged, OperationErrorCode.Ipv6Unavailable), (result.Status, result.Error));
    }

    private static IReadOnlyList<ValidationIssue> Validate(IReadOnlyList<AddressEntry> addresses, string? gateway = null) =>
        ProfileValidator.ValidateSettings(
            new Ipv4Settings(), new DnsSettings(), new Ipv6Settings { Mode = Ipv6Mode.Static, Addresses = addresses, Gateway = gateway });
}
