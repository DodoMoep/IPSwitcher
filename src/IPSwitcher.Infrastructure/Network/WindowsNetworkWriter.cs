using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using Microsoft.Management.Infrastructure;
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

        using var session = CimSession.Create(null);
        var index = FindAdapter(session, interfaceGuid).GetInterfaceIndex();
        switch (step)
        {
            case SetDhcpStep dhcp:
                SetDhcp(session, interfaceGuid, index, dhcp.Enabled);
                break;
            case SetInterfaceMetricStep { Metric: { } metric }:
                ModifyIpv4Interface(session, index, ("AutomaticMetric", (byte)0), ("InterfaceMetric", (uint)metric));
                break;
            case SetInterfaceMetricStep:
                ModifyIpv4Interface(session, index, ("AutomaticMetric", (byte)1));
                break;
            case RemoveAddressStep remove:
                RemoveAddress(session, index, remove.Address.Address);
                break;
            case AddAddressStep add:
                await AddAddressAsync(session, index, add.Address).ConfigureAwait(false);
                break;
            case RemoveGatewayStep remove:
                RemoveGateway(session, index, remove.Gateway.NextHop);
                break;
            case AddGatewayStep add:
                RemoveGateway(session, index, add.Gateway.NextHop);
                AddRoute(session, index, add.Gateway.IsIpv6 ? Ipv6DefaultRoute : Ipv4DefaultRoute, add.Gateway.NextHop, add.Gateway.Metric);
                break;
            case RemoveRouteStep remove:
                RemoveRoute(session, index, remove.Route);
                break;
            case AddRouteStep add:
                AddRoute(session, index, add.Route.DestinationPrefix, add.Route.NextHop, add.Route.Metric, add.Route.Persistent);
                break;
            default:
                throw new NotSupportedException($"Unknown step {step.GetType().Name}.");
        }
    });

    public Task SetAdapterEnabledAsync(Guid interfaceGuid, bool enabled) => Task.Run(() =>
    {
        using var session = CimSession.Create(null);
        using var parameters = new CimMethodParametersCollection();
        Check(session.InvokeMethod(CimAccess.Namespace, FindAdapter(session, interfaceGuid), enabled ? "Enable" : "Disable", parameters));
    });

    public Task RenameAdapterAsync(Guid interfaceGuid, string newName) => Task.Run(() =>
    {
        using var session = CimSession.Create(null);
        using var parameters = new CimMethodParametersCollection
        {
            CimMethodParameter.Create("NewName", newName, CimType.String, CimFlags.In),
        };
        Check(session.InvokeMethod(CimAccess.Namespace, FindAdapter(session, interfaceGuid), "Rename", parameters));
    });

    public Task RenewDhcpLeaseAsync(Guid interfaceGuid) => Task.Run(() =>
    {
        const string ns = "root/cimv2";
        using var session = CimSession.Create(null);

        // The only variable part is a formatted GUID, so nothing can be injected into the query.
        var query = $"SELECT * FROM Win32_NetworkAdapterConfiguration WHERE SettingID = '{interfaceGuid:B}'";
        var configuration = session.QueryInstances(ns, "WQL", query).FirstOrDefault()
            ?? throw new InvalidOperationException("The interface was not found.");
        using var parameters = new CimMethodParametersCollection();
        Check(session.InvokeMethod(ns, configuration, "RenewDHCPLease", parameters));
    });

    private static CimInstance FindAdapter(CimSession session, Guid interfaceGuid) =>
        session.Enumerate(CimAccess.AdapterClass)
            .FirstOrDefault(a => Guid.TryParse(a.GetString("InterfaceGuid"), out var guid) && guid == interfaceGuid)
        ?? throw new InvalidOperationException("The interface was not found.");

    private static void SetDhcp(CimSession session, Guid interfaceGuid, uint index, bool enabled)
    {
        if (GetIpv4Interface(session, index).GetNumber("ConnectionState") != 0)
        {
            ModifyIpv4Interface(session, index, ("Dhcp", (byte)(enabled ? 1 : 0)));
            return;
        }

        // Without a cable Windows postpones the change above until the cable is plugged in. Until then it refuses to
        // store static addresses permanently, so they would be lost. The stored setting itself takes effect at once.
        var path = $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{interfaceGuid:B}";
        using var key = Registry.LocalMachine.OpenSubKey(path, writable: true)
            ?? throw new InvalidOperationException("The TCP/IP settings of the interface were not found.");
        key.SetValue("EnableDHCP", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    private static void ModifyIpv4Interface(CimSession session, uint index, params (string Property, object Value)[] changes)
    {
        var instance = GetIpv4Interface(session, index);
        foreach (var (property, value) in changes)
        {
            instance.CimInstanceProperties[property].Value = value;
        }

        session.ModifyInstance(CimAccess.Namespace, instance);
    }

    private static CimInstance GetIpv4Interface(CimSession session, uint index) =>
        session.Enumerate(CimAccess.InterfaceClass)
            .FirstOrDefault(i => i.GetInterfaceIndex() == index && i.GetNumber("AddressFamily") == CimAccess.FamilyIpv4)
        ?? throw new InvalidOperationException("IPv4 is not available on the interface.");

    private static async Task AddAddressAsync(CimSession session, uint index, AddressEntry entry)
    {
        // MSFT_NetIPAddress.Create silently switches DHCP off, regardless of the store.
        if (!entry.IsIpv6 && GetIpv4Interface(session, index).GetNumber("Dhcp") == 1)
        {
            RemoveAddress(session, index, entry.Address);
            TemporaryAddress.Add(index, entry);
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            // A DHCP lease with the same address can linger for a moment after DHCP was switched off.
            RemoveAddress(session, index, entry.Address);
            try
            {
                using var parameters = new CimMethodParametersCollection
                {
                    CimMethodParameter.Create("InterfaceIndex", index, CimType.UInt32, CimFlags.In),
                    CimMethodParameter.Create("IPAddress", entry.Address, CimType.String, CimFlags.In),
                    CimMethodParameter.Create("AddressFamily", FamilyOf(entry.IsIpv6), CimType.UInt16, CimFlags.In),
                    CimMethodParameter.Create("PrefixLength", (byte)entry.PrefixLength, CimType.UInt8, CimFlags.In),
                    CimMethodParameter.Create("SkipAsSource", entry.SkipAsSource, CimType.Boolean, CimFlags.In),
                };
                Check(session.InvokeMethod(CimAccess.Namespace, CimAccess.AddressClass, "Create", parameters));
                return;
            }
            catch (CimException exception) when (exception.NativeErrorCode == NativeErrorCode.AlreadyExists && attempt < AddAttempts)
            {
                await Task.Delay(_retryDelay).ConfigureAwait(false);
            }
        }
    }

    private static void AddRoute(CimSession session, uint index, string destination, string nextHop, int? metric, bool persistent = true)
    {
        using var parameters = new CimMethodParametersCollection
        {
            CimMethodParameter.Create("InterfaceIndex", index, CimType.UInt32, CimFlags.In),
            CimMethodParameter.Create("DestinationPrefix", destination, CimType.String, CimFlags.In),
            CimMethodParameter.Create("AddressFamily", FamilyOf(nextHop.Contains(':')), CimType.UInt16, CimFlags.In),
            CimMethodParameter.Create("NextHop", nextHop, CimType.String, CimFlags.In),
        };
        if (metric is { } value)
        {
            parameters.Add(CimMethodParameter.Create("RouteMetric", (ushort)value, CimType.UInt16, CimFlags.In));
        }

        // Without a store Windows writes to both, the active and the persistent one.
        if (!persistent)
        {
            parameters.Add(CimMethodParameter.Create("PolicyStore", "ActiveStore", CimType.String, CimFlags.In));
        }

        Check(session.InvokeMethod(CimAccess.Namespace, CimAccess.RouteClass, "Create", parameters));
    }

    private static ushort FamilyOf(bool ipv6) => ipv6 ? CimAccess.FamilyIpv6 : CimAccess.FamilyIpv4;

    /// <summary>Windows appends the scope ID to link-local addresses.</summary>
    private static void RemoveAddress(CimSession session, uint index, string address) =>
        Delete(session, CimAccess.AddressClass, i => i.GetInterfaceIndex() == index && i.GetString("IPAddress")?.Split('%')[0] == address);

    private static void RemoveGateway(CimSession session, uint index, string nextHop) =>
        Delete(session, CimAccess.RouteClass, i => i.GetInterfaceIndex() == index
            && i.GetString("DestinationPrefix") is Ipv4DefaultRoute or Ipv6DefaultRoute
            && i.GetString("NextHop") == nextHop);

    private static void RemoveRoute(CimSession session, uint index, StaticRoute route) =>
        Delete(session, CimAccess.RouteClass, i => i.GetInterfaceIndex() == index
            && i.GetString("DestinationPrefix") == route.DestinationPrefix
            && i.GetString("NextHop") == route.NextHop);

    /// <summary>
    /// Deleting an active entry also removes its persistent counterpart. The second round catches entries that
    /// exist only in the persistent store, for example while the cable is unplugged.
    /// </summary>
    private static void Delete(CimSession session, string className, Func<CimInstance, bool> predicate)
    {
        foreach (var instance in session.Enumerate(className).Where(predicate))
        {
            IgnoreNotFound(() => session.DeleteInstance(CimAccess.Namespace, instance));
        }

        foreach (var instance in session.Enumerate(className, persistent: true).Where(predicate))
        {
            using var options = CimAccess.PersistentStore();
            IgnoreNotFound(() => session.DeleteInstance(CimAccess.Namespace, instance, options));
        }
    }

    private static void IgnoreNotFound(Action action)
    {
        try
        {
            action();
        }
        catch (CimException exception) when (exception.NativeErrorCode == NativeErrorCode.NotFound)
        {
            // Windows removed it in the meantime.
        }
    }

    /// <summary>Win32_NetworkAdapterConfiguration returns 1 for "successful, reboot required".</summary>
    private static void Check(CimMethodResult result)
    {
        if (result.ReturnValue?.Value is uint code and > 1)
        {
            throw new InvalidOperationException($"Windows reported error code {code}.");
        }
    }
}
