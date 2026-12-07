using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Tests.Fakes;

/// <summary>
/// Simulates one adapter (plus untouched others) with the Windows behavior the executor has to cope with:
/// a lease that outlives DHCP for a moment, steps that fail, and settings that do not stick.
/// </summary>
internal sealed class FakeNetwork : INetworkReader, INetworkWriter
{
    public static readonly ActiveIpv4Address Lease = new("10.0.0.23", 24, AddressOrigin.Dhcp, AddressState.Active);

    private int _leaseReadsLeft;

    public NetworkAdapterInfo Adapter { get; set; } = TestData.Adapter();

    public List<ConfigurationStep> Executed { get; } = [];

    public IEnumerable<StaticRoute> AddedRoutes => Executed.OfType<AddRouteStep>().Select(s => s.Route);

    /// <summary>Return true to let the step fail.</summary>
    public Func<ConfigurationStep, bool> Fails { get; set; } = _ => false;

    /// <summary>Return true to ignore the step silently.</summary>
    public Func<ConfigurationStep, bool> Ignores { get; set; } = _ => false;

    /// <summary>Behavior of New-NetIPAddress on an interface with DHCP.</summary>
    public bool AddingDisablesDhcp { get; set; }

    public bool HasDhcpServer { get; set; } = true;

    public AddressState NewAddressState { get; set; } = AddressState.Active;

    /// <summary>Number of reads for which the old lease still shows up as an address after DHCP was switched off.</summary>
    public int LingeringLeaseReads { get; set; }

    private InterfaceSnapshot Configuration
    {
        get => Adapter.Configuration!;
        set => Adapter = Adapter with { Configuration = value };
    }

    public Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken = default)
    {
        var result = Adapter;
        if (_leaseReadsLeft > 0 && result.Configuration is { } configuration)
        {
            _leaseReadsLeft--;
            result = result with
            {
                Configuration = configuration with
                {
                    Ipv4 = configuration.Ipv4 with { StaticAddresses = [.. configuration.Ipv4.StaticAddresses, new(Lease.Address, 24)] },
                },
            };
        }

        return Task.FromResult<IReadOnlyList<NetworkAdapterInfo>>([result]);
    }

    public async Task<NetworkAdapterInfo?> GetAdapterAsync(Guid interfaceGuid, CancellationToken cancellationToken = default) =>
        (await GetAdaptersAsync(cancellationToken)).FirstOrDefault(a => a.Id == interfaceGuid);

    public Task ExecuteAsync(Guid interfaceGuid, ConfigurationStep step)
    {
        Assert.Equal(Adapter.Id, interfaceGuid);
        Executed.Add(step);
        if (Fails(step))
        {
            throw new InvalidOperationException($"Simulated failure of {step.GetType().Name}");
        }

        if (!Ignores(step))
        {
            Apply(step);
        }

        return Task.CompletedTask;
    }

    public Task SetAdapterEnabledAsync(Guid interfaceGuid, bool enabled)
    {
        Adapter = Adapter with { Status = enabled ? AdapterStatus.Connected : AdapterStatus.Disabled };
        return Task.CompletedTask;
    }

    public Task RenameAdapterAsync(Guid interfaceGuid, string newName)
    {
        Adapter = Adapter with { Identity = Adapter.Identity with { Name = newName } };
        return Task.CompletedTask;
    }

    /// <summary>As on a real system, this is what brings the lease; switching DHCP on does not.</summary>
    public Task RenewDhcpLeaseAsync(Guid interfaceGuid)
    {
        if (!HasDhcpServer)
        {
            throw new InvalidOperationException("Simulated failure");
        }

        Adapter = Adapter with { Ipv4Addresses = [Lease, .. Adapter.Ipv4Addresses.Where(a => a.Origin == AddressOrigin.Manual)] };
        return Task.CompletedTask;
    }

    private void Apply(ConfigurationStep step)
    {
        if (step is AddAddressStep { Address.IsIpv6: true } or RemoveAddressStep { Address.IsIpv6: true }
            or AddGatewayStep { Gateway.IsIpv6: true } or RemoveGatewayStep { Gateway.IsIpv6: true })
        {
            Configuration = Configuration with { Ipv6 = ApplyIpv6(Configuration.Ipv6!, step) };
            return;
        }

        if (step is AddRouteStep { Route: var added })
        {
            Assert.False(Configuration.HasRoute(added));
            Configuration = added.Persistent
                ? Configuration with { StaticRoutes = [.. Configuration.StaticRoutes, added] }
                : Configuration with { TemporaryRoutes = [.. Configuration.TemporaryRoutes, added] };
            return;
        }

        if (step is RemoveRouteStep { Route: var removed })
        {
            Configuration = Configuration with
            {
                StaticRoutes = [.. Configuration.StaticRoutes.Where(r => !r.HasSamePath(removed))],
                TemporaryRoutes = [.. Configuration.TemporaryRoutes.Where(r => !r.HasSamePath(removed))],
            };
            return;
        }

        var ipv4 = Configuration.Ipv4;
        var dns = Configuration.Dns;
        switch (step)
        {
            case SetDhcpStep { Enabled: true }:
                ipv4 = ipv4 with { DhcpEnabled = true, StaticAddresses = [] };
                break;
            case SetDhcpStep:
                ipv4 = ipv4 with { DhcpEnabled = false };
                _leaseReadsLeft = LingeringLeaseReads;
                break;
            case AddAddressStep s:
                Assert.DoesNotContain(ipv4.StaticAddresses, a => a.Address == s.Address.Address);
                ipv4 = ipv4 with { DhcpEnabled = ipv4.DhcpEnabled && !AddingDisablesDhcp, StaticAddresses = [.. ipv4.StaticAddresses, s.Address] };
                break;
            case RemoveAddressStep s:
                ipv4 = ipv4 with { StaticAddresses = [.. ipv4.StaticAddresses.Where(a => a != s.Address)] };
                break;
            case AddGatewayStep s:
                ipv4 = ipv4 with { Gateways = [.. ipv4.Gateways, s.Gateway with { Metric = s.Gateway.Metric ?? 256 }] };
                break;
            case RemoveGatewayStep s:
                ipv4 = ipv4 with { Gateways = [.. ipv4.Gateways.Where(g => g != s.Gateway)] };
                break;
            case SetInterfaceMetricStep s:
                ipv4 = ipv4 with { AutomaticMetric = s.Metric is null, InterfaceMetric = s.Metric ?? 25 };
                break;
            case SetDnsServersStep s:
                string[] servers = s.Servers.Length == 0 ? [] : s.Servers.Split(',');
                dns = s.Ipv6 ? dns with { StaticIpv6Servers = servers } : dns with { StaticIpv4Servers = servers };
                break;
            case SetDnsSuffixStep s:
                dns = dns with { Suffix = s.Suffix };
                break;
            case SetDnsRegistrationStep s:
                dns = dns with { RegisterAddresses = s.Enabled };
                break;
        }

        Adapter = Adapter with
        {
            Configuration = Configuration with { Ipv4 = ipv4, Dns = dns },
            Ipv4Addresses =
            [
                // A lease stays until DHCP is switched off; switching it on again does not bring one.
                .. ipv4.DhcpEnabled && Adapter.Ipv4Addresses.Contains(Lease) ? [Lease] : Array.Empty<ActiveIpv4Address>(),
                .. ipv4.StaticAddresses.Select(a => new ActiveIpv4Address(a.Address, a.PrefixLength, AddressOrigin.Manual, NewAddressState)),
            ],
        };
    }

    private Ipv6State ApplyIpv6(Ipv6State ipv6, ConfigurationStep step) => step switch
    {
        AddAddressStep s => ipv6 with { Addresses = [.. ipv6.Addresses, new(s.Address.Address, s.Address.PrefixLength, AddressOrigin.Manual) { State = NewAddressState }] },
        RemoveAddressStep s => ipv6 with { Addresses = [.. ipv6.Addresses.Where(a => a.Address != s.Address.Address)] },
        AddGatewayStep s => ipv6 with { StaticGateways = [.. ipv6.StaticGateways!, s.Gateway with { Metric = s.Gateway.Metric ?? 256 }] },
        RemoveGatewayStep s => ipv6 with { StaticGateways = [.. ipv6.StaticGateways!.Where(g => g != s.Gateway)] },
        _ => throw new NotSupportedException(),
    };
}
