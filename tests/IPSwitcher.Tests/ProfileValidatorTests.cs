using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class ProfileValidatorTests
{
    [Fact]
    public void Accepts_a_complete_profile() => Assert.Empty(ProfileValidator.Validate(TestData.Profile()));

    [Fact]
    public void Accepts_dhcp_with_manual_dns() =>
        Assert.Empty(ProfileValidator.ValidateSettings(
            new Ipv4Settings { Mode = Ipv4Mode.Dhcp },
            new DnsSettings { Mode = DnsMode.Manual, Servers = ["1.1.1.1", "2606:4700:4700::1111", "127.0.0.1"] }));

    [Theory]
    [InlineData("", 24, ValidationCode.InvalidAddress)]
    [InlineData("192.168.1", 24, ValidationCode.InvalidAddress)]
    [InlineData("127.0.0.1", 8, ValidationCode.AddressNotAssignable)]
    [InlineData("224.0.0.5", 24, ValidationCode.AddressNotAssignable)]
    [InlineData("0.0.0.1", 24, ValidationCode.AddressNotAssignable)]
    [InlineData("192.168.1.10", 0, ValidationCode.InvalidPrefixLength)]
    [InlineData("192.168.1.10", 33, ValidationCode.InvalidPrefixLength)]
    [InlineData("192.168.1.10", -1, ValidationCode.InvalidPrefixLength)]
    [InlineData("192.168.1.0", 24, ValidationCode.AddressIsNetworkAddress)]
    [InlineData("192.168.1.255", 24, ValidationCode.AddressIsBroadcastAddress)]
    public void Reports_invalid_addresses(string address, int prefix, ValidationCode expected)
    {
        var issue = Assert.Single(Validate(new Ipv4Settings { Mode = Ipv4Mode.Static, Addresses = [new(address, prefix)] }));
        Assert.Equal((expected, ValidationField.Addresses, 0), (issue.Code, issue.Field, issue.Index));
    }

    [Theory]
    [InlineData("192.168.1.0", 31)]
    [InlineData("192.168.1.1", 31)]
    [InlineData("192.168.1.0", 32)]
    [InlineData("192.168.1.255", 16)]
    public void Accepts_edge_addresses_where_they_are_usable(string address, int prefix) =>
        Assert.Empty(Validate(new Ipv4Settings { Mode = Ipv4Mode.Static, Addresses = [new(address, prefix)] }));

    [Fact]
    public void Reports_the_position_of_duplicates()
    {
        var issue = Assert.Single(Validate(new Ipv4Settings
        {
            Mode = Ipv4Mode.Static,
            Addresses = [new("10.0.0.1", 24), new("10.0.0.2", 24), new("10.0.0.1", 16)],
        }));
        Assert.Equal((ValidationCode.DuplicateAddress, 2), (issue.Code, issue.Index));
    }

    [Theory]
    [InlineData("nonsense", ValidationCode.InvalidGateway, ValidationSeverity.Error)]
    [InlineData("0.0.0.0", ValidationCode.InvalidGateway, ValidationSeverity.Error)]
    [InlineData("192.168.1.10", ValidationCode.GatewayEqualsAddress, ValidationSeverity.Error)]
    [InlineData("10.0.0.1", ValidationCode.GatewayOutsideSubnets, ValidationSeverity.Warning)]
    public void Checks_the_gateway(string gateway, ValidationCode expected, ValidationSeverity severity)
    {
        var issue = Assert.Single(Validate(new Ipv4Settings { Mode = Ipv4Mode.Static, Addresses = [new("192.168.1.10", 24)], Gateway = gateway }));
        Assert.Equal((expected, severity), (issue.Code, issue.Severity));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000)]
    public void Requires_a_valid_manual_interface_metric(int? metric) =>
        Assert.Equal(
            ValidationCode.InvalidMetric,
            Assert.Single(Validate(new Ipv4Settings { Mode = Ipv4Mode.Dhcp, InterfaceMetric = new(MetricMode.Manual, metric) })).Code);

    [Fact]
    public void Static_mode_requires_an_address() =>
        Assert.Equal(ValidationCode.AddressRequired, Assert.Single(Validate(new Ipv4Settings { Mode = Ipv4Mode.Static })).Code);

    [Fact]
    public void Checks_dns_servers()
    {
        var issues = ProfileValidator.ValidateSettings(
            new Ipv4Settings { Mode = Ipv4Mode.Dhcp },
            new DnsSettings { Mode = DnsMode.Manual, Servers = ["1.1.1.1", "1.1.1", "2001:db8::1", "2001:DB8:0::1", "ff02::1"] });
        Assert.Equal(
            [(ValidationCode.InvalidDnsServer, 1), (ValidationCode.DuplicateDnsServer, 3), (ValidationCode.InvalidDnsServer, 4)],
            issues.Select(i => (i.Code, i.Index!.Value)));
    }

    [Theory]
    [InlineData("customer.local", true)]
    [InlineData("_msdcs.müller-gmbh.de", true)]
    [InlineData("", true)]
    [InlineData("-bad.local", false)]
    [InlineData("double..dot", false)]
    [InlineData("with space", false)]
    [InlineData("a;b", false)]
    public void Checks_the_dns_suffix(string suffix, bool valid) =>
        Assert.Equal(valid, !ProfileValidator.ValidateSettings(new Ipv4Settings { Mode = Ipv4Mode.Dhcp }, new DnsSettings { Suffix = suffix }).HasErrors());

    [Fact]
    public void Warns_if_nothing_is_configured()
    {
        var issue = Assert.Single(ProfileValidator.Validate(new NetworkProfile { Name = "Empty" }));
        Assert.Equal((ValidationCode.NothingConfigured, ValidationSeverity.Warning), (issue.Code, issue.Severity));
    }

    [Fact]
    public void Requires_a_name_of_reasonable_length()
    {
        Assert.Equal(ValidationCode.NameRequired, Assert.Single(ProfileValidator.Validate(TestData.Profile(" "))).Code);
        Assert.Equal(ValidationCode.NameTooLong, Assert.Single(ProfileValidator.Validate(TestData.Profile(new string('x', 101)))).Code);
    }

    private static IReadOnlyList<ValidationIssue> Validate(Ipv4Settings settings) => ProfileValidator.ValidateSettings(settings, new DnsSettings());
}
