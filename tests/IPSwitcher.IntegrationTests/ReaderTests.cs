using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Infrastructure.Network;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.IntegrationTests;

/// <summary>Read-only, therefore safe on any machine and without administrator rights.</summary>
public class ReaderTests
{
    private readonly WindowsNetworkReader _reader = new(NullLogger<WindowsNetworkReader>.Instance, TimeProvider.System);

    [Fact]
    public async Task Finds_adapters_with_unique_ids()
    {
        var adapters = await _reader.GetAdaptersAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(adapters);
        Assert.All(adapters, a => Assert.NotEmpty(a.Name));
        Assert.Equal(adapters.Count, adapters.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public async Task Agrees_with_dotnet_about_connected_adapters()
    {
        var adapters = await _reader.GetAdaptersAsync(TestContext.Current.CancellationToken);
        var expected = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().ToDictionary(n => Guid.Parse(n.Id));
        foreach (var adapter in adapters.Where(a => a.IsConnected))
        {
            var properties = expected[adapter.Id].GetIPProperties();
            Assert.Equal(
                properties.UnicastAddresses.Select(a => a.Address).Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString()).Order(),
                adapter.Ipv4Addresses.Select(a => a.Address).Order());
            Assert.Equal(properties.GetIPv4Properties().IsDhcpEnabled, adapter.Configuration?.Ipv4.DhcpEnabled);
        }
    }

    /// <summary>Otherwise a backup of this machine could not be restored.</summary>
    [Fact]
    public async Task Every_real_configuration_is_a_valid_and_stable_restore_target()
    {
        foreach (var adapter in await _reader.GetAdaptersAsync(TestContext.Current.CancellationToken))
        {
            if (adapter.Configuration is { } configuration)
            {
                var target = InterfaceTarget.FromSnapshot(configuration);
                Assert.Null(HelperRequestValidator.GetError(new ApplyConfigurationRequest { InterfaceGuid = adapter.Id, Target = target }));
                Assert.Empty(ConfigurationPlanner.Plan(configuration, target));
            }
            else
            {
                Assert.NotEqual(AdapterStatus.Connected, adapter.Status);
            }
        }
    }
}
