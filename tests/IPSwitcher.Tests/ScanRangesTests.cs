using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Tests;

public class ScanRangesTests
{
    [Theory]
    [InlineData("10.0.0.5", "10.0.0.5", 1)]
    [InlineData("10.0.0.5 - 10.0.0.9", "10.0.0.5 - 10.0.0.9", 5)]
    [InlineData("10.0.0.5-10.0.0.5", "10.0.0.5", 1)]
    [InlineData("192.168.1.0/24", "192.168.1.1 - 192.168.1.254", 254)]
    [InlineData("192.168.1.77/24", "192.168.1.1 - 192.168.1.254", 254)]
    [InlineData("192.168.1.4/30", "192.168.1.5 - 192.168.1.6", 2)]
    [InlineData("192.168.1.4/31", "192.168.1.4 - 192.168.1.5", 2)]
    [InlineData("192.168.1.4/32", "192.168.1.4", 1)]
    [InlineData("10.1.0.0/16", "10.1.0.1 - 10.1.255.254", 65534)]
    [InlineData("10.0.0.9; 10.0.0.1 - 10.0.0.3,\r\n10.0.0.2 - 10.0.0.5 , 10.0.0.9", "10.0.0.1 - 10.0.0.5|10.0.0.9", 6)]
    [InlineData("10.0.0.1 - 10.0.0.3, 10.0.0.4 - 10.0.0.6", "10.0.0.1 - 10.0.0.6", 6)]
    [InlineData("10.0.0.0/24, 10.0.0.0/23", "10.0.0.1 - 10.0.1.254", 510)]
    [InlineData("10.0.0.1 - 10.0.0.9, 10.0.0.2", "10.0.0.1 - 10.0.0.9", 9)]
    public void Reads_and_merges_ranges(string text, string expected, long count)
    {
        Assert.True(ScanRanges.TryParse(text, out var ranges, out _));
        Assert.Equal(expected, string.Join('|', ranges));
        Assert.Equal(count, ScanRanges.Count(ranges));
        Assert.Equal(count, ScanRanges.Enumerate(ranges).Distinct().LongCount());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(" ; ", "")]
    [InlineData(null, "")]
    [InlineData("10.0.0.1, 10.0.0", "10.0.0")]
    [InlineData("10.0.0.9 - 10.0.0.1", "10.0.0.9 - 10.0.0.1")]
    [InlineData("10.0.0.1 - 10.0.0.2 - 10.0.0.3", "10.0.0.1 - 10.0.0.2 - 10.0.0.3")]
    [InlineData("10.0.0.0/33", "10.0.0.0/33")]
    [InlineData("10.0.0.0/", "10.0.0.0/")]
    [InlineData("10.0.0.0/24 - 10.0.1.0", "10.0.0.0/24 - 10.0.1.0")]
    [InlineData("010.0.0.1", "010.0.0.1")]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("224.0.0.0/24", "224.0.0.0/24")]
    [InlineData("0.0.0.0/0", "0.0.0.0/0")]
    [InlineData("fe80::1", "fe80::1")]
    public void Rejects_invalid_input(string? text, string invalidPart)
    {
        Assert.False(ScanRanges.TryParse(text, out _, out var part));
        Assert.Equal(invalidPart, part);
    }

    [Fact]
    public void The_highest_address_does_not_overflow()
    {
        var ranges = ScanRanges.Merge([new(uint.MaxValue, uint.MaxValue), new(uint.MaxValue - 1, uint.MaxValue)]);
        Assert.Equal(2, ScanRanges.Enumerate(ranges).Count());
    }
}
