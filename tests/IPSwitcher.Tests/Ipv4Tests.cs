using IPSwitcher.Core.Net;

namespace IPSwitcher.Tests;

public class Ipv4Tests
{
    [Theory]
    [InlineData("0.0.0.0", 0u)]
    [InlineData("192.168.1.10", 0xC0A8010Au)]
    [InlineData("255.255.255.255", uint.MaxValue)]
    public void Parses_and_formats_valid_addresses(string text, uint expected)
    {
        Assert.True(Ipv4.TryParse(text, out var address));
        Assert.Equal(expected, address);
        Assert.Equal(text, Ipv4.Format(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("10")]
    [InlineData("10.1")]
    [InlineData("1.2.3")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.3.256")]
    [InlineData("1.2.3.-4")]
    [InlineData("1.2.3.+4")]
    [InlineData("1.2..4")]
    [InlineData("192.168.001.010")]
    [InlineData("0x7f.0.0.1")]
    [InlineData(" 1.2.3.4")]
    [InlineData("1.2.3.4/24")]
    [InlineData("::1")]
    public void Rejects_everything_but_dotted_quads(string? text) => Assert.False(Ipv4.TryParse(text, out _));

    [Theory]
    [InlineData("24", 24)]
    [InlineData("/24", 24)]
    [InlineData(" 8 ", 8)]
    [InlineData("255.255.255.0", 24)]
    [InlineData("255.255.255.252", 30)]
    [InlineData("255.255.255.255", 32)]
    [InlineData("0.0.0.0", 0)]
    public void Parses_prefix_and_mask(string text, int expected)
    {
        Assert.True(Ipv4.TryParsePrefix(text, out var prefix));
        Assert.Equal(expected, prefix);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("33")]
    [InlineData("-1")]
    [InlineData("255.0.255.0")]
    [InlineData("0.255.255.255")]
    [InlineData("abc")]
    public void Rejects_invalid_prefix_and_mask(string text) => Assert.False(Ipv4.TryParsePrefix(text, out _));

    [Fact]
    public void Mask_and_prefix_are_inverse_for_every_length()
    {
        for (var prefix = 0; prefix <= 32; prefix++)
        {
            Assert.True(Ipv4.TryParsePrefix(Ipv4.FormatMask(prefix), out var parsed));
            Assert.Equal(prefix, parsed);
        }
    }

    [Theory]
    [InlineData("192.168.1.130", 25, "192.168.1.128", "192.168.1.255")]
    [InlineData("10.1.2.3", 8, "10.0.0.0", "10.255.255.255")]
    [InlineData("10.1.2.3", 32, "10.1.2.3", "10.1.2.3")]
    public void Calculates_network_and_broadcast(string text, int prefix, string network, string broadcast)
    {
        Assert.True(Ipv4.TryParse(text, out var address));
        Assert.Equal(network, Ipv4.Format(Ipv4.NetworkAddress(address, prefix)));
        Assert.Equal(broadcast, Ipv4.Format(Ipv4.BroadcastAddress(address, prefix)));
    }

    [Theory]
    [InlineData("1.1.1.1", "1.1.1.1", false)]
    [InlineData("2001:0DB8::0001", "2001:db8::1", true)]
    public void Normalizes_addresses_of_both_families(string text, string expected, bool expectedIpv6)
    {
        Assert.True(AnyIpAddress.TryNormalize(text, out var normalized, out var isIpv6));
        Assert.Equal(expected, normalized);
        Assert.Equal(expectedIpv6, isIpv6);
    }

    [Theory]
    [InlineData("[::1]:53")]
    [InlineData("1.1.1.1:53")]
    [InlineData("2001:db8::1::2")]
    [InlineData("2001:db8::1/64")]
    [InlineData("dns.example.com")]
    public void Rejects_endpoints_and_names(string text) => Assert.False(AnyIpAddress.TryNormalize(text, out _, out _));
}
