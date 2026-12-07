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

    public IReadOnlyList<Ipv4AddressEntry> Addresses { get; init; } = [];

    public IReadOnlyList<GatewayEntry> Gateways { get; init; } = [];

    public MetricSetting InterfaceMetric { get; init; } = MetricSetting.Unchanged;

    /// <summary>Null leaves the servers unchanged, an empty list obtains them automatically.</summary>
    public IReadOnlyList<string>? DnsIpv4Servers { get; init; }

    /// <inheritdoc cref="DnsIpv4Servers"/>
    public IReadOnlyList<string>? DnsIpv6Servers { get; init; }

    /// <summary>Null leaves the suffix unchanged, an empty string removes it.</summary>
    public string? DnsSuffix { get; init; }

    public bool? RegisterAddresses { get; init; }

    /// <summary>Routes to re-create if missing. Existing routes are never removed.</summary>
    public IReadOnlyList<StaticRoute> StaticRoutes { get; init; } = [];

    /// <summary>Automatic addresses and automatic DNS servers.</summary>
    public static InterfaceTarget Dhcp() => new()
    {
        Ipv4Mode = Ipv4Mode.Dhcp,
        DnsIpv4Servers = [],
        DnsIpv6Servers = [],
    };

    public static InterfaceTarget FromSettings(Ipv4Settings ipv4, DnsSettings dns)
    {
        var isStatic = ipv4.Mode == Ipv4Mode.Static;
        return new InterfaceTarget
        {
            Ipv4Mode = ipv4.Mode,
            Addresses = isStatic ? ipv4.Addresses : [],
            Gateways = isStatic && !string.IsNullOrEmpty(ipv4.Gateway) ? [new GatewayEntry(ipv4.Gateway, ipv4.GatewayMetric)] : [],
            InterfaceMetric = ipv4.InterfaceMetric,
            DnsIpv4Servers = ServersOf(dns, ipv6: false),
            DnsIpv6Servers = ServersOf(dns, ipv6: true),
            DnsSuffix = dns.Suffix,
            RegisterAddresses = dns.RegisterAddresses,
        };
    }

    public static InterfaceTarget FromSnapshot(InterfaceSnapshot snapshot) => new()
    {
        Ipv4Mode = snapshot.Ipv4.DhcpEnabled ? Ipv4Mode.Dhcp : Ipv4Mode.Static,
        Addresses = snapshot.Ipv4.StaticAddresses,
        Gateways = snapshot.Ipv4.Gateways,
        InterfaceMetric = snapshot.Ipv4.AutomaticMetric
            ? new MetricSetting(MetricMode.Automatic)
            : new MetricSetting(MetricMode.Manual, snapshot.Ipv4.InterfaceMetric),
        DnsIpv4Servers = snapshot.Dns.StaticIpv4Servers,
        DnsIpv6Servers = snapshot.Dns.StaticIpv6Servers,
        DnsSuffix = snapshot.Dns.Suffix,
        RegisterAddresses = snapshot.Dns.RegisterAddresses,
        StaticRoutes = snapshot.StaticRoutes,
    };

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

        issues.AddRange(ValidateServers(DnsIpv4Servers ?? [], ipv6: false));
        issues.AddRange(ValidateServers(DnsIpv6Servers ?? [], ipv6: true));
        issues.AddRange(ConfigurationRules.DnsSuffix(DnsSuffix));
        issues.AddRange(ConfigurationRules.Routes(StaticRoutes));
        return issues;
    }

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
