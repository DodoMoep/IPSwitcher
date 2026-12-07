using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.Tests.Fakes;

internal sealed class MemoryDocument<T>(T initial) : IDocumentStore<T>
{
    public T Saved { get; private set; } = initial;

    public bool Fails { get; set; }

    public Task<LoadResult<T>> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new LoadResult<T>(Saved));

    public Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new IOException("Disk full");
        }

        Saved = value;
        return Task.CompletedTask;
    }
}

internal sealed class MemoryRecords<T> : IRecordStore<T>
{
    public List<T> Records { get; } = [];

    public bool Fails { get; set; }

    public Task<IReadOnlyList<T>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<T>>([.. Records.AsEnumerable().Reverse()]);

    public Task SaveAsync(T record, CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new IOException("Disk full");
        }

        Records.Add(record);
        return Task.CompletedTask;
    }
}
