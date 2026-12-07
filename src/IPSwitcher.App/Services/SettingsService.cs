using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.Services;

public sealed class SettingsService(IDocumentStore<AppSettings> store) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public event EventHandler? Changed;

    public AppSettings Current { get; private set; } = new();

    /// <returns>Path of the preserved file if the stored settings were unreadable.</returns>
    public async Task<string?> LoadAsync()
    {
        var result = await store.LoadAsync();
        Current = result.Value;
        return result.PreservedCorruptFile;
    }

    public async Task UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        Changed?.Invoke(this, EventArgs.Empty);
        await _lock.WaitAsync();
        try
        {
            await store.SaveAsync(Current);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
