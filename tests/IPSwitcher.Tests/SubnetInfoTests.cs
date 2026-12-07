using IPSwitcher.Core.Net;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Tests;

public class SubnetInfoTests
{
    [Theory]
    [InlineData("192.168.1.130", "25", "192.168.1.128", "192.168.1.255", "255.255.255.128", "192.168.1.129", "192.168.1.254", 126, 128)]
    [InlineData("10.1.2.3", "255.0.0.0", "10.0.0.0", "10.255.255.255", "255.0.0.0", "10.0.0.1", "10.255.255.254", 16777214, 16777216)]
    [InlineData("192.168.1.10/30", "8", "192.168.1.8", "192.168.1.11", "255.255.255.252", "192.168.1.9", "192.168.1.10", 2, 4)]
    [InlineData("192.168.1.11", "31", "192.168.1.10", null, "255.255.255.254", "192.168.1.10", "192.168.1.11", 2, 2)]
    [InlineData("192.168.1.11", "32", "192.168.1.11", null, "255.255.255.255", "192.168.1.11", "192.168.1.11", 1, 1)]
    [InlineData("1.2.3.4", "0", "0.0.0.0", "255.255.255.255", "0.0.0.0", "0.0.0.1", "255.255.255.254", 4294967294, 4294967296)]
    public void Calculates(
        string address, string prefix, string network, string? broadcast, string mask, string first, string last, long usable, long total)
    {
        Assert.True(SubnetInfo.TryCalculate(address, prefix, out var info, out _));
        Assert.Equal(
            (network, broadcast, mask, first, last, usable, total),
            (info!.Network, info.Broadcast, info.Mask, info.FirstHost, info.LastHost, info.UsableHosts, info.TotalAddresses));
    }

    [Theory]
    [InlineData("192.168.1", "24", ValidationCode.InvalidAddress)]
    [InlineData("1.2.3.4/24/8", "24", ValidationCode.InvalidAddress)]
    [InlineData("1.2.3.4", "33", ValidationCode.InvalidPrefixLength)]
    [InlineData("1.2.3.4/", "24", ValidationCode.InvalidPrefixLength)]
    public void Reports_mistakes(string address, string prefix, ValidationCode expected)
    {
        Assert.False(SubnetInfo.TryCalculate(address, prefix, out _, out var error));
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Wildcard_is_the_inverted_mask()
    {
        Assert.True(SubnetInfo.TryCalculate("10.0.0.0", "20", out var info, out _));
        Assert.Equal("0.0.15.255", info!.WildcardMask);
    }
}
