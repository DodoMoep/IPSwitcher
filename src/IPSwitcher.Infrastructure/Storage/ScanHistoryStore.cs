using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Scanning;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Storage;

/// <summary>One file per scan. The name starts with the UTC time, so age and order are known without opening it.</summary>
public sealed class ScanHistoryStore(string directory, ILogger<ScanHistoryStore> logger) : IScanHistoryStore
{
    private const string TimeFormat = "yyyyMMdd'T'HHmmssfff";
    private const string Pattern = "*_*.json";

    /// <summary>Runs in the background, because reading many files takes a while even if each is quick.</summary>
    public Task<IReadOnlyList<ScanSummary>> LoadSummariesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<ScanSummary>>(
        async () =>
        {
            var summaries = new List<ScanSummary>();
            foreach (var path in GetFiles().AsEnumerable().Reverse())
            {
                // The results are skipped while reading.
                if (await ReadAsync<ScanSummary>(path, cancellationToken).ConfigureAwait(false) is { } summary)
                {
                    summaries.Add(summary);
                }
            }

            return summaries;
        },
        cancellationToken);

    public async IAsyncEnumerable<ScanRecord> ReadAsync(DateTimeOffset before, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var path in GetFiles().Where(p => GetTime(p) < before))
        {
            // The time in the name is rounded down, so the scan itself has to be asked as well.
            if (await ReadAsync<ScanRecord>(path, cancellationToken).ConfigureAwait(false) is { } record && record.StartedAt < before)
            {
                yield return record.Sanitize();
            }
        }
    }

    public async Task<ScanRecord?> LoadAsync(Guid id, CancellationToken cancellationToken = default) =>
        Find(id) is { } path ? (await ReadAsync<ScanRecord>(path, cancellationToken).ConfigureAwait(false))?.Sanitize() : null;

    public Task SaveAsync(ScanRecord record, CancellationToken cancellationToken = default)
    {
        var name = $"{record.StartedAt.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture)}_{record.Id:N}.json";
        return Task.Run(() => new JsonDocumentStore<ScanRecord>(Path.Combine(directory, name), () => record).SaveAsync(record, cancellationToken), cancellationToken);
    }

    public Task DeleteAsync(IReadOnlyCollection<Guid> ids) => Task.Run(() =>
    {
        foreach (var path in ids.Select(Find).OfType<string>())
        {
            File.Delete(path);
        }
    });

    public Task PruneAsync(int maxCount, DateTimeOffset? oldest) => Task.Run(() =>
    {
        foreach (var path in GetFiles().AsEnumerable().Reverse().Where((p, i) => i >= maxCount || GetTime(p) < oldest))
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
    });

    private static DateTimeOffset? GetTime(string path) =>
        DateTimeOffset.TryParseExact(Path.GetFileName(path).Split('_')[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private string? Find(Guid id) => Directory.Exists(directory) ? Directory.EnumerateFiles(directory, $"*_{id:N}.json").FirstOrDefault() : null;

    /// <summary>Oldest first. Files with other names are not touched.</summary>
    private List<string> GetFiles() => Directory.Exists(directory)
        ? [.. Directory.EnumerateFiles(directory, Pattern).Where(p => GetTime(p) is not null).Order(StringComparer.Ordinal)]
        : [];

    private async Task<T?> ReadAsync<T>(string path, CancellationToken cancellationToken)
        where T : ScanSummary
    {
        try
        {
            return JsonDocumentStore<T>.Parse(path, await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), []);
        }
        catch (Exception exception) when (exception is IOException or JsonException or NewerSchemaException
            or InvalidOperationException or FormatException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "{Path} could not be read", path);
            return null;
        }
    }
}
