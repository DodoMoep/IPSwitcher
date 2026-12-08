using IPSwitcher.Core.Net;

namespace IPSwitcher.Core.Scanning;

/// <summary>Consecutive IPv4 addresses; both ends are included.</summary>
public readonly record struct Ipv4Range(uint First, uint Last)
{
    public long Count => (long)Last - First + 1;

    public override string ToString() => First == Last ? Ipv4.Format(First) : $"{Ipv4.Format(First)} - {Ipv4.Format(Last)}";
}

/// <summary>Address ranges as entered by the user.</summary>
public static class ScanRanges
{
    private static readonly char[] _separators = [',', ';', '\r', '\n'];

    /// <summary>Accepts single addresses, "first - last" and CIDR notation, also several of them.</summary>
    /// <param name="ranges">Sorted, without duplicates and overlaps.</param>
    /// <param name="invalidPart">The part that was not understood; empty if there was no input at all.</param>
    public static bool TryParse(string? text, out IReadOnlyList<Ipv4Range> ranges, out string invalidPart)
    {
        ranges = [];
        invalidPart = string.Empty;
        var parsed = new List<Ipv4Range>();
        foreach (var part in (text ?? string.Empty).Split(_separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParsePart(part, out var range))
            {
                invalidPart = part;
                return false;
            }

            parsed.Add(range);
        }

        ranges = Merge(parsed);
        return ranges.Count > 0;
    }

    public static IReadOnlyList<Ipv4Range> Merge(IEnumerable<Ipv4Range> ranges)
    {
        var merged = new List<Ipv4Range>();
        foreach (var range in ranges.OrderBy(r => r.First))
        {
            // Adjacent ranges are joined as well. The sum is calculated as long because 255.255.255.255 has no successor.
            if (merged.Count > 0 && range.First <= (long)merged[^1].Last + 1)
            {
                merged[^1] = merged[^1] with { Last = Math.Max(merged[^1].Last, range.Last) };
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    /// <summary>In a form that can be read again.</summary>
    public static string Format(IEnumerable<Ipv4Range> ranges) => string.Join(", ", ranges);

    /// <returns>Null if the text is not an address.</returns>
    public static Ipv4Range? ToRange(string address) => Ipv4.TryParse(address, out var value) ? new(value, value) : null;

    public static bool Contains(IEnumerable<Ipv4Range> ranges, string address) =>
        Ipv4.TryParse(address, out var value) && ranges.Any(r => r.First <= value && value <= r.Last);

    public static long Count(IEnumerable<Ipv4Range> ranges) => ranges.Sum(r => r.Count);

    public static IEnumerable<uint> Enumerate(IEnumerable<Ipv4Range> ranges)
    {
        foreach (var range in ranges)
        {
            for (long address = range.First; address <= range.Last; address++)
            {
                yield return (uint)address;
            }
        }
    }

    private static bool TryParsePart(string part, out Ipv4Range range)
    {
        range = default;
        if (part.Contains('/'))
        {
            if (!SubnetInfo.TryCalculate(part, string.Empty, out var subnet, out _)
                || !Ipv4.TryParse(subnet!.FirstHost, out var firstHost) || !Ipv4.TryParse(subnet.LastHost, out var lastHost))
            {
                return false;
            }

            range = new(firstHost, lastHost);
        }
        else
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !Ipv4.TryParse(ends[0], out var first) || !Ipv4.TryParse(ends[^1], out var last) || last < first)
            {
                return false;
            }

            range = new(first, last);
        }

        return Ipv4.IsAssignable(range.First) && Ipv4.IsAssignable(range.Last);
    }
}
