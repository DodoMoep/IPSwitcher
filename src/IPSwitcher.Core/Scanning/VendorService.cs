using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.Core.Scanning;

/// <summary>Stored in scanner\vendor-database\vendors.json.</summary>
public sealed record VendorData
{
    /// <summary>Date of the lists according to the server or the files.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>Null if there is no data yet.</summary>
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>Names by prefix in hexadecimal digits.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();
}

/// <param name="PublishedAt">Null if unknown.</param>
public sealed record VendorList(IReadOnlyDictionary<string, string> Names, DateTimeOffset? PublishedAt);

public interface IVendorSource
{
    /// <exception cref="HttpRequestException">The server cannot be reached or refuses the request.</exception>
    /// <exception cref="InvalidDataException">The server sent something else.</exception>
    Task<IReadOnlyList<VendorList>> DownloadAsync(CancellationToken cancellationToken);

    /// <exception cref="IOException">A file cannot be read.</exception>
    /// <exception cref="InvalidDataException">A file is not a vendor list.</exception>
    Task<IReadOnlyList<VendorList>> ReadFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);
}

/// <summary>Finds the manufacturer of a network card, completely offline.</summary>
public sealed class VendorService(IDocumentStore<VendorData> store, IVendorSource source, TimeProvider time) : IDisposable
{
    /// <summary>Holds the large blocks that are divided into MA-M and MA-S; it is not the manufacturer.</summary>
    private const string RegistryName = "IEEE Registration Authority";

    private static readonly int[] _prefixLengths = [9, 7, 6];

    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _isLoaded;

    public VendorData Data { get; private set; } = new();

    /// <summary>Reads the data on first use, because it takes several megabytes of memory.</summary>
    public async Task LoadAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                Data = (await store.LoadAsync().ConfigureAwait(false)).Value;
                _isLoaded = true;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <returns>Null if the manufacturer is not known or the address was not assigned by one.</returns>
    public string? Find(string? macAddress)
    {
        if (MacAddress.GetDigits(macAddress) is not { } digits || MacAddress.IsLocallyAdministered(digits))
        {
            return null;
        }

        var names = Data.Names;
        var name = _prefixLengths.Select(l => names.GetValueOrDefault(digits[..l])).FirstOrDefault(n => n is not null);
        return name == RegistryName ? null : name;
    }

    public async Task UpdateAsync(CancellationToken cancellationToken) =>
        await ReplaceAsync(await source.DownloadAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);

    public async Task ImportAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        await ReplaceAsync(await source.ReadFilesAsync(paths, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);

    public void Dispose() => _lock.Dispose();

    private async Task ReplaceAsync(IReadOnlyList<VendorList> lists)
    {
        await LoadAsync().ConfigureAwait(false);
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var names = new Dictionary<string, string>();
            foreach (var (prefix, name) in lists.SelectMany(l => l.Names))
            {
                names.TryAdd(prefix, name);
            }

            // Somebody who imports only one of the three lists keeps the others.
            var replaced = names.Keys.Select(p => p.Length).ToHashSet();
            foreach (var (prefix, name) in Data.Names.Where(n => !replaced.Contains(n.Key.Length)))
            {
                names.Add(prefix, name);
            }

            var updated = new VendorData { Names = names, PublishedAt = lists.Max(l => l.PublishedAt), UpdatedAt = time.GetUtcNow() };
            await store.SaveAsync(updated, CancellationToken.None).ConfigureAwait(false);
            Data = updated;
        }
        finally
        {
            _lock.Release();
        }
    }
}
