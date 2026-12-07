using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.Core.Configuration;

/// <summary>How a profile is applied to an interface.</summary>
public enum ApplyMode
{
    Replace,
    AddAddresses,
    RemoveAddresses,
}

/// <summary>A change as requested by the user, before it is assigned to an interface.</summary>
public sealed record ChangeRequest(InterfaceTarget Target, ChangeReason Reason, NetworkProfile? Profile = null)
{
    public static ChangeRequest ForProfile(NetworkProfile profile, ApplyMode mode = ApplyMode.Replace) => mode switch
    {
        ApplyMode.AddAddresses => new(InterfaceTarget.AddAddressesOf(profile), ChangeReason.AddressesAdded, profile),
        ApplyMode.RemoveAddresses => new(InterfaceTarget.RemoveAddressesOf(profile), ChangeReason.AddressesRemoved, profile),
        _ => new(InterfaceTarget.FromProfile(profile), ChangeReason.ProfileApplied, profile),
    };
}

/// <summary>Asks the user whether to keep a change. See <see cref="IChangeParticipant.ConfirmAsync"/>.</summary>
public delegate Task<bool> ConfirmChange(TimeSpan timeLimit, CancellationToken cancellationToken);

/// <summary>Entry point of the app for all changes. Connects helper, backups, history and profiles.</summary>
public sealed class ChangeService(
    IPrivilegedNetworkClient client,
    IRecordStore<ConfigurationBackup> backups,
    IRecordStore<HistoryEntry> history,
    IDocumentStore<PendingChange> pending,
    ManagedRouteService managedRoutes,
    ProfileService profiles,
    TimeProvider timeProvider)
{
    /// <param name="confirmationSeconds">Null keeps the change without asking.</param>
    public async Task<OperationResult> ApplyAsync(
        NetworkAdapterInfo adapter, ChangeRequest change, int? confirmationSeconds = null, ConfirmChange? confirm = null)
    {
        var target = managedRoutes.Complete(adapter, change);
        var participant = new Participant(snapshot => SaveBackupAsync(snapshot, change, target, confirmationSeconds is not null), confirm);
        var request = new ApplyConfigurationRequest
        {
            InterfaceGuid = adapter.Id,
            Target = target,
            ConfirmationSeconds = confirmationSeconds,
        };
        var result = await client.ExecuteAsync(request, participant).ConfigureAwait(false);

        // With an unknown outcome the marker stays, so that the next start offers to restore the backup.
        if (confirmationSeconds is not null && result.Status is not (OperationStatus.Unknown or OperationStatus.FailedRollbackIncomplete))
        {
            await IgnoreStorageErrorsAsync(() => pending.SaveAsync(new PendingChange())).ConfigureAwait(false);
        }

        if (participant.Backup is { } backup)
        {
            await IgnoreStorageErrorsAsync(() => managedRoutes.ReleaseAsync(backup.Snapshot, target, result.Status)).ConfigureAwait(false);
        }

        await RecordAsync(adapter, change.Reason, change.Profile?.Name, result, participant.Backup).ConfigureAwait(false);
        if (result.IsSuccess && change is { Profile: { } profile, Reason: not ChangeReason.AddressesRemoved })
        {
            await IgnoreStorageErrorsAsync(() => profiles.MarkUsedAsync(profile.Id)).ConfigureAwait(false);
        }

        return result;
    }

    public Task<OperationResult> SetAdapterEnabledAsync(NetworkAdapterInfo adapter, bool enabled) => ExecuteAsync(
        adapter,
        new SetAdapterStateRequest { InterfaceGuid = adapter.Id, Enabled = enabled },
        enabled ? ChangeReason.AdapterEnabled : ChangeReason.AdapterDisabled);

    public Task<OperationResult> RenameAdapterAsync(NetworkAdapterInfo adapter, string newName) =>
        ExecuteAsync(adapter, new RenameAdapterRequest { InterfaceGuid = adapter.Id, NewName = newName }, ChangeReason.AdapterRenamed);

    public Task<OperationResult> RenewDhcpLeaseAsync(NetworkAdapterInfo adapter) =>
        ExecuteAsync(adapter, new RenewDhcpLeaseRequest { InterfaceGuid = adapter.Id }, ChangeReason.LeaseRenewed);

    /// <summary>
    /// Finds a change that was neither confirmed nor undone because the app, the helper or Windows ended unexpectedly.
    /// </summary>
    /// <returns>The backup taken before the change, or null if there is nothing left to restore.</returns>
    public async Task<ConfigurationBackup?> TakeUnresolvedAsync(IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        if ((await pending.LoadAsync().ConfigureAwait(false)).Value.BackupId is not { } id)
        {
            return null;
        }

        var backup = (await backups.LoadAllAsync().ConfigureAwait(false)).FirstOrDefault(b => b.Id == id);
        await IgnoreStorageErrorsAsync(() => pending.SaveAsync(new PendingChange())).ConfigureAwait(false);

        // Usually the helper has already restored the state by itself after losing the connection.
        if (backup?.Snapshot.Interface.FindIn(adapters) is not { Configuration: { } current } adapter)
        {
            return null;
        }

        var restore = managedRoutes.Complete(adapter, new ChangeRequest(InterfaceTarget.FromSnapshot(backup.Snapshot), ChangeReason.Restore));
        return ConfigurationPlanner.Plan(current, restore).Count > 0 ? backup : null;
    }

    private static async Task IgnoreStorageErrorsAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The network change is already done; bookkeeping must not make it look failed. The stores log the cause.
        }
    }

    /// <summary>These operations do not alter the IP configuration, so the helper never asks for a backup.</summary>
    private async Task<OperationResult> ExecuteAsync(NetworkAdapterInfo adapter, HelperRequest request, ChangeReason reason)
    {
        var result = await client.ExecuteAsync(request, new Participant(null, null)).ConfigureAwait(false);
        await RecordAsync(adapter, reason, null, result, null).ConfigureAwait(false);
        return result;
    }

    private async Task<ConfigurationBackup> SaveBackupAsync(
        InterfaceSnapshot snapshot, ChangeRequest change, InterfaceTarget target, bool needsConfirmation)
    {
        var backup = new ConfigurationBackup
        {
            CreatedAt = timeProvider.GetUtcNow(),
            Reason = change.Reason,
            ProfileName = change.Profile?.Name,
            Snapshot = snapshot,
        };
        await backups.SaveAsync(backup).ConfigureAwait(false);
        if (needsConfirmation)
        {
            await pending.SaveAsync(new PendingChange { BackupId = backup.Id }).ConfigureAwait(false);
        }

        await managedRoutes.ClaimAsync(snapshot, target).ConfigureAwait(false);
        return backup;
    }

    private async Task RecordAsync(
        NetworkAdapterInfo adapter, ChangeReason reason, string? profileName, OperationResult result, ConfigurationBackup? backup)
    {
        // Declining the UAC prompt is not an event worth keeping.
        if (result.Error == OperationErrorCode.ElevationDeclined)
        {
            return;
        }

        await IgnoreStorageErrorsAsync(() => history.SaveAsync(new HistoryEntry
        {
            Id = backup?.Id ?? Guid.NewGuid(),
            CreatedAt = backup?.CreatedAt ?? timeProvider.GetUtcNow(),
            Reason = reason,
            ProfileName = profileName,
            Interface = adapter.Identity,
            Before = backup?.Snapshot,
            After = result.FinalState,
            Status = result.Status,
            Error = result.Error,
            ErrorDetail = result.ErrorDetail,
            Warnings = result.Warnings,
        })).ConfigureAwait(false);
    }

    private sealed class Participant(Func<InterfaceSnapshot, Task<ConfigurationBackup>>? save, ConfirmChange? confirm) : IChangeParticipant
    {
        public ConfigurationBackup? Backup { get; private set; }

        public async Task SaveBackupAsync(InterfaceSnapshot snapshot) =>
            Backup = await (save ?? throw new InvalidOperationException("Unexpected backup."))(snapshot).ConfigureAwait(false);

        public Task<bool> ConfirmAsync(TimeSpan timeLimit, CancellationToken cancellationToken) =>
            confirm?.Invoke(timeLimit, cancellationToken) ?? Task.FromResult(false);
    }
}
