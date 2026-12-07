using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Privileged;

/// <summary>Starts the elevated helper for a single operation and talks to it over a named pipe.</summary>
public sealed class ElevatedHelperClient(string helperPath, ILogger<ElevatedHelperClient> logger) : IPrivilegedNetworkClient
{
    private const int ErrorCancelled = 1223;

    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Longer than the helper needs for a change, a rollback and waiting for a DHCP lease.</summary>
    private static readonly TimeSpan _responseTimeout = TimeSpan.FromMinutes(3);

    public async Task<OperationResult> ExecuteAsync(HelperRequest request, IChangeParticipant participant)
    {
        logger.LogInformation("Requesting {Request:l}", JsonSerializer.Serialize<AppMessage>(request, JsonDefaults.Strict));
        var result = await RunAsync(request, participant).ConfigureAwait(false);
        foreach (var line in result.Log)
        {
            logger.LogInformation("Helper: {Line}", line);
        }

        logger.Log(
            result.IsSuccess ? LogLevel.Information : LogLevel.Error,
            "Result {Status}, error {Error}: {Detail}; warnings {Warnings}",
            result.Status,
            result.Error,
            result.ErrorDetail,
            result.Warnings);
        return result;
    }

    private async Task<OperationResult> RunAsync(HelperRequest request, IChangeParticipant participant)
    {
        if (!File.Exists(helperPath))
        {
            return OperationResult.NothingChanged(OperationErrorCode.HelperUnavailable, helperPath);
        }

        // Once the helper may have started changing something, a lost connection means the outcome is unknown.
        var mayHaveChanged = false;
        try
        {
            var pipeName = $"IPSwitcher-{RandomNumberGenerator.GetHexString(32, lowercase: true)}";
            await using var pipe = CreatePipe(pipeName);

            // Blocks until the user has answered the UAC prompt.
            using var helper = await Task.Run(() => StartHelper(pipeName)).ConfigureAwait(false);
            await ConnectAsync(pipe, helper).ConfigureAwait(false);

            var channel = new MessageChannel(pipe);
            mayHaveChanged = request is not ApplyConfigurationRequest;
            await channel.SendAsync<AppMessage>(request).ConfigureAwait(false);
            while (true)
            {
                switch (await ReceiveAsync(channel).ConfigureAwait(false))
                {
                    case OperationCompleted completed:
                        return completed.Result;
                    case BackupCreated backup:
                        var saved = await TrySaveAsync(backup.Snapshot, participant).ConfigureAwait(false);
                        mayHaveChanged |= saved;
                        await channel.SendAsync<AppMessage>(new BackupAcknowledgement { Saved = saved }).ConfigureAwait(false);
                        break;
                    case ConfirmationRequired confirmation:
                        return await DecideAsync(channel, TimeSpan.FromSeconds(confirmation.Seconds), participant).ConfigureAwait(false);
                }
            }
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == ErrorCancelled)
        {
            return OperationResult.NothingChanged(OperationErrorCode.ElevationDeclined);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Communication with the helper failed");
            return new OperationResult
            {
                Status = mayHaveChanged ? OperationStatus.Unknown : OperationStatus.FailedNothingChanged,
                Error = mayHaveChanged ? OperationErrorCode.HelperConnectionLost : OperationErrorCode.HelperUnavailable,
                ErrorDetail = exception.Message,
            };
        }
    }

    private static async Task<HelperMessage> ReceiveAsync(MessageChannel channel)
    {
        using var timeout = new CancellationTokenSource(_responseTimeout);
        return await channel.ReceiveAsync<HelperMessage>(timeout.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for the user and the helper at the same time: the helper reports the result by itself once the time is up.
    /// </summary>
    internal static async Task<OperationResult> DecideAsync(MessageChannel channel, TimeSpan timeLimit, IChangeParticipant participant)
    {
        using var decided = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(timeLimit + _responseTimeout);
        var completion = channel.ReceiveAsync<HelperMessage>(timeout.Token);
        var decision = participant.ConfirmAsync(timeLimit, decided.Token);
        if (await Task.WhenAny(completion, decision).ConfigureAwait(false) == decision && decision.IsCompletedSuccessfully)
        {
            try
            {
                await channel.SendAsync<AppMessage>(new ChangeConfirmation { Keep = await decision.ConfigureAwait(false) }).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The helper decided at the same moment and may be gone already; its result is still readable.
            }
        }

        // If asking failed, nothing is sent and the helper undoes the change when the time is up.
        var message = await completion.ConfigureAwait(false);
        await decided.CancelAsync().ConfigureAwait(false);
        return message is OperationCompleted completed ? completed.Result : throw new InvalidDataException("Unexpected message.");
    }

    private async Task<bool> TrySaveAsync(InterfaceSnapshot snapshot, IChangeParticipant participant)
    {
        try
        {
            await participant.SaveBackupAsync(snapshot).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The backup could not be saved");
            return false;
        }
    }

    /// <summary>
    /// Administrators need access because the UAC prompt may have been answered with a different account.
    /// </summary>
    private static NamedPipeServerStream CreatePipe(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    private Process StartHelper(string pipeName)
    {
        var start = new ProcessStartInfo(helperPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = string.Create(CultureInfo.InvariantCulture, $"{pipeName} {Environment.ProcessId}"),
            WorkingDirectory = Environment.SystemDirectory,
        };
        return Process.Start(start) ?? throw new InvalidOperationException("The helper did not start.");
    }

    private static async Task ConnectAsync(NamedPipeServerStream pipe, Process helper)
    {
        using var timeout = new CancellationTokenSource(_connectTimeout);
        await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
        if (PipePeer.GetClientProcessId(pipe) != helper.Id)
        {
            throw new InvalidOperationException("An unexpected process connected instead of the helper.");
        }
    }
}
