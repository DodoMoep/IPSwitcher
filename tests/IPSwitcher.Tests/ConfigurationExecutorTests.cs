using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class ConfigurationExecutorTests
{
    private readonly FakeNetwork _network = new();
    private readonly List<InterfaceSnapshot> _backups = [];

    [Fact]
    public async Task Applies_and_verifies_a_static_configuration()
    {
        var result = await ApplyAsync(TestData.StaticTarget());

        Assert.Equal(OperationStatus.Succeeded, result.Status);
        Assert.Empty(result.Warnings);
        Assert.Empty(Remaining(TestData.StaticTarget()));
        Assert.True(Assert.Single(_backups).Ipv4.DhcpEnabled);
    }

    [Fact]
    public async Task Changes_nothing_without_a_confirmed_backup()
    {
        var result = await Executor().ApplyAsync(TestData.AdapterId, TestData.StaticTarget(), _ => Task.FromResult(false));
        Assert.Equal((OperationStatus.FailedNothingChanged, OperationErrorCode.BackupFailed), (result.Status, result.Error));

        result = await Executor().ApplyAsync(TestData.AdapterId, TestData.StaticTarget(), _ => throw new IOException("Connection lost"));
        Assert.Equal((OperationStatus.FailedNothingChanged, OperationErrorCode.BackupFailed), (result.Status, result.Error));

        Assert.Empty(_network.Executed);
    }

    [Fact]
    public async Task Rejects_unknown_and_disabled_interfaces()
    {
        var unknown = await Executor().ApplyAsync(Guid.NewGuid(), TestData.StaticTarget(), _ => Task.FromResult(true));
        Assert.Equal(OperationErrorCode.InterfaceNotFound, unknown.Error);

        _network.Adapter = _network.Adapter with { Status = AdapterStatus.Disabled, Configuration = null };
        Assert.Equal(OperationErrorCode.InterfaceDisabled, (await ApplyAsync(TestData.StaticTarget())).Error);
        Assert.Empty(_network.Executed);
    }

    [Theory]
    [InlineData(typeof(SetDhcpStep))]
    [InlineData(typeof(RemoveGatewayStep))]
    [InlineData(typeof(RemoveAddressStep))]
    [InlineData(typeof(AddAddressStep))]
    [InlineData(typeof(AddGatewayStep))]
    [InlineData(typeof(SetDnsServersStep))]
    public async Task Restores_the_previous_state_whichever_step_fails(Type failingStep)
    {
        // Starting from static for steps that remove something, from DHCP for the others.
        var before = failingStep == typeof(SetDhcpStep) ? TestData.DhcpSnapshot() : TestData.StaticSnapshot();
        _network.Adapter = TestData.Adapter(before);
        var failed = false;
        _network.Fails = step => !failed && (failed = step.GetType() == failingStep);

        var result = await ApplyAsync(TestData.StaticTarget());

        Assert.True(failed);
        Assert.Equal((OperationStatus.FailedRolledBack, OperationErrorCode.ChangeFailed), (result.Status, result.Error));
        Assert.Contains(failingStep.Name, result.ErrorDetail, StringComparison.Ordinal);
        Assert.Empty(Remaining(InterfaceTarget.FromSnapshot(before)));
    }

    [Fact]
    public async Task Reports_an_incomplete_rollback()
    {
        _network.Fails = step => step is AddGatewayStep or SetDhcpStep { Enabled: true };
        var result = await ApplyAsync(TestData.StaticTarget());
        Assert.Equal((OperationStatus.FailedRollbackIncomplete, OperationErrorCode.ChangeFailed), (result.Status, result.Error));
    }

    [Fact]
    public async Task Rolls_back_if_windows_ignores_a_setting()
    {
        _network.Ignores = step => step is SetDnsServersStep;
        var result = await ApplyAsync(TestData.StaticTarget());

        Assert.Equal((OperationStatus.FailedRolledBack, OperationErrorCode.VerificationFailed), (result.Status, result.Error));
        Assert.True(_network.Adapter.Configuration!.Ipv4.DhcpEnabled);
    }

    [Fact]
    public async Task Removes_a_lingering_lease()
    {
        _network.LingeringLeaseReads = 2;
        var result = await ApplyAsync(TestData.StaticTarget());

        Assert.True(result.IsSuccess);
        Assert.Contains(_network.Executed, s => s is RemoveAddressStep { Address.Address: "10.0.0.23" });
        Assert.Equal([new("192.168.1.10", 24)], _network.Adapter.Configuration!.Ipv4.StaticAddresses);
    }

    [Fact]
    public async Task Re_creates_static_routes_that_got_lost()
    {
        var before = TestData.StaticSnapshot();
        _network.Adapter = TestData.Adapter(before);

        // Windows drops the route together with the address it depends on.
        _network.Ignores = step =>
        {
            if (step is RemoveAddressStep)
            {
                _network.Adapter = _network.Adapter with { Configuration = _network.Adapter.Configuration! with { StaticRoutes = [] } };
            }

            return false;
        };
        var result = await ApplyAsync(TestData.StaticTarget());

        Assert.True(result.IsSuccess);
        Assert.Equal(before.StaticRoutes, _network.AddedRoutes);
    }

    [Fact]
    public async Task A_route_that_cannot_be_restored_is_only_a_warning()
    {
        _network.Fails = step => step is AddRouteStep;
        var result = await ApplyAsync(TestData.StaticTarget() with { StaticRoutes = [new("10.9.0.0/16", "192.168.1.2", 1)] });

        Assert.True(result.IsSuccess);
        Assert.Equal(new OperationWarning(OperationWarningCode.StaticRouteLost, "10.9.0.0/16"), Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task Existing_routes_are_not_added_again()
    {
        _network.Adapter = TestData.Adapter(TestData.StaticSnapshot());
        Assert.True((await ApplyAsync(TestData.StaticTarget())).IsSuccess);
        Assert.Empty(_network.AddedRoutes);
    }

    [Fact]
    public async Task Reports_an_address_conflict_on_the_network()
    {
        _network.NewAddressState = AddressState.Duplicate;
        var result = await ApplyAsync(TestData.StaticTarget());
        Assert.Equal(new OperationWarning(OperationWarningCode.DuplicateAddress, "192.168.1.10"), Assert.Single(result.Warnings));
    }

    [Theory]
    [InlineData(true, AdapterStatus.Connected, 0)]
    [InlineData(false, AdapterStatus.Connected, 1)]
    [InlineData(false, AdapterStatus.Disconnected, 0)]
    public async Task Warns_about_a_missing_lease_only_while_connected(bool hasServer, AdapterStatus status, int expectedWarnings)
    {
        _network.Adapter = TestData.Adapter(TestData.StaticSnapshot()) with { Status = status };
        _network.HasDhcpServer = hasServer;
        var result = await ApplyAsync(InterfaceTarget.Dhcp());

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedWarnings, result.Warnings.Count(w => w.Code == OperationWarningCode.NoDhcpLease));
    }

    [Fact]
    public async Task Requests_a_lease_after_switching_to_dhcp()
    {
        _network.Adapter = TestData.Adapter(TestData.StaticSnapshot());
        Assert.Empty((await ApplyAsync(InterfaceTarget.Dhcp())).Warnings);
        Assert.Equal(AddressOrigin.Dhcp, Assert.Single(_network.Adapter.Ipv4Addresses).Origin);
    }

    [Fact]
    public async Task Requests_a_lease_after_rolling_back_to_dhcp()
    {
        _network.Fails = step => step is AddGatewayStep;
        Assert.Equal(OperationStatus.FailedRolledBack, (await ApplyAsync(TestData.StaticTarget())).Status);
        Assert.Equal(AddressOrigin.Dhcp, Assert.Single(_network.Adapter.Ipv4Addresses).Origin);
    }

    [Fact]
    public async Task A_backup_restores_the_state_before_a_change()
    {
        var before = TestData.StaticSnapshot();
        _network.Adapter = TestData.Adapter(before);
        Assert.True((await ApplyAsync(InterfaceTarget.Dhcp())).IsSuccess);
        Assert.NotEmpty(Remaining(InterfaceTarget.FromSnapshot(before)));

        Assert.True((await ApplyAsync(InterfaceTarget.FromSnapshot(_backups[0]))).IsSuccess);
        Assert.Empty(Remaining(InterfaceTarget.FromSnapshot(before)));
    }

    private ConfigurationExecutor Executor() =>
        new(_network, _network, new ExecutorTimings { Settle = TimeSpan.Zero, MaxPasses = 4, AddressCheckAttempts = 2, LeaseCheckAttempts = 2 });

    private Task<OperationResult> ApplyAsync(InterfaceTarget target) => Executor().ApplyAsync(TestData.AdapterId, target, snapshot =>
    {
        _backups.Add(snapshot);
        return Task.FromResult(true);
    });

    private IReadOnlyList<ConfigurationStep> Remaining(InterfaceTarget target) => ConfigurationPlanner.Plan(_network.Adapter.Configuration!, target);
}
