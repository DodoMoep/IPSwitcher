using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.Core.Scanning;

public sealed class ScannerSettingsService(IDocumentStore<ScannerSettings> store) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Raised only if everything was replaced from outside, for example by a backup. May be raised on any thread.</summary>
    public event EventHandler? Replaced;

    public ScannerSettings Current { get; private set; } = new();

    /// <returns>Path of the preserved file if the stored settings were unreadable.</returns>
    public async Task<string?> LoadAsync()
    {
        var result = await store.LoadAsync().ConfigureAwait(false);
        Current = result.Value.Sanitize();
        return result.PreservedCorruptFile;
    }

    public async Task ReplaceAsync(ScannerSettings settings)
    {
        await UpdateAsync(_ => settings).ConfigureAwait(false);
        Replaced?.Invoke(this, EventArgs.Empty);
    }

    public async Task UpdateAsync(Func<ScannerSettings, ScannerSettings> change)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var updated = change(Current).Sanitize();
            if (updated != Current)
            {
                Current = updated;
                await store.SaveAsync(updated).ConfigureAwait(false);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
