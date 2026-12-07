using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Configuration;

public sealed record ExecutorTimings
{
    /// <summary>Pause before reading back, because Windows completes some changes asynchronously.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the plan may be executed again until the state matches.</summary>
    public int MaxPasses { get; init; } = 6;

    public int AddressCheckAttempts { get; init; } = 10;

    public int LeaseCheckAttempts { get; init; } = 30;
}

/// <summary>Applies a target to one interface: back up, change, verify, and undo if anything fails.</summary>
public sealed class ConfigurationExecutor(INetworkReader reader, INetworkWriter writer, ExecutorTimings? timings = null)
{
    private readonly ExecutorTimings _timings = timings ?? new ExecutorTimings();

    /// <param name="saveBackup">Returns true once the snapshot is stored safely. Otherwise nothing is changed.</param>
    /// <remarks>
    /// Cancellation is deliberately not supported after the backup: stopping halfway would leave a broken state.
    /// </remarks>
    public async Task<OperationResult> ApplyAsync(Guid interfaceGuid, InterfaceTarget target, Func<InterfaceSnapshot, Task<bool>> saveBackup)
    {
        InterfaceSnapshot before;
        try
        {
            var adapter = await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false);
            if (adapter is null)
            {
                return OperationResult.NothingChanged(OperationErrorCode.InterfaceNotFound);
            }

            if (adapter.Configuration is null)
            {
                return OperationResult.NothingChanged(OperationErrorCode.InterfaceDisabled);
            }

            before = adapter.Configuration;

            // From here on the target is complete, so it stays the same however often the plan is repeated.
            target = target.Resolve(before);
            if (target.NeedsIpv6 && before.Ipv6 is null)
            {
                return OperationResult.NothingChanged(OperationErrorCode.Ipv6Unavailable);
            }

            if (!await saveBackup(before).ConfigureAwait(false))
            {
                return OperationResult.NothingChanged(OperationErrorCode.BackupFailed);
            }
        }
        catch (Exception exception)
        {
            return OperationResult.NothingChanged(OperationErrorCode.BackupFailed, exception.Message);
        }

        var log = new List<string>();
        try
        {
            await ConvergeAsync(interfaceGuid, target, log).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            log.Add($"Failed: {exception.Message}");
            var error = exception is VerificationException ? OperationErrorCode.VerificationFailed : OperationErrorCode.ChangeFailed;
            var restored = await RestoreAsync(interfaceGuid, before, target, OperationStatus.FailedRolledBack, log).ConfigureAwait(false);
            return restored with { Error = error, ErrorDetail = exception.Message };
        }

        // Routes the user had before must survive as well as those contained in a restored backup.
        var routes = target.StaticRoutes.Union(before.StaticRoutes).Except(target.RemovedRoutes).ToList();
        var warnings = await RestoreRoutesAsync(interfaceGuid, routes, log).ConfigureAwait(false);
        await RequestLeaseAsync(interfaceGuid, target, log).ConfigureAwait(false);
        warnings.AddRange(await CheckEffectAsync(interfaceGuid, target).ConfigureAwait(false));
        return new OperationResult
        {
            Status = OperationStatus.Succeeded,
            Warnings = warnings,
            Log = log,
            FinalState = await ReadStateAsync(interfaceGuid).ConfigureAwait(false),
        };
    }

    /// <summary>Undoes a successful change that was not confirmed.</summary>
    /// <param name="status">Reported if the previous state could be restored.</param>
    public Task<OperationResult> RevertAsync(
        Guid interfaceGuid, InterfaceSnapshot before, InterfaceTarget target, OperationStatus status, OperationResult applied) =>
        RestoreAsync(interfaceGuid, before, target, status, [.. applied.Log]);

    /// <param name="undone">The target being undone; tells which routes were added or removed for it.</param>
    private async Task<OperationResult> RestoreAsync(
        Guid interfaceGuid, InterfaceSnapshot before, InterfaceTarget undone, OperationStatus status, List<string> log)
    {
        var previousRoutes = before.StaticRoutes.Concat(before.TemporaryRoutes.Where(undone.RemovedRoutes.Contains)).ToList();
        var warnings = new List<OperationWarning>();
        try
        {
            log.Add("Rolling back");
            var previous = InterfaceTarget.FromSnapshot(before) with
            {
                RemovedRoutes = undone.GetCreatedRoutes(before),
            };
            await ConvergeAsync(interfaceGuid, previous, log).ConfigureAwait(false);
            warnings = await RestoreRoutesAsync(interfaceGuid, previousRoutes, log).ConfigureAwait(false);
            await RequestLeaseAsync(interfaceGuid, previous, log).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            log.Add($"Rollback failed: {exception.Message}");
            status = OperationStatus.FailedRollbackIncomplete;
        }

        return new OperationResult
        {
            Status = status,
            Warnings = warnings,
            Log = log,
            FinalState = await ReadStateAsync(interfaceGuid).ConfigureAwait(false),
        };
    }

    private async Task<InterfaceSnapshot?> ReadStateAsync(Guid interfaceGuid)
    {
        try
        {
            return (await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false))?.Configuration;
        }
        catch (Exception)
        {
            // Only missing from the history.
            return null;
        }
    }

    /// <summary>Repeats plan and execution until two consecutive reads show the desired state.</summary>
    private async Task ConvergeAsync(Guid interfaceGuid, InterfaceTarget target, List<string> log)
    {
        var passes = 0;
        var confirmed = false;
        while (true)
        {
            var adapter = await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false);
            var configuration = adapter?.Configuration ?? throw new VerificationException("The interface is no longer available.");
            var plan = ConfigurationPlanner.Plan(configuration, target);
            if (plan.Count == 0)
            {
                if (confirmed || passes == 0)
                {
                    return;
                }

                // The DHCP client may still be cleaning up, so one matching read is not enough.
                confirmed = true;
            }
            else
            {
                if (passes++ == _timings.MaxPasses)
                {
                    throw new VerificationException($"The configuration does not match. Remaining: {string.Join("; ", plan)}");
                }

                confirmed = false;
                foreach (var step in plan)
                {
                    log.Add(step.ToString());
                    await writer.ExecuteAsync(interfaceGuid, step).ConfigureAwait(false);
                }
            }

            await Task.Delay(_timings.Settle).ConfigureAwait(false);
        }
    }

    /// <summary>Best effort: a route whose next hop no longer fits must not prevent the switch.</summary>
    private async Task<List<OperationWarning>> RestoreRoutesAsync(Guid interfaceGuid, IReadOnlyList<StaticRoute> wanted, List<string> log)
    {
        var warnings = new List<OperationWarning>();
        if (wanted.Count == 0)
        {
            return warnings;
        }

        InterfaceSnapshot? current;
        try
        {
            current = (await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false))?.Configuration;
        }
        catch (Exception exception)
        {
            log.Add($"Routes could not be checked: {exception.Message}");
            current = null;
        }

        foreach (var route in wanted.Where(r => current?.HasRoute(r) != true))
        {
            try
            {
                log.Add($"Restore {route}");
                await writer.ExecuteAsync(interfaceGuid, new AddRouteStep(route)).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                log.Add($"Route not restored: {exception.Message}");
                warnings.Add(new(OperationWarningCode.StaticRouteLost, route.DestinationPrefix));
            }
        }

        return warnings;
    }

    /// <summary>
    /// Windows does not reliably ask for a lease when DHCP is switched on; the interface can stay on a 169.254 address.
    /// Without a DHCP server the request fails, which <see cref="CheckEffectAsync"/> reports as a missing lease.
    /// </summary>
    private async Task RequestLeaseAsync(Guid interfaceGuid, InterfaceTarget target, List<string> log)
    {
        if (target.Ipv4Mode != Ipv4Mode.Dhcp)
        {
            return;
        }

        try
        {
            var adapter = await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false);
            if (adapter is { IsConnected: true } && !HasLease(adapter))
            {
                log.Add("Request DHCP lease");
                await writer.RenewDhcpLeaseAsync(interfaceGuid).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            log.Add($"No DHCP lease: {exception.Message}");
        }
    }

    /// <summary>Looks for problems that show up only on the network. They are reported but do not undo the change.</summary>
    private async Task<List<OperationWarning>> CheckEffectAsync(Guid interfaceGuid, InterfaceTarget target)
    {
        var warnings = new List<OperationWarning>();
        if (target.Ipv4Mode == Ipv4Mode.Unchanged && target.Ipv6Mode == Ipv6Mode.Unchanged)
        {
            return warnings;
        }

        try
        {
            var expectLease = target.Ipv4Mode == Ipv4Mode.Dhcp;
            var attempts = expectLease ? _timings.LeaseCheckAttempts : _timings.AddressCheckAttempts;
            var adapter = await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false);
            while (adapter is { IsConnected: true } && attempts-- > 0 && IsPending(adapter, expectLease))
            {
                await Task.Delay(_timings.Settle).ConfigureAwait(false);
                adapter = await reader.GetAdapterAsync(interfaceGuid).ConfigureAwait(false);
            }

            if (adapter is not { IsConnected: true })
            {
                return warnings;
            }

            warnings.AddRange(GetStates(adapter)
                .Where(a => a.State == AddressState.Duplicate)
                .Select(a => new OperationWarning(OperationWarningCode.DuplicateAddress, a.Address)));
            if (expectLease && !HasLease(adapter))
            {
                warnings.Add(new(OperationWarningCode.NoDhcpLease));
            }
        }
        catch (Exception)
        {
            // The change itself is already verified; a failing extra check must not turn it into an error.
        }

        return warnings;
    }

    private static bool IsPending(NetworkAdapterInfo adapter, bool expectLease) =>
        (expectLease && !HasLease(adapter)) || GetStates(adapter).Any(a => a.State == AddressState.Tentative);

    private static IEnumerable<(string Address, AddressState State)> GetStates(NetworkAdapterInfo adapter) =>
        adapter.Ipv4Addresses.Select(a => (a.Address, a.State))
            .Concat((adapter.Configuration?.Ipv6?.Addresses ?? []).Select(a => (a.Address, a.State)));

    private static bool HasLease(NetworkAdapterInfo adapter) => adapter.Ipv4Addresses.Any(a => a.Origin == AddressOrigin.Dhcp);

    private sealed class VerificationException(string message) : Exception(message);
}
