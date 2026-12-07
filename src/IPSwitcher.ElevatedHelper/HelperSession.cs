using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;

namespace IPSwitcher.ElevatedHelper;

/// <summary>Receives one request, validates it, executes it and reports the result.</summary>
internal sealed class HelperSession(INetworkReader reader, INetworkWriter writer, ConfigurationExecutor executor)
{
    private const int VerificationAttempts = 20;

    private static readonly TimeSpan _messageTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Pause between two reads while waiting for an adapter change to show up.</summary>
    public TimeSpan VerificationDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    public async Task RunAsync(Stream stream)
    {
        var channel = new MessageChannel(stream);
        OperationResult result;
        try
        {
            result = await ReceiveAsync(channel).ConfigureAwait(false) is HelperRequest request
                ? await ExecuteAsync(request, channel).ConfigureAwait(false)
                : OperationResult.NothingChanged(OperationErrorCode.InvalidRequest, "A request was expected.");
        }
        catch (InvalidDataException exception)
        {
            result = OperationResult.NothingChanged(OperationErrorCode.InvalidRequest, exception.Message);
        }

        await channel.SendAsync<HelperMessage>(new OperationCompleted { Result = result }).ConfigureAwait(false);
    }

    private static async Task<AppMessage> ReceiveAsync(MessageChannel channel)
    {
        using var timeout = new CancellationTokenSource(_messageTimeout);
        return await channel.ReceiveAsync<AppMessage>(timeout.Token).ConfigureAwait(false);
    }

    private async Task<OperationResult> ExecuteAsync(HelperRequest request, MessageChannel channel)
    {
        if (HelperRequestValidator.GetError(request) is { } error)
        {
            return OperationResult.NothingChanged(OperationErrorCode.InvalidRequest, error);
        }

        var id = request.InterfaceGuid;
        return request switch
        {
            ApplyConfigurationRequest apply => await executor
                .ApplyAsync(id, apply.Target, snapshot => SaveBackupAsync(channel, snapshot))
                .ConfigureAwait(false),
            SetAdapterStateRequest state => await ChangeAdapterAsync(
                id,
                () => writer.SetAdapterEnabledAsync(id, state.Enabled),
                a => (a.Status != AdapterStatus.Disabled) == state.Enabled).ConfigureAwait(false),
            RenameAdapterRequest rename => await ChangeAdapterAsync(
                id,
                () => writer.RenameAdapterAsync(id, rename.NewName),
                a => a.Name == rename.NewName).ConfigureAwait(false),
            RenewDhcpLeaseRequest => await ChangeAdapterAsync(
                id,
                () => writer.RenewDhcpLeaseAsync(id),
                _ => true).ConfigureAwait(false),
            _ => OperationResult.NothingChanged(OperationErrorCode.InvalidRequest),
        };
    }

    /// <summary>The app stores the backup, because an elevated process should not write to user directories.</summary>
    private static async Task<bool> SaveBackupAsync(MessageChannel channel, InterfaceSnapshot snapshot)
    {
        await channel.SendAsync<HelperMessage>(new BackupCreated { Snapshot = snapshot }).ConfigureAwait(false);
        return await ReceiveAsync(channel).ConfigureAwait(false) is BackupAcknowledgement { Saved: true };
    }

    private async Task<OperationResult> ChangeAdapterAsync(Guid id, Func<Task> change, Func<NetworkAdapterInfo, bool> isDone)
    {
        try
        {
            if (await reader.GetAdapterAsync(id).ConfigureAwait(false) is null)
            {
                return OperationResult.NothingChanged(OperationErrorCode.InterfaceNotFound);
            }

            await change().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return OperationResult.NothingChanged(OperationErrorCode.ChangeFailed, exception.Message);
        }

        for (var attempt = 0; attempt < VerificationAttempts; attempt++)
        {
            try
            {
                if (await reader.GetAdapterAsync(id).ConfigureAwait(false) is { } adapter && isDone(adapter))
                {
                    return new OperationResult { Status = OperationStatus.Succeeded };
                }
            }
            catch (Exception)
            {
                // Reading can fail briefly while Windows restarts the adapter.
            }

            await Task.Delay(VerificationDelay).ConfigureAwait(false);
        }

        return new OperationResult { Status = OperationStatus.Unknown, Error = OperationErrorCode.VerificationFailed };
    }
}
