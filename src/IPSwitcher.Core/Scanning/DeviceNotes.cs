using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.Core.Scanning;

/// <summary>What the user wrote about a device. Stored in scanner\device-notes.json.</summary>
public sealed record DeviceNote
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 2000;

    /// <inheritdoc cref="DeviceKey.Get"/>
    public string Key { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public DateTimeOffset ModifiedAt { get; init; }
}

public static class DeviceKey
{
    /// <summary>
    /// The MAC address, because it stays the same if a device gets another IP address. Devices behind a router have only
    /// their IP address, which can belong to another device in another network.
    /// </summary>
    public static string Get(ScanResult result) => MacAddress.IsDevice(result.MacAddress) ? result.MacAddress! : result.Address;

    public static bool IsValid(string key) => MacAddress.IsDevice(key) || Ipv4.TryParse(key, out _);
}

public sealed class DeviceNoteService(IDocumentStore<List<DeviceNote>> store, TimeProvider time) : CachedCollection<DeviceNote>(store)
{
    private (IReadOnlyList<DeviceNote> Notes, Dictionary<string, DeviceNote> ByKey) _index = ([], []);

    public IReadOnlyList<DeviceNote> Notes => Items;

    /// <summary>Called for every address of a scan, therefore through an index.</summary>
    public DeviceNote? Find(ScanResult result)
    {
        var index = _index;
        if (!ReferenceEquals(index.Notes, Items))
        {
            var notes = Items;
            _index = index = (notes, notes.DistinctBy(n => n.Key).ToDictionary(n => n.Key));
        }

        return index.ByKey.GetValueOrDefault(DeviceKey.Get(result));
    }

    /// <summary>A note without any text is removed.</summary>
    public Task SetAsync(string key, string name, string description) => UpdateAsync(list =>
    {
        list.RemoveAll(n => n.Key == key);
        var note = new DeviceNote { Key = key, Name = name.Trim(), Description = description.Trim(), ModifiedAt = time.GetUtcNow() };
        if (!IsValid(note))
        {
            throw new ArgumentException("The note is not valid.", nameof(key));
        }

        if (note.Name.Length + note.Description.Length > 0)
        {
            list.Add(note);
        }
    });

    /// <inheritdoc cref="ScanProfileService.RestoreAsync"/>
    public Task RestoreAsync(IEnumerable<DeviceNote> notes) => ReplaceAllAsync(notes.Where(IsValid).DistinctBy(n => n.Key));

    private static bool IsValid(DeviceNote note) =>
        DeviceKey.IsValid(note.Key) && note.Name.Length <= DeviceNote.MaxNameLength && note.Description.Length <= DeviceNote.MaxDescriptionLength;
}
