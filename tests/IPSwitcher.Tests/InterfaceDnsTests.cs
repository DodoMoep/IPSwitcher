using IPSwitcher.Infrastructure.Network;

namespace IPSwitcher.Tests;

public class InterfaceDnsTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("1.1.1.1", "1.1.1.1")]
    [InlineData("1.1.1.1,8.8.8.8", "1.1.1.1|8.8.8.8")]
    [InlineData("1.1.1.1 8.8.8.8", "1.1.1.1|8.8.8.8")]
    [InlineData("2001:DB8::1,2001:db8:0::1", "2001:db8::1")]
    public void Parses_the_server_list_of_windows(string? text, string expected) =>
        Assert.Equal(expected, string.Join('|', InterfaceDns.ParseServers(text)));
}
