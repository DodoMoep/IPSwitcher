using IPSwitcher.Infrastructure.Diagnostics;

namespace IPSwitcher.IntegrationTests;

/// <summary>Read-only, therefore safe on any machine and without administrator rights.</summary>
public class TablesTests
{
    [Fact]
    public async Task Reads_the_routing_table()
    {
        var routes = await new NetworkTables().GetRoutesAsync();
        Assert.Contains(routes, r => r is { Destination: "127.0.0.0/8", IsIpv6: false });
        Assert.All(routes, r => Assert.NotEmpty(r.NextHop));
    }

    [Fact]
    public async Task Reads_the_neighbor_table()
    {
        var neighbors = await new NetworkTables().GetNeighborsAsync();
        Assert.NotEmpty(neighbors);
        Assert.All(neighbors, n => Assert.NotEmpty(n.Address));
    }
}
