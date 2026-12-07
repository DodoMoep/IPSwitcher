using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.Core.Configuration;

/// <summary>A change as requested by the user, before it is assigned to an interface.</summary>
public sealed record ChangeRequest(InterfaceTarget Target, ChangeReason Reason, NetworkProfile? Profile = null)
{
    public static ChangeRequest ForProfile(NetworkProfile profile) =>
        new(InterfaceTarget.FromSettings(profile.Ipv4, profile.Dns), ChangeReason.ProfileApplied, profile);
}

/// <summary>Entry point of the app for all changes. Connects helper, backups and profiles.</summary>
public sealed class ChangeService(
    IPrivilegedNetworkClient client,
    IBackupStore backups,
    ProfileService profiles,
    TimeProvider timeProvider)
{
    public async Task<OperationResult> ApplyAsync(Guid interfaceGuid, ChangeRequest change)
    {
        var request = new ApplyConfigurationRequest { InterfaceGuid = interfaceGuid, Target = change.Target };
        var result = await client.ExecuteAsync(request, snapshot => backups.SaveAsync(new ConfigurationBackup
        {
            CreatedAt = timeProvider.GetUtcNow(),
            Reason = change.Reason,
            ProfileName = change.Profile?.Name,
            Snapshot = snapshot,
        })).ConfigureAwait(false);

        if (result.IsSuccess && change.Profile is not null)
        {
            try
            {
                await profiles.MarkUsedAsync(change.Profile.Id).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Only the "last used" time is lost; the network change itself succeeded.
            }
        }

        return result;
    }

    public Task<OperationResult> SetAdapterEnabledAsync(Guid interfaceGuid, bool enabled) =>
        ExecuteWithoutBackupAsync(new SetAdapterStateRequest { InterfaceGuid = interfaceGuid, Enabled = enabled });

    public Task<OperationResult> RenameAdapterAsync(Guid interfaceGuid, string newName) =>
        ExecuteWithoutBackupAsync(new RenameAdapterRequest { InterfaceGuid = interfaceGuid, NewName = newName });

    public Task<OperationResult> RenewDhcpLeaseAsync(Guid interfaceGuid) =>
        ExecuteWithoutBackupAsync(new RenewDhcpLeaseRequest { InterfaceGuid = interfaceGuid });

    /// <summary>These operations do not alter the IP configuration, so the helper never asks for a backup.</summary>
    private Task<OperationResult> ExecuteWithoutBackupAsync(HelperRequest request) =>
        client.ExecuteAsync(request, _ => throw new InvalidOperationException("Unexpected backup."));
}
