using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace IPSwitcher.Core.Net;

/// <summary>IPv4 parsing and subnet arithmetic.</summary>
/// <remarks>
/// <see cref="IPAddress.TryParse(string, out IPAddress)"/> also accepts "10", "10.1" and octal or hexadecimal parts.
/// For user input that would silently turn a typo into a different address, so parsing here is strict.
/// </remarks>
public static class Ipv4
{
    public static bool TryParse([NotNullWhen(true)] string? text, out uint address)
    {
        address = 0;
        var parts = text?.Split('.');
        if (parts is not { Length: 4 })
        {
            return false;
        }

        uint result = 0;
        foreach (var part in parts)
        {
            if (part.Length is 0 or > 3
                || (part.Length > 1 && part[0] == '0')
                || !byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var octet))
            {
                return false;
            }

            result = (result << 8) | octet;
        }

        address = result;
        return true;
    }

    public static string Format(uint address) =>
        string.Create(CultureInfo.InvariantCulture, $"{address >> 24}.{(address >> 16) & 255}.{(address >> 8) & 255}.{address & 255}");

    public static uint MaskFromPrefix(int prefixLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(prefixLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, 32);
        return prefixLength == 0 ? 0 : uint.MaxValue << (32 - prefixLength);
    }

    public static string FormatMask(int prefixLength) => Format(MaskFromPrefix(prefixLength));

    /// <summary>Accepts "24", "/24" and "255.255.255.0".</summary>
    public static bool TryParsePrefix(string? text, out int prefixLength)
    {
        prefixLength = 0;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        int parsed;
        if (text.Contains('.'))
        {
            if (!TryParse(text, out var mask))
            {
                return false;
            }

            parsed = BitOperations.PopCount(mask);
            if (MaskFromPrefix(parsed) != mask)
            {
                return false;
            }
        }
        else if (!int.TryParse(text[0] == '/' ? text[1..] : text, NumberStyles.None, CultureInfo.InvariantCulture, out parsed)
            || parsed > 32)
        {
            return false;
        }

        prefixLength = parsed;
        return true;
    }

    public static uint NetworkAddress(uint address, int prefixLength) => address & MaskFromPrefix(prefixLength);

    public static uint BroadcastAddress(uint address, int prefixLength) => address | ~MaskFromPrefix(prefixLength);

    public static bool Contains(uint address, int prefixLength, uint candidate) =>
        NetworkAddress(address, prefixLength) == NetworkAddress(candidate, prefixLength);

    public static bool Overlaps(uint first, int firstPrefix, uint second, int secondPrefix) =>
        Contains(first, Math.Min(firstPrefix, secondPrefix), second);

    /// <summary>False for "this network", loopback, multicast and reserved ranges.</summary>
    public static bool IsAssignable(uint address) => (address >> 24) is not (0 or 127 or >= 224);
}

/// <summary>Parsing of addresses where both families are allowed.</summary>
public static class AnyIpAddress
{
    public static bool TryNormalize(string? text, out string normalized, out bool isIpv6)
    {
        normalized = string.Empty;
        isIpv6 = false;
        text = text?.Trim();
        if (Ipv4.TryParse(text, out var ipv4))
        {
            normalized = Ipv4.Format(ipv4);
            return true;
        }

        // IPAddress.TryParse would accept "[::1]:53", which is an endpoint and not an address.
        if (text is null || !text.Contains(':') || text.Contains('[')
            || !IPAddress.TryParse(text, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        normalized = parsed.ToString();
        isIpv6 = true;
        return true;
    }
}
