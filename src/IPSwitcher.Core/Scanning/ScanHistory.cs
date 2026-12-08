using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Core.Scanning;

/// <summary>A past scan without its results.</summary>
public record ScanSummary
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public DateTimeOffset StartedAt { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>As it was used, with interface, source address and ranges filled in.</summary>
    public ScanConfiguration Configuration { get; init; } = new();

    public int PrefixLength { get; init; }

    public string? ProfileName { get; init; }

    public ScanEnd End { get; init; }

    /// <summary>The addresses that were really checked, which are fewer if the scan was cancelled.</summary>
    public string Checked { get; init; } = string.Empty;

    public int FoundCount { get; init; }
}

/// <summary>A file in scanner\history.</summary>
public sealed record ScanRecord : ScanSummary
{
    /// <summary>
    /// Only addresses about which something is known. All others in <see cref="ScanSummary.Checked"/> did not answer.
    /// </summary>
    public IReadOnlyList<ScanResult> Results { get; init; } = [];

    public static ScanRecord Create(
        DateTimeOffset startedAt, TimeSpan duration, ScanConfiguration configuration, int prefixLength, string? profileName, ScanEnd end, IReadOnlyCollection<ScanResult> results) => new()
    {
        StartedAt = startedAt,
        Duration = duration,
        Configuration = configuration,
        PrefixLength = prefixLength,
        ProfileName = profileName,
        End = end,
        Checked = ScanRanges.Format(ScanRanges.Merge(results.Where(r => r.IsComplete).Select(r => ScanRanges.ToRange(r.Address)).OfType<Ipv4Range>())),
        FoundCount = results.Count(r => r.Status == HostStatus.Reachable),
        Results = [.. results.Where(r => r.Status is HostStatus.Reachable or HostStatus.Failed || r.HostName is not null)],
    };

    /// <summary>The file may have been edited by hand.</summary>
    public ScanRecord Sanitize() => this with
    {
        Configuration = Configuration with { Options = Configuration.Options.Sanitize() },
        Results = [.. Results.Where(r => Ipv4.TryParse(r.Address, out _)).DistinctBy(r => r.Address)],
    };
}

public sealed record KnownDevice(DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

/// <summary>Never keeps more than one scan with its results in memory.</summary>
public interface IScanHistoryStore
{
    /// <summary>Newest first. Unreadable files are skipped.</summary>
    Task<IReadOnlyList<ScanSummary>> LoadSummariesAsync(CancellationToken cancellationToken = default);

    /// <summary>One after the other, oldest first.</summary>
    /// <param name="before">Only scans that started earlier.</param>
    IAsyncEnumerable<ScanRecord> ReadAsync(DateTimeOffset before, CancellationToken cancellationToken = default);

    /// <returns>Null if the scan does not exist any more or cannot be read.</returns>
    Task<ScanRecord?> LoadAsync(Guid id, CancellationToken cancellationToken = default);

    Task SaveAsync(ScanRecord record, CancellationToken cancellationToken = default);

    Task DeleteAsync(IReadOnlyCollection<Guid> ids);

    /// <summary>Deletes what is too old or too much.</summary>
    /// <param name="oldest">Null keeps scans of any age.</param>
    Task PruneAsync(int maxCount, DateTimeOffset? oldest);
}

public sealed class ScanHistoryService(IScanHistoryStore store, ScannerSettingsService settings, TimeProvider time)
{
    public async Task<IReadOnlyList<ScanSummary>> LoadAsync()
    {
        await PruneAsync().ConfigureAwait(false);
        return await store.LoadSummariesAsync().ConfigureAwait(false);
    }

    public Task<ScanRecord?> LoadAsync(Guid id) => Task.Run(() => store.LoadAsync(id));

    public Task DeleteAsync(IReadOnlyCollection<Guid> ids) => store.DeleteAsync(ids);

    /// <returns>False if the user does not want to keep such scans.</returns>
    public async Task<bool> SaveAsync(ScanRecord record)
    {
        if (!settings.Current.SavesScans || (record.End != ScanEnd.Completed && !settings.Current.SavesCancelledScans))
        {
            return false;
        }

        await store.SaveAsync(record).ConfigureAwait(false);
        await PruneAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>When each device was seen in the stored scans, by <see cref="DeviceKey"/>.</summary>
    public Task<IReadOnlyDictionary<string, KnownDevice>> GetKnownDevicesAsync(DateTimeOffset before) => Task.Run(() => ReadKnownDevicesAsync(before));

    private async Task<IReadOnlyDictionary<string, KnownDevice>> ReadKnownDevicesAsync(DateTimeOffset before)
    {
        var known = new Dictionary<string, KnownDevice>();
        await foreach (var record in store.ReadAsync(before).ConfigureAwait(false))
        {
            foreach (var result in record.Results.Where(r => r.Status == HostStatus.Reachable))
            {
                var key = DeviceKey.Get(result);
                known[key] = known.TryGetValue(key, out var device) ? device with { LastSeenAt = result.CheckedAt } : new(result.CheckedAt, result.CheckedAt);
            }
        }

        return known;
    }

    private Task PruneAsync()
    {
        var days = settings.Current.MaxScanAgeDays;
        return store.PruneAsync(settings.Current.MaxScans, days == 0 ? null : time.GetUtcNow().AddDays(-days));
    }
}
