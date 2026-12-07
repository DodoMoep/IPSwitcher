using System.Globalization;
using System.Net;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Core.Validation;

/// <summary>Rules shared by the profile editor and the elevated helper.</summary>
internal static class ConfigurationRules
{
    /// <summary>Far above real configurations; keeps a manipulated request from running endlessly.</summary>
    private const int MaxEntries = 64;

    private const int MaxRoutes = 1024;

    public static IEnumerable<ValidationIssue> Addresses(IReadOnlyList<AddressEntry> addresses)
    {
        if (addresses.Count > MaxEntries)
        {
            yield return new(ValidationCode.TooManyEntries, ValidationField.Addresses);
            yield break;
        }

        var seen = new HashSet<uint>();
        for (var i = 0; i < addresses.Count; i++)
        {
            foreach (var code in Address(addresses[i], seen))
            {
                yield return new(code, ValidationField.Addresses, addresses[i].Address, i);
            }
        }
    }

    public static IEnumerable<ValidationIssue> Gateway(string gateway, IReadOnlyList<AddressEntry> addresses)
    {
        if (!Ipv4.TryParse(gateway, out var address) || !Ipv4.IsAssignable(address))
        {
            yield return new(ValidationCode.InvalidGateway, ValidationField.Gateway, gateway);
            yield break;
        }

        var subnets = new List<(uint Address, int PrefixLength)>();
        foreach (var entry in addresses)
        {
            if (entry.PrefixLength is >= 1 and <= 32 && Ipv4.TryParse(entry.Address, out var parsed))
            {
                subnets.Add((parsed, entry.PrefixLength));
            }
        }

        if (subnets.Any(s => s.Address == address))
        {
            yield return new(ValidationCode.GatewayEqualsAddress, ValidationField.Gateway, gateway);
        }
        else if (subnets.Count > 0 && !subnets.Any(s => Ipv4.Contains(s.Address, s.PrefixLength, address)))
        {
            // Unusual but legitimate, for example with some hosting providers.
            yield return new(ValidationCode.GatewayOutsideSubnets, ValidationField.Gateway, gateway, Severity: ValidationSeverity.Warning);
        }
    }

    public static IEnumerable<ValidationIssue> Ipv6Addresses(IReadOnlyList<AddressEntry> addresses)
    {
        if (addresses.Count > MaxEntries)
        {
            yield return new(ValidationCode.TooManyEntries, ValidationField.Ipv6Addresses);
            yield break;
        }

        var seen = new HashSet<IPAddress>();
        for (var i = 0; i < addresses.Count; i++)
        {
            foreach (var code in Ipv6Address(addresses[i], seen))
            {
                yield return new(code, ValidationField.Ipv6Addresses, addresses[i].Address, i);
            }
        }
    }

    public static IEnumerable<ValidationIssue> Ipv6Gateway(string gateway, IReadOnlyList<AddressEntry> addresses)
    {
        if (!TryParseIpv6(gateway, out var address) || !IsAssignableIpv6(address))
        {
            yield return new(ValidationCode.InvalidIpv6Gateway, ValidationField.Ipv6Gateway, gateway);
            yield break;
        }

        var subnets = new List<(IPAddress Address, int PrefixLength)>();
        foreach (var entry in addresses)
        {
            if (entry.PrefixLength is >= 1 and <= 128 && TryParseIpv6(entry.Address, out var parsed))
            {
                subnets.Add((parsed, entry.PrefixLength));
            }
        }

        if (subnets.Any(s => s.Address.Equals(address)))
        {
            yield return new(ValidationCode.GatewayEqualsAddress, ValidationField.Ipv6Gateway, gateway);
        }
        else if (!address.IsIPv6LinkLocal && subnets.Count > 0 && !subnets.Any(s => SharesPrefix(s.Address, address, s.PrefixLength)))
        {
            // A link-local gateway is always reachable and the usual case.
            yield return new(ValidationCode.GatewayOutsideSubnets, ValidationField.Ipv6Gateway, gateway, Severity: ValidationSeverity.Warning);
        }
    }

    public static IEnumerable<ValidationIssue> Metric(int? metric, ValidationField field, int minimum, int maximum)
    {
        if (metric is { } value && (value < minimum || value > maximum))
        {
            yield return new(ValidationCode.InvalidMetric, field, value.ToString(CultureInfo.InvariantCulture));
        }
    }

    public static IEnumerable<ValidationIssue> DnsServers(IReadOnlyList<string> servers)
    {
        if (servers.Count > MaxEntries)
        {
            yield return new(ValidationCode.TooManyEntries, ValidationField.DnsServers);
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < servers.Count; i++)
        {
            if (!AnyIpAddress.TryNormalize(servers[i], out var normalized, out var isIpv6) || !IsUsableDnsServer(normalized, isIpv6))
            {
                yield return new(ValidationCode.InvalidDnsServer, ValidationField.DnsServers, servers[i], i);
            }
            else if (!seen.Add(normalized))
            {
                yield return new(ValidationCode.DuplicateDnsServer, ValidationField.DnsServers, servers[i], i);
            }
        }
    }

    public static IEnumerable<ValidationIssue> DnsSuffix(string? suffix)
    {
        if (!string.IsNullOrEmpty(suffix) && (suffix.Length > 253 || !suffix.Split('.').All(IsValidLabel)))
        {
            yield return new(ValidationCode.InvalidDnsSuffix, ValidationField.DnsSuffix, suffix);
        }
    }

    public static IEnumerable<ValidationIssue> Routes(IReadOnlyList<StaticRoute> routes)
    {
        if (routes.Count > MaxRoutes)
        {
            yield return new(ValidationCode.TooManyEntries, ValidationField.Routes);
            yield break;
        }

        for (var i = 0; i < routes.Count; i++)
        {
            if (!IsValidRoute(routes[i]))
            {
                yield return new(ValidationCode.InvalidRoute, ValidationField.Routes, routes[i].DestinationPrefix, i);
            }
        }
    }

    /// <summary>Stricter than <see cref="Routes"/>, with a precise code for each mistake a user can make.</summary>
    /// <param name="addresses">IPv4 addresses the interface will have, or empty if unknown.</param>
    public static IEnumerable<ValidationIssue> ProfileRoutes(IReadOnlyList<StaticRoute> routes, IReadOnlyList<AddressEntry> addresses, int maxMetric)
    {
        if (routes.Count > MaxEntries)
        {
            yield return new(ValidationCode.TooManyEntries, ValidationField.Routes);
            yield break;
        }

        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            if (GetDestinationError(route.DestinationPrefix) is { } code)
            {
                yield return new(code, ValidationField.Routes, route.DestinationPrefix, i);
            }
            else if (!IsUsableNextHop(route))
            {
                yield return new(ValidationCode.InvalidRouteNextHop, ValidationField.Routes, route.NextHop, i);
            }
            else if (route.Metric < 0 || route.Metric > maxMetric)
            {
                yield return new(ValidationCode.InvalidMetric, ValidationField.Routes, route.DestinationPrefix, i);
            }
            else if (routes.Take(i).Any(route.HasSamePath))
            {
                yield return new(ValidationCode.DuplicateRoute, ValidationField.Routes, route.DestinationPrefix, i);
            }
            else if (!route.IsIpv6 && addresses.Count > 0 && !IsReachable(route, addresses))
            {
                yield return new(ValidationCode.RouteNextHopOutsideSubnets, ValidationField.Routes, route.NextHop, i, ValidationSeverity.Warning);
            }
        }
    }

    private static IEnumerable<ValidationCode> Address(AddressEntry entry, HashSet<uint> seen)
    {
        if (!Ipv4.TryParse(entry.Address, out var address))
        {
            yield return ValidationCode.InvalidAddress;
            yield break;
        }

        if (!Ipv4.IsAssignable(address))
        {
            yield return ValidationCode.AddressNotAssignable;
        }

        if (!seen.Add(address))
        {
            yield return ValidationCode.DuplicateAddress;
        }

        if (entry.PrefixLength is < 1 or > 32)
        {
            yield return ValidationCode.InvalidPrefixLength;
        }
        else if (entry.PrefixLength <= 30)
        {
            // /31 (RFC 3021) and /32 have neither a network nor a broadcast address.
            if (address == Ipv4.NetworkAddress(address, entry.PrefixLength))
            {
                yield return ValidationCode.AddressIsNetworkAddress;
            }
            else if (address == Ipv4.BroadcastAddress(address, entry.PrefixLength))
            {
                yield return ValidationCode.AddressIsBroadcastAddress;
            }
        }
    }

    private static IEnumerable<ValidationCode> Ipv6Address(AddressEntry entry, HashSet<IPAddress> seen)
    {
        if (!TryParseIpv6(entry.Address, out var address))
        {
            yield return ValidationCode.InvalidIpv6Address;
            yield break;
        }

        if (!IsAssignableIpv6(address))
        {
            yield return ValidationCode.AddressNotAssignable;
        }

        if (!seen.Add(address))
        {
            yield return ValidationCode.DuplicateAddress;
        }

        if (entry.PrefixLength is < 1 or > 128)
        {
            yield return ValidationCode.InvalidIpv6PrefixLength;
        }
    }

    /// <summary>A scope ID would tie the configuration to an interface index.</summary>
    private static bool TryParseIpv6(string text, out IPAddress address)
    {
        address = IPAddress.IPv6None;
        if (text.Contains('%') || !AnyIpAddress.TryNormalize(text, out var normalized, out var isIpv6) || !isIpv6)
        {
            return false;
        }

        address = IPAddress.Parse(normalized);
        return true;
    }

    private static bool IsAssignableIpv6(IPAddress address) =>
        !address.IsIPv6Multicast && !address.IsIPv4MappedToIPv6
        && !address.Equals(IPAddress.IPv6Any) && !address.Equals(IPAddress.IPv6Loopback);

    private static bool SharesPrefix(IPAddress first, IPAddress second, int prefixLength)
    {
        var a = first.GetAddressBytes();
        var b = second.GetAddressBytes();
        for (var bit = 0; bit < prefixLength; bit++)
        {
            if (((a[bit / 8] ^ b[bit / 8]) & (0x80 >> (bit % 8))) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidLabel(string label) =>
        label.Length is > 0 and <= 63
        && label[0] != '-' && label[^1] != '-'
        && label.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Accepts what Windows can contain, including on-link routes.</summary>
    private static bool IsValidRoute(StaticRoute route) =>
        GetDestinationError(route.DestinationPrefix) is null
        && AnyIpAddress.TryNormalize(route.NextHop, out _, out var isIpv6) && isIpv6 == route.IsIpv6 && !route.NextHop.Contains('%')
        && route.Metric is >= 0 and <= ushort.MaxValue;

    private static ValidationCode? GetDestinationError(string destinationPrefix)
    {
        var parts = destinationPrefix.Split('/');
        if (parts.Length != 2 || parts[0].Contains('%')
            || !AnyIpAddress.TryNormalize(parts[0], out var normalized, out var isIpv6)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)
            || prefix > (isIpv6 ? 128 : 32))
        {
            return ValidationCode.InvalidRouteDestination;
        }

        if (prefix == 0)
        {
            return ValidationCode.RouteIsDefaultRoute;
        }

        var bytes = IPAddress.Parse(normalized).GetAddressBytes();
        for (var bit = prefix; bit < bytes.Length * 8; bit++)
        {
            if ((bytes[bit / 8] & (0x80 >> (bit % 8))) != 0)
            {
                return ValidationCode.RouteHasHostBits;
            }
        }

        return null;
    }

    private static bool IsUsableNextHop(StaticRoute route) => route.IsIpv6
        ? TryParseIpv6(route.NextHop, out var ipv6) && IsAssignableIpv6(ipv6)
        : Ipv4.TryParse(route.NextHop, out var ipv4) && Ipv4.IsAssignable(ipv4);

    private static bool IsReachable(StaticRoute route, IReadOnlyList<AddressEntry> addresses) =>
        Ipv4.TryParse(route.NextHop, out var nextHop)
        && addresses.Any(a => a.PrefixLength is >= 1 and <= 32 && Ipv4.TryParse(a.Address, out var address) && Ipv4.Contains(address, a.PrefixLength, nextHop));

    /// <summary>Loopback is allowed: a local resolver is a common setup.</summary>
    private static bool IsUsableDnsServer(string address, bool isIpv6)
    {
        if (isIpv6)
        {
            var parsed = IPAddress.Parse(address);
            return !parsed.IsIPv6Multicast && !parsed.Equals(IPAddress.IPv6Any);
        }

        return Ipv4.TryParse(address, out var value) && (Ipv4.IsAssignable(value) || value >> 24 == 127);
    }
}
