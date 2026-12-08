using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>Nothing is really changed; the helper is simulated.</summary>
public sealed class ApplyViewModelTests : IDisposable
{
    private static readonly NetworkAdapterInfo _adapter = TestData.Adapter() with { Ipv4Addresses = [new("192.168.1.5", 24, AddressOrigin.Dhcp, AddressState.Active)] };

    private readonly ScannerFixture _fixture = new(_adapter);
    private readonly ManagedRouteService _routes = new(new MemoryDocument<List<ManagedRoute>>([]));
    private readonly SettingsService _settings = new(new MemoryDocument<AppSettings>(new AppSettings()));

    public void Dispose()
    {
        _fixture.Dispose();
        _routes.Dispose();
        _settings.Dispose();
    }

    [Theory]
    [InlineData(OperationStatus.Succeeded, true, 1)]
    [InlineData(OperationStatus.Succeeded, false, 0)]
    [InlineData(OperationStatus.RevertedUnconfirmed, true, 0)]
    public async Task Offers_the_linked_scan_only_after_success(OperationStatus status, bool isLinked, int offers)
    {
        var scan = new ScanProfile { Name = "Cameras" };
        await _fixture.ScanProfiles.SaveAsync(scan);
        var scanner = _fixture.Create();
        using var apply = new ApplyViewModel(
            _fixture.Monitor,
            _fixture.Profiles,
            new ChangeService(
                new FakeClient(status), new MemoryRecords<ConfigurationBackup>(), new MemoryRecords<HistoryEntry>(), new MemoryDocument<PendingChange>(new PendingChange()), _routes, _fixture.Profiles, TimeProvider.System),
            new ConflictAnalyzer(new NoRemoteSession()),
            _routes,
            _settings,
            new ScannerActions(scanner, _fixture.ScanProfiles, _fixture.Ui),
            _fixture.Ui);
        apply.Initialize(ChangeRequest.ForProfile(TestData.Profile() with { ScanProfileId = isLinked ? scan.Id : null }), _adapter.Id);
        Assert.True(apply.ApplyCommand.CanExecute(null));
        await apply.ApplyCommand.ExecuteAsync(null);
        Assert.Equal((offers, offers), (_fixture.Ui.Confirmations.Count, _fixture.Ui.ScannerVisits));
        Assert.Empty(_fixture.Lan.PingTargets);
    }

    private sealed class FakeClient(OperationStatus status) : IPrivilegedNetworkClient
    {
        public async Task<OperationResult> ExecuteAsync(HelperRequest request, IChangeParticipant participant)
        {
            await participant.SaveBackupAsync(TestData.DhcpSnapshot());
            return new() { Status = status };
        }
    }

    private sealed class NoRemoteSession : IRemoteSessionDetector
    {
        public bool MayCarryRemoteSession(NetworkAdapterInfo adapter) => false;
    }
}
