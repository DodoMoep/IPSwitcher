using System.Globalization;
using System.Management;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>Constants and helpers for the CIM classes behind the NetTCPIP and NetAdapter cmdlets.</summary>
internal static class CimAccess
{
    public const string AdapterClass = "MSFT_NetAdapter";
    public const string InterfaceClass = "MSFT_NetIPInterface";
    public const string AddressClass = "MSFT_NetIPAddress";
    public const string RouteClass = "MSFT_NetRoute";
    public const string DnsServerClass = "MSFT_DNSClientServerAddress";

    public const ushort FamilyIpv4 = 2;
    public const ushort FamilyIpv6 = 23;

    public static ManagementScope Connect(string path = @"root\StandardCimv2")
    {
        var scope = new ManagementScope(path);
        scope.Connect();
        return scope;
    }

    /// <summary>A plain query covers only the active store, that is, not what applies after a reboot.</summary>
    public static ManagementNamedValueCollection PersistentStore() => new() { { "PolicyStore", "PersistentStore" } };

    public static List<ManagementObject> Enumerate(this ManagementScope scope, string className, bool persistent = false)
    {
        var options = new System.Management.EnumerationOptions();
        if (persistent)
        {
            options.Context = PersistentStore();
        }

        using var definition = scope.GetClass(className);
        using var instances = definition.GetInstances(options);
        return [.. instances.Cast<ManagementObject>()];
    }

    public static ManagementClass GetClass(this ManagementScope scope, string className) =>
        new(scope, new ManagementPath(className), null);

    /// <summary>Calls a method of an instance or, for static methods, of a class.</summary>
    public static void Invoke(this ManagementObject target, string method, params (string Name, object Value)[] arguments)
    {
        // Methods without parameters have no object for them.
        using var parameters = target.GetMethodParameters(method);
        foreach (var (name, value) in arguments)
        {
            parameters[name] = value;
        }

        using var result = target.InvokeMethod(method, parameters, null);

        // Win32_NetworkAdapterConfiguration returns 1 for "successful, reboot required".
        if (result?["ReturnValue"] is uint code and > 1)
        {
            throw new InvalidOperationException($"Windows reported error code {code}.");
        }
    }

    public static string? GetString(this ManagementObject instance, string property) => instance[property] as string;

    /// <summary>The provider uses several integer types, and properties may be missing a value.</summary>
    public static long? GetNumber(this ManagementObject instance, string property) =>
        instance[property] is { } value and not string ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;

    public static bool GetBoolean(this ManagementObject instance, string property) => instance[property] is true;

    public static uint GetInterfaceIndex(this ManagementObject instance) => instance["InterfaceIndex"] is uint index ? index : 0;
}
