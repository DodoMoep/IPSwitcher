using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Tests;

public class PortListTests
{
    [Theory]
    [InlineData("80", "80")]
    [InlineData("443,22, 80;80", "22, 80, 443")]
    [InlineData("22 80\r\n443", "22, 80, 443")]
    [InlineData("22,80,443,8000-8100", "22, 80, 443, 8000-8100")]
    [InlineData("8000 - 8002, 8002-8005", "8000-8005")]
    [InlineData("1-65535", "1-65535")]
    [InlineData("5060,5061", "5060, 5061")]
    [InlineData("7-7", "7")]
    public void Reads_and_formats(string text, string expected)
    {
        Assert.True(PortList.TryParse(text, out var ports, out _));
        Assert.Equal(expected, PortList.Format(ports));
        Assert.True(PortList.TryParse(expected, out var again, out _));
        Assert.Equal(ports, again);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData(" , ", "")]
    [InlineData("0", "0")]
    [InlineData("80, 65536", "65536")]
    [InlineData("99999999999", "99999999999")]
    [InlineData("80-70", "80-70")]
    [InlineData("1-2-3", "1-2-3")]
    [InlineData("-80", "-80")]
    [InlineData("80-", "80-")]
    [InlineData("http", "http")]
    [InlineData("+80", "+80")]
    public void Rejects_everything_else(string? text, string invalid)
    {
        Assert.False(PortList.TryParse(text, out var ports, out var part));
        Assert.Empty(ports);
        Assert.Equal(invalid, part);
    }
}
