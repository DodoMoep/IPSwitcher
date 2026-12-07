using System.Globalization;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Net;

/// <summary>Properties of an IPv4 subnet.</summary>
public sealed record SubnetInfo
{
    public required string Network { get; init; }

    /// <summary>Null for /31 and /32, which have none.</summary>
    public string? Broadcast { get; init; }

    public required string Mask { get; init; }

    public required string WildcardMask { get; init; }

    public required int PrefixLength { get; init; }

    public required string FirstHost { get; init; }

    public required string LastHost { get; init; }

    public required long TotalAddresses { get; init; }

    public required long UsableHosts { get; init; }

    /// <param name="address">With or without a prefix such as "192.168.1.10/24".</param>
    /// <param name="prefix">Prefix length or subnet mask; ignored if the address contains one.</param>
    public static bool TryCalculate(string address, string prefix, out SubnetInfo? result, out ValidationCode? error)
    {
        result = null;
        var parts = address.Trim().Split('/');
        if (parts.Length > 2 || !Ipv4.TryParse(parts[0], out var value))
        {
            error = ValidationCode.InvalidAddress;
            return false;
        }

        if (!Ipv4.TryParsePrefix(parts.Length == 2 ? parts[1] : prefix, out var length))
        {
            error = ValidationCode.InvalidPrefixLength;
            return false;
        }

        error = null;
        var network = Ipv4.NetworkAddress(value, length);
        var last = Ipv4.BroadcastAddress(value, length);
        var total = 1L << (32 - length);

        // In a /31 both addresses are usable (RFC 3021), and a /32 is a single host.
        var hasBroadcast = length <= 30;
        result = new SubnetInfo
        {
            Network = Ipv4.Format(network),
            Broadcast = hasBroadcast ? Ipv4.Format(last) : null,
            Mask = Ipv4.FormatMask(length),
            WildcardMask = Ipv4.Format(~Ipv4.MaskFromPrefix(length)),
            PrefixLength = length,
            FirstHost = Ipv4.Format(hasBroadcast ? network + 1 : network),
            LastHost = Ipv4.Format(hasBroadcast ? last - 1 : last),
            TotalAddresses = total,
            UsableHosts = hasBroadcast ? total - 2 : total,
        };
        return true;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Network}/{PrefixLength}");
}
