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

    /// <summary>One second, except in tests.</summary>
    public TimeSpan ConfirmationUnit { get; init; } = TimeSpan.FromSeconds(1);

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
            ApplyConfigurationRequest apply => await ApplyAsync(apply, channel).ConfigureAwait(false),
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

    private async Task<OperationResult> ApplyAsync(ApplyConfigurationRequest request, MessageChannel channel)
    {
        InterfaceSnapshot? before = null;
        var result = await executor.ApplyAsync(request.InterfaceGuid, request.Target, async snapshot =>
        {
            before = snapshot;
            return await SaveBackupAsync(channel, snapshot).ConfigureAwait(false);
        }).ConfigureAwait(false);
        if (!result.IsSuccess || before is null || request.ConfirmationSeconds is not { } seconds)
        {
            return result;
        }

        return await WaitForDecisionAsync(channel, seconds).ConfigureAwait(false) switch
        {
            true => result,
            false => await executor.RevertAsync(request.InterfaceGuid, before, request.Target, OperationStatus.RevertedOnRequest, result).ConfigureAwait(false),
            null => await executor.RevertAsync(request.InterfaceGuid, before, request.Target, OperationStatus.RevertedUnconfirmed, result).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// The countdown runs here and not in the app, so the change is undone even if the app crashes or hangs.
    /// </summary>
    /// <returns>The user's decision, or null if none arrived in time or the connection was lost.</returns>
    private async Task<bool?> WaitForDecisionAsync(MessageChannel channel, int seconds)
    {
        try
        {
            using var timeout = new CancellationTokenSource(ConfirmationUnit * seconds);
            await channel.SendAsync<HelperMessage>(new ConfirmationRequired { Seconds = seconds }, timeout.Token).ConfigureAwait(false);
            return await channel.ReceiveAsync<AppMessage>(timeout.Token).ConfigureAwait(false) is ChangeConfirmation confirmation
                ? confirmation.Keep
                : null;
        }
        catch (Exception)
        {
            return null;
        }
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
