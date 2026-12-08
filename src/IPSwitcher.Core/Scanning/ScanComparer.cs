namespace IPSwitcher.Core.Scanning;

public enum DeviceChangeKind
{
    New,
    Missing,
    Changed,
}

public sealed record DeviceChange(DeviceChangeKind Kind, ScanResult? Before, ScanResult? After)
{
    public bool AddressChanged { get; init; }

    public bool MacChanged { get; init; }

    public bool NameChanged { get; init; }

    public IReadOnlyList<int> OpenedPorts { get; init; } = [];

    /// <summary>Were open before and were checked again.</summary>
    public IReadOnlyList<int> ClosedPorts { get; init; } = [];

    public ScanResult Device => After ?? Before!;
}

/// <param name="Incomparable">Number of devices at addresses that only one of the two scans checked.</param>
/// <param name="HasDifferentMethods">A device can be missing only because it was looked for in another way.</param>
public sealed record ScanComparison(IReadOnlyList<DeviceChange> Changes, int Unchanged, int Incomparable, bool HasDifferentMethods, bool HasDifferentRanges);

public static class ScanComparer
{
    public static ScanComparison Compare(ScanRecord before, ScanRecord after)
    {
        var pairs = new List<(ScanResult Before, ScanResult After)>();
        var old = before.Results.Where(r => r.Status == HostStatus.Reachable).ToList();
        var current = after.Results.Where(r => r.Status == HostStatus.Reachable).ToList();

        // The most reliable match first: same address and no contradicting MAC address, then a moved device, and
        // finally an address that another device has taken over.
        Match((a, b) => a.Address == b.Address && (a.MacAddress is null || b.MacAddress is null || a.MacAddress == b.MacAddress));
        var ambiguous = Duplicates(before).Union(Duplicates(after)).ToHashSet();
        Match((a, b) => a.MacAddress is not null && a.MacAddress == b.MacAddress && !ambiguous.Contains(a.MacAddress));
        Match((a, b) => a.Address == b.Address);

        ScanRanges.TryParse(before.Checked, out var checkedBefore, out _);
        ScanRanges.TryParse(after.Checked, out var checkedAfter, out _);
        var missing = old.Where(d => ScanRanges.Contains(checkedAfter, d.Address)).ToList();
        var added = current.Where(d => ScanRanges.Contains(checkedBefore, d.Address)).ToList();
        var changed = pairs.Select(p => Compare(p.Before, p.After)).ToList();
        List<DeviceChange> changes =
        [
            .. added.Select(d => new DeviceChange(DeviceChangeKind.New, null, d)),
            .. missing.Select(d => new DeviceChange(DeviceChangeKind.Missing, d, null)),
            .. changed.OfType<DeviceChange>(),
        ];
        return new(
            [.. changes.OrderBy(c => c.Kind).ThenBy(c => ScanRanges.ToRange(c.Device.Address)?.First)],
            changed.Count(c => c is null),
            old.Count - missing.Count + current.Count - added.Count,
            GetMethods(before) != GetMethods(after),
            !checkedBefore.SequenceEqual(checkedAfter));

        void Match(Func<ScanResult, ScanResult, bool> isSame)
        {
            foreach (var device in old.ToList())
            {
                if (current.FirstOrDefault(c => isSame(device, c)) is { } match)
                {
                    pairs.Add((device, match));
                    old.Remove(device);
                    current.Remove(match);
                }
            }
        }
    }

    /// <summary>With proxy ARP, one MAC address belongs to many IP addresses and identifies nothing.</summary>
    private static IEnumerable<string> Duplicates(ScanRecord record) =>
        record.Results.Where(r => r.MacAddress is not null).GroupBy(r => r.MacAddress!).Where(g => g.Count() > 1).Select(g => g.Key);

    private static (bool Ping, bool Arp, bool Ports, bool NetBios, bool Mdns, bool Silent) GetMethods(ScanRecord record)
    {
        var options = record.Configuration.Options;
        return (options.UsesPing, options.UsesArp, options.ChecksPorts, options.UsesNetBios, options.UsesMdns, options.ChecksSilentAddresses);
    }

    /// <returns>Null if nothing has changed. What only one of the scans knows is no change.</returns>
    private static DeviceChange? Compare(ScanResult before, ScanResult after)
    {
        var (openBefore, checkedBefore) = GetPorts(before);
        var (openAfter, checkedAfter) = GetPorts(after);
        var change = new DeviceChange(DeviceChangeKind.Changed, before, after)
        {
            AddressChanged = before.Address != after.Address,
            MacChanged = before.MacAddress is not null && after.MacAddress is not null && before.MacAddress != after.MacAddress,
            NameChanged = before.HostName is { } oldName && after.HostName is { } newName && !oldName.Equals(newName, StringComparison.OrdinalIgnoreCase),
            OpenedPorts = [.. openAfter.Where(p => checkedBefore.Contains(p) && !openBefore.Contains(p))],
            ClosedPorts = [.. openBefore.Where(p => checkedAfter.Contains(p) && !openAfter.Contains(p))],
        };
        return change is { AddressChanged: false, MacChanged: false, NameChanged: false, OpenedPorts.Count: 0, ClosedPorts.Count: 0 } ? null : change;
    }

    private static (IReadOnlyList<int> Open, HashSet<int> Checked) GetPorts(ScanResult result)
    {
        if (result.Ports is not { } ports)
        {
            return ([], []);
        }

        PortList.TryParse(ports.Closed, out var closed, out _);
        PortList.TryParse(ports.NoAnswer, out var silent, out _);
        return (ports.Open, [.. ports.Open, .. closed, .. silent]);
    }
}
