using System.Globalization;

namespace IPSwitcher.Core.Scanning;

public static class MacAddress
{
    private const int GroupBit = 1;
    private const int LocalBit = 2;

    /// <summary>Twelve hexadecimal digits without separators, or null if the text is not a MAC address.</summary>
    public static string? GetDigits(string? text)
    {
        var digits = text?.Replace("-", string.Empty, StringComparison.Ordinal).Replace(":", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return digits is { Length: 12 } && digits.All(char.IsAsciiHexDigit) ? digits : null;
    }

    /// <summary>False for broadcast, multicast and empty addresses, which do not belong to a device.</summary>
    public static bool IsDevice(string? text) =>
        GetDigits(text) is { } digits && digits != "000000000000" && (GetFirstByte(digits) & GroupBit) == 0;

    /// <summary>Not assigned by a manufacturer, for example random addresses of phones and addresses of virtual machines.</summary>
    public static bool IsLocallyAdministered(string? text) => GetDigits(text) is { } digits && (GetFirstByte(digits) & LocalBit) != 0;

    private static int GetFirstByte(string digits) => int.Parse(digits.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
