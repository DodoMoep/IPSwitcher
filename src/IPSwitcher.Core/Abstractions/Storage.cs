using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Abstractions;

/// <param name="PreservedCorruptFile">Path of the copy if the file was unreadable and defaults are used instead.</param>
public sealed record LoadResult<T>(T Value, string? PreservedCorruptFile = null);

public interface IDocumentStore<T>
{
    /// <exception cref="NewerSchemaException">The file was written by a newer version.</exception>
    Task<LoadResult<T>> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(T value, CancellationToken cancellationToken = default);
}

public interface IBackupStore
{
    /// <summary>Newest first. Unreadable files are skipped.</summary>
    Task<IReadOnlyList<ConfigurationBackup>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(ConfigurationBackup backup, CancellationToken cancellationToken = default);
}

/// <summary>The file was written by a newer version and must not be overwritten.</summary>
public sealed class NewerSchemaException(string path, int version)
    : Exception($"'{path}' uses schema version {version}, which this version of IPSwitcher does not support.");
