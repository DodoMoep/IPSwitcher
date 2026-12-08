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

/// <summary>A growing collection of records of which only the newest are kept.</summary>
public interface IRecordStore<T>
{
    /// <summary>Newest first. Unreadable files are skipped.</summary>
    Task<IReadOnlyList<T>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(T record, CancellationToken cancellationToken = default);
}

/// <summary>Reads and writes files for exchanging profiles.</summary>
public interface IPackageFile
{
    /// <exception cref="InvalidDataException">The file is not an IPSwitcher export or is damaged.</exception>
    /// <exception cref="NewerSchemaException">The file was written by a newer version.</exception>
    Task<ExportPackage> ReadAsync(string path, CancellationToken cancellationToken = default);

    Task WriteAsync(string path, ExportPackage package, CancellationToken cancellationToken = default);
}

/// <summary>Writes results for other programs.</summary>
public interface IExportFile
{
    /// <param name="withByteOrderMark">Excel needs it to recognize umlauts.</param>
    Task WriteAsync(string path, string text, bool withByteOrderMark, CancellationToken cancellationToken = default);
}

/// <summary>The file was written by a newer version and must not be overwritten.</summary>
public sealed class NewerSchemaException(string path, int version)
    : Exception($"'{path}' uses schema version {version}, which this version of IPSwitcher does not support.");
