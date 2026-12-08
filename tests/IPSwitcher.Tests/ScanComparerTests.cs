using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Tests;

public class ScanComparerTests
{
    private const string MacA = "00-11-22-00-00-0A";
    private const string MacB = "00-11-22-00-00-0B";

    [Fact]
    public void Finds_new_and_missing_devices()
    {
        var comparison = Compare([Device(1), Device(2), Silent(3)], [Device(1), Silent(2), Device(3)]);
        Assert.Equal([(DeviceChangeKind.New, "192.168.1.3"), (DeviceChangeKind.Missing, "192.168.1.2")], comparison.Changes.Select(c => (c.Kind, c.Device.Address)));
        Assert.Equal((1, 0, false, false), (comparison.Unchanged, comparison.Incomparable, comparison.HasDifferentMethods, comparison.HasDifferentRanges));
    }

    /// <summary>Who was not looked for cannot be missing.</summary>
    [Fact]
    public void Addresses_checked_only_once_are_not_compared()
    {
        var comparison = Compare([Device(1), Device(2)], [Device(2), Device(3)]);
        Assert.Empty(comparison.Changes);
        Assert.Equal((1, 2, true), (comparison.Unchanged, comparison.Incomparable, comparison.HasDifferentRanges));
    }

    [Fact]
    public void A_moved_device_is_recognized_by_its_mac_address()
    {
        var change = Assert.Single(Compare([Device(1, MacA), Silent(2)], [Silent(1), Device(2, MacA)]).Changes);
        Assert.Equal((DeviceChangeKind.Changed, true, false), (change.Kind, change.AddressChanged, change.MacChanged));
    }

    [Fact]
    public void Two_devices_can_swap_their_addresses()
    {
        var comparison = Compare([Device(1, MacA), Device(2, MacB)], [Device(1, MacB), Device(2, MacA)]);
        Assert.Equal(2, comparison.Changes.Count);
        Assert.All(comparison.Changes, c => Assert.True(c is { AddressChanged: true, MacChanged: false }));
    }

    [Fact]
    public void Another_device_at_the_same_address_is_a_changed_mac_address()
    {
        var change = Assert.Single(Compare([Device(1, MacA)], [Device(1, MacB)]).Changes);
        Assert.Equal((true, false), (change.MacChanged, change.AddressChanged));
        Assert.Empty(Compare([Device(1, MacA)], [Device(1)]).Changes);
    }

    [Fact]
    public void One_mac_address_for_many_devices_identifies_nothing()
    {
        var comparison = Compare([Device(1, MacA), Device(2, MacA), Silent(3)], [Device(1, MacA), Silent(2), Device(3, MacA)]);
        Assert.Equal([DeviceChangeKind.New, DeviceChangeKind.Missing], comparison.Changes.Select(c => c.Kind));
    }

    [Fact]
    public void Compares_only_ports_that_both_scans_checked()
    {
        var change = Assert.Single(Compare(
            [Device(1) with { Ports = new PortResults { Open = [22, 80, 443], Closed = "445", NoAnswer = "100-200" } }],
            [Device(1) with { Ports = new PortResults { Open = [22, 150, 445, 3389], NoAnswer = "80", NotChecked = "443" } }]).Changes);
        Assert.Equal([150, 445], change.OpenedPorts);
        Assert.Equal([80], change.ClosedPorts);
        Assert.Empty(Compare([Device(1) with { Ports = new PortResults { Open = [22] } }], [Device(1)]).Changes);
    }

    [Theory]
    [InlineData("a.example", "b.example", true)]
    [InlineData("a.example", "A.other", false)]
    [InlineData("a.example", null, false)]
    public void Compares_names(string before, string? after, bool isChange) =>
        Assert.Equal(isChange, Compare([Device(1) with { FullName = before }], [Device(1) with { FullName = after }]).Changes.Any(c => c.NameChanged));

    [Fact]
    public void Points_out_different_methods()
    {
        var before = ScanHistoryTests.Record(default, Device(1));
        var after = before with { Configuration = new() { Options = new() { UsesArp = false } } };
        Assert.True(ScanComparer.Compare(before, after).HasDifferentMethods);
        Assert.False(ScanComparer.Compare(before, before with { Configuration = new() { Options = new() { Parallelism = 1 } } }).HasDifferentMethods);
    }

    private static ScanComparison Compare(ScanResult[] before, ScanResult[] after) =>
        ScanComparer.Compare(ScanHistoryTests.Record(default, before), ScanHistoryTests.Record(default, after));

    private static ScanResult Device(int number, string? mac = null) => ScanHistoryTests.Found($"192.168.1.{number}") with { MacAddress = mac };

    private static ScanResult Silent(int number) => ScanHistoryTests.Silent($"192.168.1.{number}");
}
