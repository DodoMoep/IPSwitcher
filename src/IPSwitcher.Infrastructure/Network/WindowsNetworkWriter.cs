using System.Management;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using Microsoft.Win32;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>
/// Changes the configuration through the CIM methods behind the NetTCPIP cmdlets. Values are passed as typed
/// parameters; there is no command text. Every operation is limited to the index of the given interface.
/// </summary>
public sealed class WindowsNetworkWriter : INetworkWriter
{
    private const string Ipv4DefaultRoute = "0.0.0.0/0";
    private const string Ipv6DefaultRoute = "::/0";
    private const int AddAttempts = 6;

    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(300);

    public Task ExecuteAsync(Guid interfaceGuid, ConfigurationStep step) => Task.Run(async () =>
    {
        switch (step)
        {
            case SetDnsServersStep dns:
                InterfaceDns.SetServers(interfaceGuid, dns.Ipv6, dns.Servers);
                return;
            case SetDnsSuffixStep suffix:
                InterfaceDns.SetSuffix(interfaceGuid, suffix.Suffix);
                return;
            case SetDnsRegistrationStep registration:
                InterfaceDns.SetRegistration(interfaceGuid, registration.Enabled);
                return;
        }

        var scope = CimAccess.Connect();
        var index = FindAdapter(scope, interfaceGuid).GetInterfaceIndex();
        switch (step)
        {
            case SetDhcpStep dhcp:
                SetDhcp(scope, interfaceGuid, index, dhcp.Enabled);
                break;
            case SetInterfaceMetricStep { Metric: { } metric }:
                ModifyIpv4Interface(scope, index, ("AutomaticMetric", (byte)0), ("InterfaceMetric", (uint)metric));
                break;
            case SetInterfaceMetricStep:
                ModifyIpv4Interface(scope, index, ("AutomaticMetric", (byte)1));
                break;
            case RemoveAddressStep remove:
                RemoveAddress(scope, index, remove.Address.Address);
                break;
            case AddAddressStep add:
                await AddAddressAsync(scope, index, add.Address).ConfigureAwait(false);
                break;
            case RemoveGatewayStep remove:
                RemoveGateway(scope, index, remove.Gateway.NextHop);
                break;
            case AddGatewayStep add:
                RemoveGateway(scope, index, add.Gateway.NextHop);
                AddRoute(scope, index, add.Gateway.IsIpv6 ? Ipv6DefaultRoute : Ipv4DefaultRoute, add.Gateway.NextHop, add.Gateway.Metric);
                break;
            case RemoveRouteStep remove:
                RemoveRoute(scope, index, remove.Route);
                break;
            case AddRouteStep add:
                AddRoute(scope, index, add.Route.DestinationPrefix, add.Route.NextHop, add.Route.Metric, add.Route.Persistent);
                break;
            default:
                throw new NotSupportedException($"Unknown step {step.GetType().Name}.");
        }
    });

    public Task SetAdapterEnabledAsync(Guid interfaceGuid, bool enabled) => Task.Run(() =>
    {
        using var adapter = FindAdapter(CimAccess.Connect(), interfaceGuid);
        adapter.Invoke(enabled ? "Enable" : "Disable");
    });

    public Task RenameAdapterAsync(Guid interfaceGuid, string newName) => Task.Run(() =>
    {
        using var adapter = FindAdapter(CimAccess.Connect(), interfaceGuid);
        adapter.Invoke("Rename", ("NewName", newName));
    });

    public Task RenewDhcpLeaseAsync(Guid interfaceGuid) => Task.Run(() =>
    {
        // The only variable part is a formatted GUID, so nothing can be injected into the query.
        var query = new ObjectQuery($"SELECT * FROM Win32_NetworkAdapterConfiguration WHERE SettingID = '{interfaceGuid:B}'");
        using var searcher = new ManagementObjectSearcher(CimAccess.Connect(@"root\cimv2"), query);
        using var found = searcher.Get();
        using var configuration = found.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new InvalidOperationException("The interface was not found.");
        configuration.Invoke("RenewDHCPLease");
    });

    private static ManagementObject FindAdapter(ManagementScope scope, Guid interfaceGuid) =>
        scope.Enumerate(CimAccess.AdapterClass)
            .FirstOrDefault(a => Guid.TryParse(a.GetString("InterfaceGuid"), out var guid) && guid == interfaceGuid)
        ?? throw new InvalidOperationException("The interface was not found.");

    private static void SetDhcp(ManagementScope scope, Guid interfaceGuid, uint index, bool enabled)
    {
        if (GetIpv4Interface(scope, index).GetNumber("ConnectionState") != 0)
        {
            ModifyIpv4Interface(scope, index, ("Dhcp", (byte)(enabled ? 1 : 0)));
            return;
        }

        // Without a cable Windows postpones the change above until the cable is plugged in. Until then it refuses to
        // store static addresses permanently, so they would be lost. The stored setting itself takes effect at once.
        var path = $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{interfaceGuid:B}";
        using var key = Registry.LocalMachine.OpenSubKey(path, writable: true)
            ?? throw new InvalidOperationException("The TCP/IP settings of the interface were not found.");
        key.SetValue("EnableDHCP", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    private static void ModifyIpv4Interface(ManagementScope scope, uint index, params (string Property, object Value)[] changes)
    {
        var instance = GetIpv4Interface(scope, index);
        foreach (var (property, value) in changes)
        {
            instance[property] = value;
        }

        instance.Put(new PutOptions { Type = PutType.UpdateOnly });
    }

    private static ManagementObject GetIpv4Interface(ManagementScope scope, uint index) =>
        scope.Enumerate(CimAccess.InterfaceClass)
            .FirstOrDefault(i => i.GetInterfaceIndex() == index && i.GetNumber("AddressFamily") == CimAccess.FamilyIpv4)
        ?? throw new InvalidOperationException("IPv4 is not available on the interface.");

    private static async Task AddAddressAsync(ManagementScope scope, uint index, AddressEntry entry)
    {
        // MSFT_NetIPAddress.Create silently switches DHCP off, regardless of the store.
        if (!entry.IsIpv6 && GetIpv4Interface(scope, index).GetNumber("Dhcp") == 1)
        {
            RemoveAddress(scope, index, entry.Address);
            TemporaryAddress.Add(index, entry);
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            // A DHCP lease with the same address can linger for a moment after DHCP was switched off.
            RemoveAddress(scope, index, entry.Address);
            try
            {
                using var addresses = scope.GetClass(CimAccess.AddressClass);
                addresses.Invoke(
                    "Create",
                    ("InterfaceIndex", index),
                    ("IPAddress", entry.Address),
                    ("AddressFamily", FamilyOf(entry.IsIpv6)),
                    ("PrefixLength", (byte)entry.PrefixLength),
                    ("SkipAsSource", entry.SkipAsSource));
                return;
            }
            catch (ManagementException exception) when (exception.ErrorCode == ManagementStatus.AlreadyExists && attempt < AddAttempts)
            {
                await Task.Delay(_retryDelay).ConfigureAwait(false);
            }
        }
    }

    private static void AddRoute(ManagementScope scope, uint index, string destination, string nextHop, int? metric, bool persistent = true)
    {
        List<(string Name, object Value)> arguments =
        [
            ("InterfaceIndex", index),
            ("DestinationPrefix", destination),
            ("AddressFamily", FamilyOf(nextHop.Contains(':'))),
            ("NextHop", nextHop),
        ];
        if (metric is { } value)
        {
            arguments.Add(("RouteMetric", (ushort)value));
        }

        // Without a store Windows writes to both, the active and the persistent one.
        if (!persistent)
        {
            arguments.Add(("PolicyStore", "ActiveStore"));
        }

        using var routes = scope.GetClass(CimAccess.RouteClass);
        routes.Invoke("Create", [.. arguments]);
    }

    private static ushort FamilyOf(bool ipv6) => ipv6 ? CimAccess.FamilyIpv6 : CimAccess.FamilyIpv4;

    /// <summary>Windows appends the scope ID to link-local addresses.</summary>
    private static void RemoveAddress(ManagementScope scope, uint index, string address) =>
        Delete(scope, CimAccess.AddressClass, i => i.GetInterfaceIndex() == index && i.GetString("IPAddress")?.Split('%')[0] == address);

    private static void RemoveGateway(ManagementScope scope, uint index, string nextHop) =>
        Delete(scope, CimAccess.RouteClass, i => i.GetInterfaceIndex() == index
            && i.GetString("DestinationPrefix") is Ipv4DefaultRoute or Ipv6DefaultRoute
            && i.GetString("NextHop") == nextHop);

    private static void RemoveRoute(ManagementScope scope, uint index, StaticRoute route) =>
        Delete(scope, CimAccess.RouteClass, i => i.GetInterfaceIndex() == index
            && i.GetString("DestinationPrefix") == route.DestinationPrefix
            && i.GetString("NextHop") == route.NextHop);

    /// <summary>
    /// Deleting an active entry also removes its persistent counterpart. The second round catches entries that
    /// exist only in the persistent store, for example while the cable is unplugged.
    /// </summary>
    private static void Delete(ManagementScope scope, string className, Func<ManagementObject, bool> predicate)
    {
        foreach (var instance in scope.Enumerate(className).Where(predicate))
        {
            IgnoreNotFound(instance.Delete);
        }

        foreach (var instance in scope.Enumerate(className, persistent: true).Where(predicate))
        {
            IgnoreNotFound(() => instance.Delete(new DeleteOptions { Context = CimAccess.PersistentStore() }));
        }
    }

    private static void IgnoreNotFound(Action action)
    {
        try
        {
            action();
        }
        catch (ManagementException exception) when (exception.ErrorCode == ManagementStatus.NotFound)
        {
            // Windows removed it in the meantime.
        }
    }
}
