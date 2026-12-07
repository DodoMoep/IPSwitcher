using System.Globalization;
using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Storage;

/// <summary>One file per record. The name starts with the UTC time, so sorting by name sorts by age.</summary>
public sealed class RecordStore<T>(
    string directory, Func<T, (DateTimeOffset CreatedAt, Guid Id)> getKey, int maxRecords, ILogger logger) : IRecordStore<T>
{
    public async Task<IReadOnlyList<T>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var records = new List<T>();
        foreach (var path in GetFilesNewestFirst())
        {
            try
            {
                // Unlike other documents, a damaged record stays where it is.
                var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                records.Add(JsonDocumentStore<T>.Parse(path, content, []));
            }
            catch (Exception exception) when (exception is IOException or JsonException or NewerSchemaException
                or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "{Path} could not be read", path);
            }
        }

        return records;
    }

    public async Task SaveAsync(T record, CancellationToken cancellationToken = default)
    {
        var (createdAt, id) = getKey(record);
        var name = string.Create(CultureInfo.InvariantCulture, $"{createdAt.UtcDateTime:yyyyMMdd'T'HHmmssfff}_{id:N}.json");
        try
        {
            await new JsonDocumentStore<T>(Path.Combine(directory, name), () => record)
                .SaveAsync(record, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "{Name} could not be saved in {Directory}", name, directory);
            throw;
        }

        RemoveOldest();
    }

    private void RemoveOldest()
    {
        foreach (var path in GetFilesNewestFirst().Skip(maxRecords))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "{Path} could not be deleted", path);
            }
        }
    }

    private List<string> GetFilesNewestFirst() => Directory.Exists(directory)
        ? [.. Directory.EnumerateFiles(directory, "*.json").OrderDescending(StringComparer.Ordinal)]
        : [];
}

/// <summary>The collections of records used by the app.</summary>
public static class RecordStores
{
    public static IRecordStore<ConfigurationBackup> Backups(AppPaths paths, ILogger logger, int maxRecords = 200) =>
        new RecordStore<ConfigurationBackup>(paths.Backups, b => (b.CreatedAt, b.Id), maxRecords, logger);

    public static IRecordStore<HistoryEntry> History(AppPaths paths, ILogger logger, int maxRecords = 500) =>
        new RecordStore<HistoryEntry>(paths.History, e => (e.CreatedAt, e.Id), maxRecords, logger);
}
