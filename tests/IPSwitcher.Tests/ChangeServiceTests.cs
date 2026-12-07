using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class ChangeServiceTests : IDisposable
{
    private readonly FakeClient _client = new();
    private readonly MemoryRecords<ConfigurationBackup> _backups = new();
    private readonly MemoryRecords<HistoryEntry> _history = new();
    private readonly MemoryDocument<PendingChange> _pending = new(new PendingChange());
    private readonly ProfileService _profiles = new(new MemoryDocument<List<NetworkProfile>>([]), TimeProvider.System);
    private readonly ManagedRouteService _routes = new(new MemoryDocument<List<ManagedRoute>>([]));
    private readonly ChangeService _service;

    public ChangeServiceTests() => _service = new ChangeService(_client, _backups, _history, _pending, _routes, _profiles, TimeProvider.System);

    public void Dispose()
    {
        _profiles.Dispose();
        _routes.Dispose();
    }

    [Fact]
    public async Task Records_before_after_and_result()
    {
        var profile = await _profiles.SaveAsync(TestData.Profile());
        _client.Result = _client.Result with { FinalState = TestData.StaticSnapshot(), Warnings = [new(OperationWarningCode.NoDhcpLease)] };
        await _service.ApplyAsync(TestData.Adapter(), ChangeRequest.ForProfile(profile));

        var entry = Assert.Single(_history.Records);
        Assert.Equal(Assert.Single(_backups.Records).Id, entry.Id);
        Assert.Equal((ChangeReason.ProfileApplied, "Customer A", OperationStatus.Succeeded), (entry.Reason, entry.ProfileName, entry.Status));
        Assert.True(entry.Before?.Ipv4.DhcpEnabled);
        Assert.False(entry.After?.Ipv4.DhcpEnabled);
        Assert.Single(entry.Warnings);
        Assert.NotNull(_profiles.Profiles[0].LastUsedAt);
    }

    [Fact]
    public async Task Records_failures_but_not_a_declined_prompt()
    {
        _client.Result = OperationResult.NothingChanged(OperationErrorCode.ElevationDeclined);
        _client.AsksForBackup = false;
        await _service.RenameAdapterAsync(TestData.Adapter(), "New");
        Assert.Empty(_history.Records);

        _client.Result = OperationResult.NothingChanged(OperationErrorCode.ChangeFailed, "Access denied");
        await _service.RenameAdapterAsync(TestData.Adapter(), "New");
        var entry = Assert.Single(_history.Records);
        Assert.Equal((ChangeReason.AdapterRenamed, "Access denied"), (entry.Reason, entry.ErrorDetail));
        Assert.Null(entry.Before);
    }

    [Fact]
    public async Task A_full_disk_does_not_turn_a_successful_change_into_a_failure()
    {
        _history.Fails = true;
        _pending.Fails = true;
        Assert.True((await _service.ApplyAsync(TestData.Adapter(), Change())).IsSuccess);
    }

    [Fact]
    public async Task Without_confirmation_no_marker_is_written()
    {
        _client.OnBackup = () => Assert.Null(_pending.Saved.BackupId);
        await _service.ApplyAsync(TestData.Adapter(), Change());
        Assert.Null(_pending.Saved.BackupId);
    }

    [Theory]
    [InlineData(OperationStatus.Succeeded, false)]
    [InlineData(OperationStatus.RevertedUnconfirmed, false)]
    [InlineData(OperationStatus.FailedRolledBack, false)]
    [InlineData(OperationStatus.FailedRollbackIncomplete, true)]
    [InlineData(OperationStatus.Unknown, true)]
    public async Task The_marker_remains_only_while_the_outcome_is_open(OperationStatus status, bool remains)
    {
        _client.Result = new OperationResult { Status = status };
        _client.OnBackup = () => Assert.NotNull(_pending.Saved.BackupId);
        await _service.ApplyAsync(TestData.Adapter(), Change(), 30, (_, _) => Task.FromResult(true));
        Assert.Equal(remains, _pending.Saved.BackupId is not null);
    }

    [Fact]
    public async Task Offers_the_backup_of_an_unresolved_change_once()
    {
        _client.Result = new OperationResult { Status = OperationStatus.Unknown };
        await _service.ApplyAsync(TestData.Adapter(), Change(), 30);

        var changed = TestData.Adapter(TestData.StaticSnapshot());
        Assert.Equal(_backups.Records[0].Id, (await _service.TakeUnresolvedAsync([changed]))?.Id);
        Assert.Null(await _service.TakeUnresolvedAsync([changed]));
    }

    [Fact]
    public async Task Offers_nothing_if_the_helper_has_already_restored_the_state()
    {
        _client.Result = new OperationResult { Status = OperationStatus.Unknown };
        await _service.ApplyAsync(TestData.Adapter(), Change(), 30);
        Assert.Null(await _service.TakeUnresolvedAsync([TestData.Adapter()]));
    }

    /// <summary>The addresses are back to normal, but a route of the interrupted change is left over.</summary>
    [Fact]
    public async Task Recognizes_routes_left_over_from_an_unresolved_change()
    {
        var route = new StaticRoute("10.20.0.0/16", "192.168.1.254", 256);
        _client.Result = new OperationResult { Status = OperationStatus.Unknown };
        await _service.ApplyAsync(TestData.Adapter(), ChangeRequest.ForProfile(TestData.Profile() with { Routes = [route] }), 30);
        Assert.NotNull(await _service.TakeUnresolvedAsync([TestData.Adapter(TestData.DhcpSnapshot() with { StaticRoutes = [route] })]));
    }

    private static ChangeRequest Change() => new(TestData.StaticTarget(), ChangeReason.ManualChange);

    private sealed class FakeClient : IPrivilegedNetworkClient
    {
        public OperationResult Result { get; set; } = new() { Status = OperationStatus.Succeeded };

        public bool AsksForBackup { get; set; } = true;

        public Action OnBackup { get; set; } = () => { };

        public async Task<OperationResult> ExecuteAsync(HelperRequest request, IChangeParticipant participant)
        {
            if (AsksForBackup)
            {
                try
                {
                    await participant.SaveBackupAsync(TestData.DhcpSnapshot());
                }
                catch (IOException)
                {
                    return OperationResult.NothingChanged(OperationErrorCode.BackupFailed);
                }

                OnBackup();
            }

            return Result;
        }
    }
}
