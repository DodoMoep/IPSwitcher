using System.Globalization;
using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Storage;

/// <summary>One file per backup. The name starts with the UTC time, so sorting by name sorts by age.</summary>
public sealed class BackupStore(string directory, ILogger<BackupStore> logger, int maxBackups = 200) : IBackupStore
{
    public async Task<IReadOnlyList<ConfigurationBackup>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var backups = new List<ConfigurationBackup>();
        foreach (var path in GetFilesNewestFirst())
        {
            try
            {
                backups.Add(await LoadAsync(path, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception exception) when (exception is IOException or JsonException or NewerSchemaException
                or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "Backup {Path} could not be read", path);
            }
        }

        return backups;
    }

    public async Task SaveAsync(ConfigurationBackup backup, CancellationToken cancellationToken = default)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"{backup.CreatedAt.UtcDateTime:yyyyMMdd'T'HHmmssfff}_{backup.Id:N}.json");
        await new JsonDocumentStore<ConfigurationBackup>(Path.Combine(directory, name), () => backup)
            .SaveAsync(backup, cancellationToken)
            .ConfigureAwait(false);
        RemoveOldest();
    }

    /// <summary>Unlike other documents, a damaged backup stays where it is.</summary>
    private static async Task<ConfigurationBackup> LoadAsync(string path, CancellationToken cancellationToken)
    {
        var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return JsonDocumentStore<ConfigurationBackup>.Parse(path, content, []);
    }

    private void RemoveOldest()
    {
        foreach (var path in GetFilesNewestFirst().Skip(maxBackups))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "Old backup {Path} could not be deleted", path);
            }
        }
    }

    private List<string> GetFilesNewestFirst() => Directory.Exists(directory)
        ? [.. Directory.EnumerateFiles(directory, "*.json").OrderDescending(StringComparer.Ordinal)]
        : [];
}
