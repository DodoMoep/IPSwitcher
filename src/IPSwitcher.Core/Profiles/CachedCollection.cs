using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.Core.Profiles;

/// <summary>Keeps a list in memory and writes every change through to the store.</summary>
public abstract class CachedCollection<T>(IDocumentStore<List<T>> store) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>May be raised on any thread.</summary>
    public event EventHandler? Changed;

    protected IReadOnlyList<T> Items { get; private set; } = [];

    /// <returns>Path of the preserved file if the stored data was unreadable.</returns>
    public async Task<string?> LoadAsync()
    {
        var result = await store.LoadAsync().ConfigureAwait(false);
        Items = result.Value;
        Changed?.Invoke(this, EventArgs.Empty);
        return result.PreservedCorruptFile;
    }

    public Task ReplaceAllAsync(IEnumerable<T> items) => UpdateAsync(list =>
    {
        list.Clear();
        list.AddRange(items);
    });

    public void Dispose()
    {
        _lock.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task UpdateAsync(Action<List<T>> change)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Work on a copy: if saving fails, memory and file stay consistent.
            var updated = Items.ToList();
            change(updated);
            await store.SaveAsync(updated).ConfigureAwait(false);
            Items = updated;
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
