using System.Globalization;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.App.Localization;

/// <summary>Turns the codes and records from Core into readable text.</summary>
public static class Describe
{
    public static string Step(ConfigurationStep step) => step switch
    {
        SetDhcpStep s => Loc.Get(s.Enabled ? "Step_DhcpOn" : "Step_DhcpOff"),
        RemoveGatewayStep s => Loc.Format("Step_RemoveGateway", s.Gateway.NextHop),
        AddGatewayStep s => Loc.Format("Step_AddGateway", s.Gateway.NextHop),
        RemoveAddressStep s => Loc.Format("Step_RemoveAddress", s.Address),
        AddAddressStep s => Loc.Format("Step_AddAddress", s.Address),
        RemoveRouteStep s => Loc.Format("Step_RemoveRoute", s.Route.DestinationPrefix, s.Route.NextHop),
        AddRouteStep s => Loc.Format(s.Route.Persistent ? "Step_AddRoute" : "Step_AddTemporaryRoute", s.Route.DestinationPrefix, s.Route.NextHop),
        SetInterfaceMetricStep { Metric: null } => Loc.Get("Step_MetricAutomatic"),
        SetInterfaceMetricStep s => Loc.Format("Step_Metric", s.Metric),
        SetDnsServersStep { Servers: "" } s => Loc.Format("Step_DnsAutomatic", Family(s.Ipv6)),
        SetDnsServersStep s => Loc.Format("Step_Dns", Family(s.Ipv6), s.Servers.Replace(",", ", ", StringComparison.Ordinal)),
        SetDnsSuffixStep { Suffix: "" } => Loc.Get("Step_SuffixRemove"),
        SetDnsSuffixStep s => Loc.Format("Step_Suffix", s.Suffix),
        SetDnsRegistrationStep s => Loc.Get(s.Enabled ? "Step_RegistrationOn" : "Step_RegistrationOff"),
        _ => throw new NotSupportedException(step.GetType().Name),
    };

    public static string Duration(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>What a scan looks for.</summary>
    public static string Methods(ScanOptions options)
    {
        const int maxPortsLength = 40;
        var ports = options.Ports.Length > maxPortsLength ? $"{options.Ports[..maxPortsLength]}…" : options.Ports;
        return string.Join(", ", new[]
        {
            options.UsesPing ? Loc.Of(DetectionMethod.Ping) : null,
            options.UsesArp ? Loc.Of(DetectionMethod.Arp) : null,
            options.ResolvesNames ? "DNS" : null,
            options.UsesNetBios ? Loc.Of(DetectionMethod.NetBios) : null,
            options.UsesMdns ? Loc.Of(DetectionMethod.Mdns) : null,
            options.ChecksPorts ? $"{Loc.Of(DetectionMethod.Tcp)} {ports}" : null,
        }.OfType<string>());
    }

    public static string Scan(ScanConfiguration configuration) => string.Join(" · ", new[]
    {
        configuration.Ranges.Length == 0 ? Loc.Get("ScanProfiles_Subnet") : configuration.Ranges,
        configuration.Interface?.Name,
        Methods(configuration.Options),
    }.OfType<string>());

    public static string Issue(ValidationIssue issue) => Loc.Of(issue.Code);

    public static string Conflict(ConflictWarning warning) => Loc.Of(warning.Code, warning.InterfaceName, warning.Value);

    public static string Failure(OperationResult result)
    {
        var lines = new List<string>();
        if (result.Error is { } error)
        {
            lines.Add(Loc.Of(error));
        }

        lines.Add(Loc.Of(result.Status));
        lines.AddRange(Warnings(result.Warnings));
        if (!string.IsNullOrWhiteSpace(result.ErrorDetail))
        {
            lines.Add(string.Empty);
            lines.Add(Loc.Format("Result_Detail", result.ErrorDetail.Trim()));
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static IEnumerable<string> Warnings(IEnumerable<OperationWarning> warnings) => warnings.Select(w => Loc.Of(w.Code, w.Value));

    /// <summary>Errors and warnings of a past change.</summary>
    public static IEnumerable<string> Details(HistoryEntry entry)
    {
        if (entry.Error is { } error)
        {
            yield return Loc.Of(error);
        }

        if (!string.IsNullOrWhiteSpace(entry.ErrorDetail))
        {
            yield return Loc.Format("Result_Detail", entry.ErrorDetail.Trim());
        }

        foreach (var warning in Warnings(entry.Warnings))
        {
            yield return warning;
        }
    }

    /// <summary>One-line summary such as "192.168.1.10/24 via 192.168.1.1 · DNS 1.1.1.1".</summary>
    public static string Settings(NetworkProfile profile)
    {
        var (ipv4, ipv6, dns) = (profile.Ipv4, profile.Ipv6, profile.Dns);
        var parts = new List<string>
        {
            ipv4.Mode switch
            {
                Ipv4Mode.Dhcp => Loc.Get("Profile_Dhcp"),
                Ipv4Mode.Static => WithGateway(string.Join(", ", ipv4.Addresses), ipv4.Gateway),
                _ => Loc.Get("Profile_Ipv4Unchanged"),
            },
        };
        if (ipv6.Mode == Ipv6Mode.Static)
        {
            parts.Add(WithGateway(string.Join(", ", ipv6.Addresses), ipv6.Gateway));
        }
        else if (ipv6.Mode == Ipv6Mode.Automatic)
        {
            parts.Add(Loc.Get("Profile_Ipv6Automatic"));
        }

        if (dns.Mode == DnsMode.Manual)
        {
            parts.Add(Loc.Format("Profile_Dns", string.Join(", ", dns.Servers)));
        }
        else if (dns.Mode == DnsMode.Automatic)
        {
            parts.Add(Loc.Get("Profile_DnsAutomatic"));
        }

        if (profile.Routes.Count > 0)
        {
            parts.Add(Loc.Format("Profile_Routes", profile.Routes.Count));
        }

        return string.Join(" · ", parts);
    }

    public static string Ping(PingOutcome outcome, System.Net.IPAddress target) => Loc.Of(outcome.Status, outcome.Address ?? target, outcome.Milliseconds);

    public static string Statistics(PingStatistics statistics)
    {
        var text = Loc.Format("Tools_PingSummary", statistics.Sent, statistics.Received, statistics.LossPercent);
        return statistics.Average is { } average
            ? $"{text} · {Loc.Format("Tools_PingTimes", statistics.Minimum, statistics.Maximum, average)}"
            : text;
    }

    public static string Snapshot(InterfaceSnapshot snapshot)
    {
        var servers = snapshot.Dns.StaticIpv4Servers.Concat(snapshot.Dns.StaticIpv6Servers).ToList();
        var ipv4 = snapshot.Ipv4 switch
        {
            { DhcpEnabled: true, StaticAddresses.Count: > 0 } state => $"{Loc.Get("Profile_Dhcp")} + {string.Join(", ", state.StaticAddresses)}",
            { DhcpEnabled: true } => Loc.Get("Profile_Dhcp"),
            { StaticAddresses.Count: 0 } => Loc.Get("Value_NoAddress"),
            var state => WithGateway(string.Join(", ", state.StaticAddresses), state.Gateways.FirstOrDefault()?.NextHop),
        };
        var dns = servers.Count == 0 ? Loc.Get("Profile_DnsAutomatic") : Loc.Format("Profile_Dns", string.Join(", ", servers));
        var ipv6 = snapshot.Ipv6?.StaticAddresses is { Count: > 0 } addresses
            ? $" · {WithGateway(string.Join(", ", addresses), snapshot.Ipv6.StaticGateways?.FirstOrDefault()?.NextHop)}"
            : string.Empty;
        return $"{ipv4}{ipv6} · {dns}";
    }

    public static string Speed(ulong bitsPerSecond) => bitsPerSecond switch
    {
        >= 1_000_000_000 => $"{bitsPerSecond / 1e9:0.#} Gbit/s",
        >= 1_000_000 => $"{bitsPerSecond / 1e6:0.#} Mbit/s",
        _ => $"{bitsPerSecond / 1e3:0.#} kbit/s",
    };

    public static string AddressWithMask(ActiveIpv4Address address)
    {
        var text = $"{address.Address}/{address.PrefixLength} ({Ipv4.FormatMask(address.PrefixLength)})";
        return address.State == AddressState.Duplicate ? Loc.Format("Value_Duplicate", text) : text;
    }

    public static string Ipv6Address(Ipv6AddressEntry address)
    {
        var text = $"{address.Address}/{address.PrefixLength}";
        return address.State == AddressState.Duplicate ? Loc.Format("Value_Duplicate", text) : text;
    }

    private static string WithGateway(string addresses, string? gateway) =>
        string.IsNullOrEmpty(gateway) ? addresses : Loc.Format("Profile_GatewayVia", addresses, gateway);

    private static string Family(bool ipv6) => ipv6 ? "IPv6" : "IPv4";
}
