using System.Globalization;
using Microsoft.Management.Infrastructure;
using Microsoft.Management.Infrastructure.Options;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>Constants and helpers for the CIM classes behind the NetTCPIP and NetAdapter cmdlets.</summary>
internal static class CimAccess
{
    public const string Namespace = "root/StandardCimv2";
    public const string AdapterClass = "MSFT_NetAdapter";
    public const string InterfaceClass = "MSFT_NetIPInterface";
    public const string AddressClass = "MSFT_NetIPAddress";
    public const string RouteClass = "MSFT_NetRoute";
    public const string DnsServerClass = "MSFT_DNSClientServerAddress";

    public const ushort FamilyIpv4 = 2;
    public const ushort FamilyIpv6 = 23;

    /// <summary>A plain query covers only the active store, that is, not what applies after a reboot.</summary>
    public static CimOperationOptions PersistentStore()
    {
        var options = new CimOperationOptions();
        options.SetCustomOption("PolicyStore", "PersistentStore", mustComply: false);
        return options;
    }

    public static List<CimInstance> Enumerate(this CimSession session, string className, bool persistent = false)
    {
        if (!persistent)
        {
            return [.. session.EnumerateInstances(Namespace, className)];
        }

        using var options = PersistentStore();
        return [.. session.EnumerateInstances(Namespace, className, options)];
    }

    public static string? GetString(this CimInstance instance, string property) =>
        instance.CimInstanceProperties[property]?.Value as string;

    /// <summary>The provider uses several integer types, and properties may be missing a value.</summary>
    public static long? GetNumber(this CimInstance instance, string property) =>
        instance.CimInstanceProperties[property]?.Value is { } value and not string
            ? Convert.ToInt64(value, CultureInfo.InvariantCulture)
            : null;

    public static bool GetBoolean(this CimInstance instance, string property) =>
        instance.CimInstanceProperties[property]?.Value is true;

    public static uint GetInterfaceIndex(this CimInstance instance) =>
        instance.CimInstanceProperties["InterfaceIndex"]?.Value is uint index ? index : 0;
}
