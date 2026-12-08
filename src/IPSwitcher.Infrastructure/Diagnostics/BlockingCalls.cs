namespace IPSwitcher.Infrastructure.Diagnostics;

/// <summary>Runs Windows functions that block until a device has answered.</summary>
/// <remarks>
/// Each call gets its own thread, because a scan would otherwise occupy the thread pool that the rest of the app needs.
/// </remarks>
internal static class BlockingCalls
{
    private const int MaxCalls = 256;

    private static readonly SemaphoreSlim _slots = new(MaxCalls, MaxCalls);

    /// <summary>Cancelling ends only the waiting. The call keeps its slot until Windows returns from it.</summary>
    public static async Task<T> RunAsync<T>(Func<T> call, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        var running = Task.Factory.StartNew(
            () =>
            {
                try
                {
                    return call();
                }
                finally
                {
                    _slots.Release();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        return await running.WaitAsync(cancellationToken).ConfigureAwait(false);
    }
}
