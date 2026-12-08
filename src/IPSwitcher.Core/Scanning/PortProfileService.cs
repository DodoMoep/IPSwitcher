using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Scanning;

/// <summary>The port profiles of the user, and those that come with the app.</summary>
public sealed class PortProfileService(IDocumentStore<List<PortProfile>> store) : CachedCollection<PortProfile>(store)
{
    /// <summary>The IDs are stored in the settings and must never change. Names are added by the user interface.</summary>
    public static IReadOnlyDictionary<BuiltInPortProfile, PortProfile> BuiltIn { get; } = new Dictionary<BuiltInPortProfile, PortProfile>
    {
        [BuiltInPortProfile.Standard] = Create(1, "22, 80, 443, 445, 3389"),
        [BuiltInPortProfile.WebServer] = Create(2, "80, 443, 8080, 8443"),
        [BuiltInPortProfile.WindowsServer] = Create(3, "135, 139, 445, 3389, 5985, 5986"),
        [BuiltInPortProfile.LinuxServer] = Create(4, "22, 80, 443"),
        [BuiltInPortProfile.Voip] = Create(5, "5060, 5061"),
        [BuiltInPortProfile.Databases] = Create(6, "1433, 3306, 5432, 6379"),
        [BuiltInPortProfile.IpCameras] = Create(7, "80, 443, 554, 8000, 8080"),
        [BuiltInPortProfile.NetworkManagement] = Create(8, "22, 23, 80, 443, 830"),
    };

    public IReadOnlyList<PortProfile> Own => Items;

    /// <param name="ignoredId">The profile being edited, which may keep its name.</param>
    public ValidationCode? ValidateName(string name, Guid? ignoredId = null) => UniqueName.Validate(name, Items.Where(p => p.Id != ignoredId).Select(p => p.Name));

    /// <summary>Adds the profile or replaces the one with the same ID.</summary>
    public Task SaveAsync(PortProfile profile)
    {
        if (ValidateName(profile.Name, profile.Id) is not null || Normalize(profile) is not { } normalized)
        {
            throw new ArgumentException("The port profile is not valid.", nameof(profile));
        }

        return UpdateAsync(list =>
        {
            var index = list.FindIndex(p => p.Id == normalized.Id);
            if (index < 0)
            {
                list.Add(normalized);
            }
            else
            {
                list[index] = normalized;
            }
        });
    }

    public Task DeleteAsync(Guid id) => UpdateAsync(list => list.RemoveAll(p => p.Id == id));

    public string GetUniqueName(string name) => GetUniqueName(name, Items);

    /// <inheritdoc cref="ScanProfileService.RestoreAsync"/>
    public Task RestoreAsync(IEnumerable<PortProfile> profiles) =>
        ReplaceAllAsync(profiles.Select(Normalize).OfType<PortProfile>().Where(p => p.Id != Guid.Empty).DistinctBy(p => p.Id));

    /// <summary>Never changes existing profiles: one that differs from the imported one is kept next to it.</summary>
    /// <returns>Number of added profiles, and of those left out because they exist already or are not valid.</returns>
    public async Task<(int Added, int Skipped)> ImportAsync(IReadOnlyCollection<PortProfile> imported)
    {
        var added = 0;
        await UpdateAsync(list =>
        {
            foreach (var profile in imported)
            {
                if (Normalize(profile) is not { } normalized || list.Any(p => HasName(p, normalized.Name) && p.Ports == normalized.Ports))
                {
                    continue;
                }

                var isTaken = normalized.Id == Guid.Empty || list.Any(p => p.Id == normalized.Id) || BuiltIn.Values.Any(p => p.Id == normalized.Id);
                list.Add(normalized with { Id = isTaken ? Guid.NewGuid() : normalized.Id, Name = GetUniqueName(normalized.Name, list) });
                added++;
            }
        }).ConfigureAwait(false);
        return (added, imported.Count - added);
    }

    private static PortProfile Create(byte number, string ports) =>
        new() { Id = new Guid(0x1B5C4E10, 0x7A52, 0x4D0E, 0x9C, 0x11, 0, 0, 0, 0, 0, number), Ports = ports };

    /// <returns>Null if the name or the ports are not valid.</returns>
    private static PortProfile? Normalize(PortProfile profile)
    {
        var name = profile.Name.Trim();
        return name.Length is > 0 and <= ProfileValidator.MaxNameLength && !name.Any(char.IsControl) && PortList.TryParse(profile.Ports, out var ports, out _)
            ? profile with { Name = name, Ports = PortList.Format(ports) }
            : null;
    }

    private static bool HasName(PortProfile profile, string name) => profile.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase);

    private static string GetUniqueName(string name, IReadOnlyCollection<PortProfile> existing) => UniqueName.Create(name, [.. existing.Select(p => p.Name)]);
}
