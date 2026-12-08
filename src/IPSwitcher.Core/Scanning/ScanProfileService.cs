using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Scanning;

public sealed class ScanProfileService(IDocumentStore<List<ScanProfile>> store, TimeProvider time) : CachedCollection<ScanProfile>(store)
{
    /// <summary>Favorites first.</summary>
    public IReadOnlyList<ScanProfile> Profiles =>
        [.. Items.OrderByDescending(p => p.IsFavorite).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    public ScanProfile? Find(Guid? id) => Items.FirstOrDefault(p => p.Id == id);

    /// <param name="ignoredId">The profile being edited, which may keep its name.</param>
    public ValidationCode? ValidateName(string name, Guid? ignoredId = null) => UniqueName.Validate(name, Items.Where(p => p.Id != ignoredId).Select(p => p.Name));

    public string GetUniqueName(string name) => UniqueName.Create(name, [.. Items.Select(p => p.Name)]);

    /// <summary>Adds the profile or replaces the one with the same ID.</summary>
    /// <exception cref="ArgumentException">The profile is not valid.</exception>
    public Task SaveAsync(ScanProfile profile)
    {
        if (ValidateName(profile.Name, profile.Id) is not null || Normalize(profile) is not { } normalized)
        {
            throw new ArgumentException("The scan profile is not valid.", nameof(profile));
        }

        var now = time.GetUtcNow();
        return UpdateAsync(list =>
        {
            var index = list.FindIndex(p => p.Id == normalized.Id);
            if (index < 0)
            {
                list.Add(normalized with { CreatedAt = now, ModifiedAt = now });
            }
            else
            {
                list[index] = normalized with { CreatedAt = list[index].CreatedAt, ModifiedAt = now, LastUsedAt = list[index].LastUsedAt };
            }
        });
    }

    public Task DeleteAsync(Guid id) => UpdateAsync(list => list.RemoveAll(p => p.Id == id));

    public Task MarkUsedAsync(Guid id) => UpdateAsync(list =>
    {
        var index = list.FindIndex(p => p.Id == id);
        if (index >= 0)
        {
            list[index] = list[index] with { LastUsedAt = time.GetUtcNow() };
        }
    });

    /// <summary>Replaces everything with the content of a backup. Invalid entries are left out.</summary>
    public Task RestoreAsync(IEnumerable<ScanProfile> profiles) =>
        ReplaceAllAsync(profiles.Select(Normalize).OfType<ScanProfile>().Where(p => p.Id != Guid.Empty).DistinctBy(p => p.Id));

    private static ScanProfile? Normalize(ScanProfile profile)
    {
        var name = profile.Name.Trim();
        return name.Length is > 0 and <= ProfileValidator.MaxNameLength && profile.Description.Length <= ProfileValidator.MaxDescriptionLength && profile.Configuration.IsValid
            ? profile with
            {
                Name = name,
                Description = profile.Description.Trim(),
                Configuration = profile.Configuration with { Ranges = profile.Configuration.Ranges.Trim(), Options = profile.Configuration.Options.Sanitize() },
            }
            : null;
    }
}
