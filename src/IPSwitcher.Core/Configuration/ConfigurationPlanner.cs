using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Configuration;

/// <summary>Determines the steps from the current to the desired state. An empty plan means the target is reached.</summary>
public static class ConfigurationPlanner
{
    public static IReadOnlyList<ConfigurationStep> Plan(InterfaceSnapshot current, InterfaceTarget target)
    {
        target = target.Resolve(current);
        var steps = new List<ConfigurationStep>();
        if (target.Ipv4Mode != Ipv4Mode.Unchanged)
        {
            PlanIpv4(current.Ipv4, target, steps);
        }

        if (target.Ipv6Mode != Ipv6Mode.Unchanged && current.Ipv6 is { } ipv6)
        {
            PlanIpv6(ipv6, target, steps);
        }

        // After the addresses, because a next hop usually has to be reachable.
        PlanRoutes(current, target, steps);
        PlanMetric(current.Ipv4, target.InterfaceMetric, steps);
        PlanDns(current.Dns, target, steps);
        return steps;
    }

    private static void PlanIpv4(Ipv4State current, InterfaceTarget target, List<ConfigurationStep> steps)
    {
        var useDhcp = target.Ipv4Mode == Ipv4Mode.Dhcp;

        // Switching DHCP off drops the lease together with its gateway, so it has to happen before anything is added.
        if (!useDhcp && current.DhcpEnabled)
        {
            steps.Add(new SetDhcpStep(false));
        }

        steps.AddRange(current.Gateways
            .Where(existing => !target.Gateways.Any(wanted => Matches(existing, wanted)))
            .Select(gateway => new RemoveGatewayStep(gateway)));

        // Windows discards static addresses itself when DHCP is enabled. Removing them afterwards catches leftovers.
        if (useDhcp && !current.DhcpEnabled)
        {
            steps.Add(new SetDhcpStep(true));
        }

        // Addresses next to DHCP are created through an API that cannot set SkipAsSource, so it must not count there.
        var currentAddresses = useDhcp ? WithoutFlags(current.StaticAddresses) : current.StaticAddresses;
        var wantedAddresses = useDhcp ? WithoutFlags(target.Addresses) : target.Addresses;
        steps.AddRange(currentAddresses.Except(wantedAddresses).Select(address => new RemoveAddressStep(address)));
        steps.AddRange(wantedAddresses.Except(currentAddresses).Select(address => new AddAddressStep(address)));
        steps.AddRange(target.Gateways
            .Where(wanted => !current.Gateways.Any(existing => Matches(existing, wanted)))
            .Select(gateway => new AddGatewayStep(gateway)));
    }

    private static List<AddressEntry> WithoutFlags(IReadOnlyList<AddressEntry> addresses) =>
        [.. addresses.Select(a => a with { SkipAsSource = false })];

    /// <summary>Manual entries coexist with automatic ones, so unlike IPv4 there is no mode to switch.</summary>
    private static void PlanIpv6(Ipv6State current, InterfaceTarget target, List<ConfigurationStep> steps)
    {
        var gateways = current.StaticGateways ?? [];
        steps.AddRange(gateways.Where(g => !target.Ipv6Gateways.Any(w => Matches(g, w))).Select(g => new RemoveGatewayStep(g)));
        steps.AddRange(current.StaticAddresses.Except(target.Ipv6Addresses).Select(a => new RemoveAddressStep(a)));
        steps.AddRange(target.Ipv6Addresses.Except(current.StaticAddresses).Select(a => new AddAddressStep(a)));
        steps.AddRange(target.Ipv6Gateways.Where(w => !gateways.Any(g => Matches(g, w))).Select(w => new AddGatewayStep(w)));
    }

    private static bool Matches(GatewayEntry existing, GatewayEntry wanted) =>
        existing.NextHop == wanted.NextHop && (wanted.Metric is null || wanted.Metric == existing.Metric);

    private static void PlanRoutes(InterfaceSnapshot current, InterfaceTarget target, List<ConfigurationStep> steps)
    {
        var removed = current.StaticRoutes.Concat(current.TemporaryRoutes).Where(target.RemovedRoutes.Contains).ToList();
        steps.AddRange(removed.Select(r => new RemoveRouteStep(r)));
        steps.AddRange(target.Routes
            .Where(r => !current.HasRoute(r) || removed.Any(r.HasSamePath))
            .Select(r => new AddRouteStep(r)));
    }

    private static void PlanMetric(Ipv4State current, MetricSetting target, List<ConfigurationStep> steps)
    {
        if (target.Mode == MetricMode.Automatic && !current.AutomaticMetric)
        {
            steps.Add(new SetInterfaceMetricStep(null));
        }
        else if (target.Mode == MetricMode.Manual && (current.AutomaticMetric || current.InterfaceMetric != target.Value))
        {
            steps.Add(new SetInterfaceMetricStep(target.Value));
        }
    }

    private static void PlanDns(DnsState current, InterfaceTarget target, List<ConfigurationStep> steps)
    {
        PlanServers(current.StaticIpv4Servers, target.DnsIpv4Servers, ipv6: false);
        PlanServers(current.StaticIpv6Servers, target.DnsIpv6Servers, ipv6: true);
        if (target.DnsSuffix is { } suffix && !suffix.Equals(current.Suffix, StringComparison.OrdinalIgnoreCase))
        {
            steps.Add(new SetDnsSuffixStep(suffix));
        }

        if (target.RegisterAddresses is { } register && register != current.RegisterAddresses)
        {
            steps.Add(new SetDnsRegistrationStep(register));
        }

        void PlanServers(IReadOnlyList<string> existing, IReadOnlyList<string>? wanted, bool ipv6)
        {
            // The order matters: the first server is the preferred one.
            if (wanted is not null && !wanted.SequenceEqual(existing, StringComparer.OrdinalIgnoreCase))
            {
                steps.Add(new SetDnsServersStep(ipv6, string.Join(',', wanted)));
            }
        }
    }
}
