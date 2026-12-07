using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Configuration;

/// <summary>
/// Desired state of an interface. Null and Unchanged mean "do not touch".
/// Profiles, manual edits and backups are all converted into this one form.
/// </summary>
public sealed record InterfaceTarget
{
    public Ipv4Mode Ipv4Mode { get; init; }

    public IReadOnlyList<AddressEntry> Addresses { get; init; } = [];

    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    public MetricSetting InterfaceMetric { get; init; } = MetricSetting.Unchanged;

    /// <summary>Automatic and Static both make the manual addresses and gateways match the lists exactly.</summary>
    public Ipv6Mode Ipv6Mode { get; init; }

    public IReadOnlyList<AddressEntry> Ipv6Addresses { get; init; } = [];

    public IReadOnlyList<GatewayEntry> Ipv6Gateways { get; init; } = [];

    /// <summary>
    /// Addresses of either family to add to whatever is configured. Only valid while both modes are Unchanged;
    /// <see cref="Resolve"/> turns them into a complete target.
    /// </summary>
    public IReadOnlyList<AddressEntry> AddedAddresses { get; init; } = [];

    /// <inheritdoc cref="AddedAddresses"/>
    public IReadOnlyList<AddressEntry> RemovedAddresses { get; init; } = [];

    /// <summary>Null leaves the servers unchanged, an empty list obtains them automatically.</summary>
    public IReadOnlyList<string>? DnsIpv4Servers { get; init; }

    /// <inheritdoc cref="DnsIpv4Servers"/>
    public IReadOnlyList<string>? DnsIpv6Servers { get; init; }

    /// <summary>Null leaves the suffix unchanged, an empty string removes it.</summary>
    public string? DnsSuffix { get; init; }

    public bool? RegisterAddresses { get; init; }

    /// <summary>Routes of a backup to re-create if missing. If one cannot be created, that is only a warning.</summary>
    public IReadOnlyList<StaticRoute> StaticRoutes { get; init; } = [];

    /// <summary>
    /// Routes of a profile. They are part of the verified state. A route that already exists with the same destination
    /// and next hop is left as it is, because it may belong to someone else.
    /// </summary>
    public IReadOnlyList<StaticRoute> Routes { get; init; } = [];

    /// <summary>Exactly these routes are removed; no others ever are.</summary>
    public IReadOnlyList<StaticRoute> RemovedRoutes { get; init; } = [];

    /// <summary>True if IP addresses or routes are concerned, as opposed to only DNS or the metric.</summary>
    public bool AffectsRouting => Ipv4Mode != Ipv4Mode.Unchanged || Ipv6Mode != Ipv6Mode.Unchanged || Routes.Count > 0;

    public bool NeedsIpv6 => Ipv6Mode != Ipv6Mode.Unchanged || Routes.Any(r => r.IsIpv6);

    /// <summary>Automatic addresses and automatic DNS servers.</summary>
    public static InterfaceTarget Dhcp() => new()
    {
        Ipv4Mode = Ipv4Mode.Dhcp,
        DnsIpv4Servers = [],
        DnsIpv6Servers = [],
    };

    public static InterfaceTarget FromSettings(Ipv4Settings ipv4, DnsSettings dns, Ipv6Settings? ipv6 = null)
    {
        var isStatic = ipv4.Mode == Ipv4Mode.Static;
        var isStaticIpv6 = ipv6?.Mode == Ipv6Mode.Static;
        return new InterfaceTarget
        {
            Ipv4Mode = ipv4.Mode,
            Addresses = isStatic ? ipv4.Addresses : [],
            Gateways = isStatic && !string.IsNullOrEmpty(ipv4.Gateway) ? [new GatewayEntry(ipv4.Gateway, ipv4.GatewayMetric)] : [],
            InterfaceMetric = ipv4.InterfaceMetric,
            Ipv6Mode = ipv6?.Mode ?? Ipv6Mode.Unchanged,
            Ipv6Addresses = isStaticIpv6 ? Normalize(ipv6!.Addresses) : [],
            Ipv6Gateways = isStaticIpv6 && !string.IsNullOrEmpty(ipv6!.Gateway) ? [new GatewayEntry(Normalize(ipv6.Gateway))] : [],
            DnsIpv4Servers = ServersOf(dns, ipv6: false),
            DnsIpv6Servers = ServersOf(dns, ipv6: true),
            DnsSuffix = dns.Suffix,
            RegisterAddresses = dns.RegisterAddresses,
        };
    }

    public static InterfaceTarget FromProfile(NetworkProfile profile) => FromSettings(profile.Ipv4, profile.Dns, profile.Ipv6) with
    {
        Routes = [.. profile.Routes.Select(Normalize)],
    };

    public static InterfaceTarget AddAddressesOf(NetworkProfile profile) => new() { AddedAddresses = StaticAddressesOf(profile) };

    public static InterfaceTarget RemoveAddressesOf(NetworkProfile profile) => new() { RemovedAddresses = StaticAddressesOf(profile) };

    public static IReadOnlyList<AddressEntry> StaticAddressesOf(NetworkProfile profile) =>
    [
        .. profile.Ipv4.Mode == Ipv4Mode.Static ? profile.Ipv4.Addresses : [],
        .. profile.Ipv6.Mode == Ipv6Mode.Static ? Normalize(profile.Ipv6.Addresses) : [],
    ];

    public static InterfaceTarget FromSnapshot(InterfaceSnapshot snapshot) => new()
    {
        Ipv4Mode = snapshot.Ipv4.DhcpEnabled ? Ipv4Mode.Dhcp : Ipv4Mode.Static,
        Addresses = snapshot.Ipv4.StaticAddresses,
        Gateways = snapshot.Ipv4.Gateways,
        InterfaceMetric = snapshot.Ipv4.AutomaticMetric
            ? new MetricSetting(MetricMode.Automatic)
            : new MetricSetting(MetricMode.Manual, snapshot.Ipv4.InterfaceMetric),
        Ipv6Mode = snapshot.Ipv6 switch
        {
            null or { StaticGateways: null } => Ipv6Mode.Unchanged,
            { StaticGateways.Count: 0, StaticAddresses.Count: 0 } => Ipv6Mode.Automatic,
            _ => Ipv6Mode.Static,
        },
        Ipv6Addresses = snapshot.Ipv6?.StaticGateways is null ? [] : snapshot.Ipv6.StaticAddresses,
        Ipv6Gateways = snapshot.Ipv6?.StaticGateways ?? [],
        DnsIpv4Servers = snapshot.Dns.StaticIpv4Servers,
        DnsIpv6Servers = snapshot.Dns.StaticIpv6Servers,
        DnsSuffix = snapshot.Dns.Suffix,
        RegisterAddresses = snapshot.Dns.RegisterAddresses,
        StaticRoutes = snapshot.StaticRoutes,
    };

    /// <summary>
    /// Expresses added and removed addresses as the complete desired state. DHCP, gateways and all other addresses
    /// thereby become part of the verification: if Windows drops one of them, the change counts as failed.
    /// </summary>
    public InterfaceTarget Resolve(InterfaceSnapshot current)
    {
        if (AddedAddresses.Count == 0 && RemovedAddresses.Count == 0)
        {
            return this;
        }

        var result = this with { AddedAddresses = [], RemovedAddresses = [] };
        var changes = AddedAddresses.Concat(RemovedAddresses).ToList();
        if (changes.Any(a => !a.IsIpv6))
        {
            result = result with
            {
                Ipv4Mode = current.Ipv4.DhcpEnabled ? Ipv4Mode.Dhcp : Ipv4Mode.Static,
                Addresses = Merge(current.Ipv4.StaticAddresses, ipv6: false),
                Gateways = current.Ipv4.Gateways,
            };
        }

        if (changes.Any(a => a.IsIpv6))
        {
            result = result with
            {
                Ipv6Mode = Ipv6Mode.Static,
                Ipv6Addresses = Merge(current.Ipv6?.StaticAddresses ?? [], ipv6: true),
                Ipv6Gateways = current.Ipv6?.StaticGateways ?? [],
            };
        }

        return result;

        List<AddressEntry> Merge(IReadOnlyList<AddressEntry> existing, bool ipv6)
        {
            var kept = existing.Where(e => !RemovedAddresses.Any(r => r.Address == e.Address && r.PrefixLength == e.PrefixLength)).ToList();

            // An address that is already there stays as it is, even with a different prefix.
            kept.AddRange(AddedAddresses.Where(a => a.IsIpv6 == ipv6 && existing.All(e => e.Address != a.Address)));
            return kept;
        }
    }

    /// <summary>The routes that do not exist yet or are replaced, as opposed to those that are left as they are.</summary>
    public IReadOnlyList<StaticRoute> GetCreatedRoutes(InterfaceSnapshot before) =>
        [.. Routes.Where(r => !before.HasRoute(r) || RemovedRoutes.Any(r.HasSamePath))];

    /// <summary>
    /// Validation as performed by the helper. It is more lenient than that of a profile, because every state
    /// Windows accepted must remain restorable: no address at all, several gateways, on-link gateways, high metrics.
    /// </summary>
    public IReadOnlyList<ValidationIssue> Validate()
    {
        var issues = new List<ValidationIssue>(ConfigurationRules.Addresses(Addresses));
        if (Gateways.Count > 16)
        {
            issues.Add(new(ValidationCode.TooManyEntries, ValidationField.Gateway));
        }

        foreach (var gateway in Gateways)
        {
            if (gateway.NextHop != "0.0.0.0")
            {
                issues.AddRange(ConfigurationRules.Gateway(gateway.NextHop, Addresses));
            }

            issues.AddRange(ConfigurationRules.Metric(gateway.Metric, ValidationField.GatewayMetric, 0, ushort.MaxValue));
        }

        if (InterfaceMetric.Mode == MetricMode.Manual)
        {
            issues.AddRange(ConfigurationRules.Metric(InterfaceMetric.Value ?? 0, ValidationField.InterfaceMetric, 1, int.MaxValue));
        }

        issues.AddRange(ConfigurationRules.Ipv6Addresses(Ipv6Addresses));
        if (Ipv6Gateways.Count > 16)
        {
            issues.Add(new(ValidationCode.TooManyEntries, ValidationField.Ipv6Gateway));
        }

        foreach (var gateway in Ipv6Gateways)
        {
            if (gateway.NextHop != "::")
            {
                issues.AddRange(ConfigurationRules.Ipv6Gateway(gateway.NextHop, Ipv6Addresses));
            }

            issues.AddRange(ConfigurationRules.Metric(gateway.Metric, ValidationField.Ipv6Gateway, 0, ushort.MaxValue));
        }

        foreach (var list in new[] { AddedAddresses, RemovedAddresses })
        {
            issues.AddRange(ConfigurationRules.Addresses([.. list.Where(a => !a.IsIpv6)]));
            issues.AddRange(ConfigurationRules.Ipv6Addresses([.. list.Where(a => a.IsIpv6)]));
        }

        if (AddedAddresses.Count + RemovedAddresses.Count > 0 && (Ipv4Mode != Ipv4Mode.Unchanged || Ipv6Mode != Ipv6Mode.Unchanged))
        {
            issues.Add(new(ValidationCode.ConflictingModes, ValidationField.General));
        }

        issues.AddRange(ValidateServers(DnsIpv4Servers ?? [], ipv6: false));
        issues.AddRange(ValidateServers(DnsIpv6Servers ?? [], ipv6: true));
        issues.AddRange(ConfigurationRules.DnsSuffix(DnsSuffix));
        issues.AddRange(ConfigurationRules.Routes(StaticRoutes));
        issues.AddRange(ConfigurationRules.Routes(Routes));
        issues.AddRange(ConfigurationRules.Routes(RemovedRoutes));
        return issues;
    }

    private static List<AddressEntry> Normalize(IReadOnlyList<AddressEntry> addresses) =>
        [.. addresses.Select(a => a with { Address = Normalize(a.Address) })];

    /// <summary>Windows reports the canonical form; anything else would never compare equal. Invalid text is left to validation.</summary>
    private static string Normalize(string address) => AnyIpAddress.TryNormalize(address, out var normalized, out _) ? normalized : address;

    private static StaticRoute Normalize(StaticRoute route) => route with
    {
        DestinationPrefix = route.DestinationPrefix.Split('/') is [var address, var prefix] ? $"{Normalize(address)}/{prefix}" : route.DestinationPrefix,
        NextHop = Normalize(route.NextHop),
    };

    private static List<string>? ServersOf(DnsSettings dns, bool ipv6)
    {
        if (dns.Mode != DnsMode.Manual)
        {
            return dns.Mode == DnsMode.Automatic ? [] : null;
        }

        var servers = new List<string>();
        foreach (var server in dns.Servers)
        {
            if (AnyIpAddress.TryNormalize(server, out var normalized, out var isIpv6) && isIpv6 == ipv6)
            {
                servers.Add(normalized);
            }
        }

        // A family without servers stays untouched instead of being reset.
        return servers.Count == 0 ? null : servers;
    }

    private static IEnumerable<ValidationIssue> ValidateServers(IReadOnlyList<string> servers, bool ipv6) =>
        ConfigurationRules.DnsServers(servers).Concat(servers
            .Where(s => AnyIpAddress.TryNormalize(s, out _, out var isIpv6) && isIpv6 != ipv6)
            .Select(s => new ValidationIssue(ValidationCode.InvalidDnsServer, ValidationField.DnsServers, s)));
}
