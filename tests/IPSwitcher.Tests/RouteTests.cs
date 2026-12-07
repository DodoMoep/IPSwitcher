using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class RouteTests : IDisposable
{
    private static readonly StaticRoute _route = new("10.20.0.0/16", "192.168.1.254", 256);
    private static readonly StaticRoute _temporary = new("10.30.0.0/16", "192.168.1.254", 5) { Persistent = false };

    private readonly FakeNetwork _network = new();
    private readonly MemoryDocument<List<ManagedRoute>> _store = new([]);
    private readonly ManagedRouteService _managed;

    public RouteTests() => _managed = new ManagedRouteService(_store);

    private InterfaceSnapshot Current => _network.Adapter.Configuration!;

    public void Dispose() => _managed.Dispose();

    [Theory]
    [InlineData("10.20.0.0/16", "192.168.1.254", null)]
    [InlineData("2001:db8:1::/48", "fe80::1", null)]
    [InlineData("10.20.0.0", "192.168.1.254", ValidationCode.InvalidRouteDestination)]
    [InlineData("10.20.0.0/33", "192.168.1.254", ValidationCode.InvalidRouteDestination)]
    [InlineData("10.20.0.0/", "192.168.1.254", ValidationCode.InvalidRouteDestination)]
    [InlineData("x/16", "192.168.1.254", ValidationCode.InvalidRouteDestination)]
    [InlineData("0.0.0.0/0", "192.168.1.254", ValidationCode.RouteIsDefaultRoute)]
    [InlineData("::/0", "fe80::1", ValidationCode.RouteIsDefaultRoute)]
    [InlineData("10.20.0.1/16", "192.168.1.254", ValidationCode.RouteHasHostBits)]
    [InlineData("2001:db8:1::1/48", "fe80::1", ValidationCode.RouteHasHostBits)]
    [InlineData("10.20.0.0/16", "", ValidationCode.InvalidRouteNextHop)]
    [InlineData("10.20.0.0/16", "0.0.0.0", ValidationCode.InvalidRouteNextHop)]
    [InlineData("10.20.0.0/16", "fe80::1", ValidationCode.InvalidRouteNextHop)]
    [InlineData("2001:db8:1::/48", "192.168.1.254", ValidationCode.InvalidRouteNextHop)]
    [InlineData("2001:db8:1::/48", "fe80::1%5", ValidationCode.InvalidRouteNextHop)]
    [InlineData("10.20.0.0/16", "172.16.0.1", ValidationCode.RouteNextHopOutsideSubnets)]
    public void Validates_routes(string destination, string nextHop, ValidationCode? expected) =>
        Assert.Equal(expected, ProfileValidator.Validate(TestData.Profile() with { Routes = [new(destination, nextHop, 1)] }).SingleOrDefault()?.Code);

    [Fact]
    public void Reports_duplicates_and_metrics()
    {
        var issues = ProfileValidator.Validate(TestData.Profile() with { Routes = [_route, _route with { Metric = 7 }, _temporary with { Metric = -1 }] });
        Assert.Equal([(ValidationCode.DuplicateRoute, 1), (ValidationCode.InvalidMetric, 2)], issues.Select(i => (i.Code, i.Index!.Value)));
    }

    [Fact]
    public async Task Adds_the_routes_of_a_profile_and_removes_them_with_the_next_one()
    {
        await ApplyAsync(Profile(_route, _temporary));
        Assert.Equal([_route], Current.StaticRoutes);
        Assert.Equal([_temporary], Current.TemporaryRoutes);
        Assert.Equal(2, _store.Saved.Count);

        await ApplyAsync(Profile(_temporary));
        Assert.Empty(Current.StaticRoutes);
        Assert.Equal([_temporary], Current.TemporaryRoutes);

        await ApplyAsync(new ChangeRequest(InterfaceTarget.Dhcp(), ChangeReason.DhcpEnabled));
        Assert.Empty(Current.TemporaryRoutes);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task Never_removes_or_claims_a_foreign_route()
    {
        var foreign = _route with { Metric = 42 };
        _network.Adapter = TestData.Adapter(TestData.DhcpSnapshot() with { StaticRoutes = [foreign] });

        // The profile contains the same route with another metric; it is left as it is.
        await ApplyAsync(Profile(_route));
        Assert.Equal([foreign], Current.StaticRoutes);
        Assert.Empty(_store.Saved);

        await ApplyAsync(new ChangeRequest(InterfaceTarget.Dhcp(), ChangeReason.DhcpEnabled));
        Assert.Equal([foreign], Current.StaticRoutes);
    }

    [Fact]
    public async Task Replaces_an_own_route_whose_metric_has_changed()
    {
        await ApplyAsync(Profile(_route));
        var changed = _route with { Metric = 5 };
        await ApplyAsync(Profile(changed));
        Assert.Equal([changed], Current.StaticRoutes);
        Assert.Equal([new ManagedRoute(TestData.AdapterId, changed)], _store.Saved);
    }

    [Fact]
    public async Task A_profile_with_only_dns_leaves_own_routes_alone()
    {
        await ApplyAsync(Profile(_route));
        var dnsOnly = TestData.Profile() with { Ipv4 = new Ipv4Settings() };
        await ApplyAsync(ChangeRequest.ForProfile(dnsOnly));
        Assert.Equal([_route], Current.StaticRoutes);
    }

    [Fact]
    public async Task Routes_on_another_interface_are_not_affected()
    {
        await _managed.ReplaceAllAsync([new ManagedRoute(Guid.NewGuid(), _route)]);
        _network.Adapter = TestData.Adapter(TestData.DhcpSnapshot() with { StaticRoutes = [_route] });
        Assert.Empty(_managed.Complete(_network.Adapter, Profile()).RemovedRoutes);
    }

    [Fact]
    public async Task A_failure_undoes_exactly_the_routes_of_the_change()
    {
        var foreignTemporary = new StaticRoute("10.99.0.0/16", "10.0.0.9", 1) { Persistent = false };
        await ApplyAsync(Profile(_temporary));
        _network.Adapter = _network.Adapter with { Configuration = Current with { TemporaryRoutes = [.. Current.TemporaryRoutes, foreignTemporary] } };

        _network.Fails = step => step is SetDnsServersStep { Servers: "9.9.9.9" };
        var next = Profile(_route);
        var status = await ApplyAsync(next with { Target = next.Target with { DnsIpv4Servers = ["9.9.9.9"] } });

        Assert.Equal(OperationStatus.FailedRolledBack, status);
        Assert.Empty(Current.StaticRoutes);
        Assert.Equivalent(new[] { _temporary, foreignTemporary }, Current.TemporaryRoutes, strict: true);
        Assert.Equal([new ManagedRoute(TestData.AdapterId, _temporary)], _store.Saved);
    }

    [Fact]
    public async Task A_route_that_windows_rejects_fails_the_change()
    {
        _network.Fails = step => step is AddRouteStep;
        Assert.Equal(OperationStatus.FailedRolledBack, await ApplyAsync(Profile(_route)));
        Assert.True(Current.Ipv4.DhcpEnabled);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public void Routes_come_after_the_addresses() =>
        Assert.Equal(
            [new SetDhcpStep(false), new AddAddressStep(new("192.168.1.10", 24)), new AddGatewayStep(new("192.168.1.1")), new AddRouteStep(_route), new SetDnsServersStep(false, "192.168.1.1")],
            ConfigurationPlanner.Plan(TestData.DhcpSnapshot(), Profile(_route).Target));

    [Fact]
    public void Normalizes_ipv6_routes() =>
        Assert.Equal(
            new StaticRoute("2001:db8:1::/48", "fe80::1", 1),
            Assert.Single(InterfaceTarget.FromProfile(TestData.Profile() with { Routes = [new("2001:0DB8:0001::/48", "FE80::1", 1)] }).Routes));

    private static ChangeRequest Profile(params StaticRoute[] routes) => ChangeRequest.ForProfile(TestData.Profile() with { Routes = routes });

    /// <summary>The same sequence as in the app, without the helper process in between.</summary>
    private async Task<OperationStatus> ApplyAsync(ChangeRequest change)
    {
        var target = _managed.Complete(_network.Adapter, change);
        InterfaceSnapshot? before = null;
        var result = await new ConfigurationExecutor(_network, _network, new ExecutorTimings { Settle = TimeSpan.Zero, LeaseCheckAttempts = 1 })
            .ApplyAsync(TestData.AdapterId, target, async snapshot =>
            {
                before = snapshot;
                await _managed.ClaimAsync(snapshot, target);
                return true;
            });
        await _managed.ReleaseAsync(before!, target, result.Status);
        return result.Status;
    }
}
