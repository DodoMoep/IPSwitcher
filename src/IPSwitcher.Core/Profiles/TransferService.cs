using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Profiles;

/// <summary>How to treat imported profiles whose ID already exists.</summary>
public enum ImportConflictMode
{
    Skip,
    Overwrite,
    ImportAsNew,
}

/// <param name="Invalid">Number of profiles that were left out because their content is not valid.</param>
/// <param name="Conflicts">Number of valid profiles that already exist.</param>
public sealed record ImportPreview(IReadOnlyList<NetworkProfile> Profiles, int Invalid, int Conflicts);

public sealed record ImportSummary(int Added, int Overwritten, int Skipped, int Invalid);

/// <summary>Import and export of profiles and categories.</summary>
public sealed class TransferService(ProfileService profiles, CategoryService categories, TimeProvider timeProvider)
{
    /// <summary>Exports the profiles together with the categories they belong to.</summary>
    public ExportPackage Export(IReadOnlyCollection<NetworkProfile> selected)
    {
        var used = selected.Select(p => p.CategoryId).ToHashSet();
        return Create(
            [.. selected.Select(p => p with { LastUsedAt = null })],
            [.. categories.Categories.Where(c => used.Contains(c.Id))]);
    }

    public ExportPackage ExportCategory(ProfileCategory category) =>
        Create([.. profiles.Profiles.Where(p => p.CategoryId == category.Id).Select(p => p with { LastUsedAt = null })], [category]);

    /// <summary>A complete backup: all profiles, all categories and the settings.</summary>
    public ExportPackage ExportAll(AppSettings settings) => Create(profiles.Profiles, categories.Categories) with { Settings = settings };

    public ImportPreview Preview(ExportPackage package)
    {
        var valid = GetValidProfiles(package);
        var existing = profiles.Profiles.Select(p => p.Id).ToHashSet();
        return new(valid, package.Profiles.Count - valid.Count, valid.Count(p => existing.Contains(p.Id)));
    }

    public async Task<ImportSummary> ImportAsync(ExportPackage package, ImportConflictMode mode)
    {
        var valid = GetValidProfiles(package);
        var (mergedCategories, categoryMap) = MergeCategories(package, categories.Categories);
        var merged = profiles.Profiles.ToList();
        int added = 0, overwritten = 0, skipped = 0;
        foreach (var imported in valid)
        {
            var profile = imported with { CategoryId = MapCategory(imported.CategoryId, categoryMap) };
            var index = merged.FindIndex(p => p.Id == profile.Id);
            if (index < 0 || mode == ImportConflictMode.ImportAsNew)
            {
                merged.Add(profile with
                {
                    Id = index < 0 ? profile.Id : Guid.NewGuid(),
                    Name = ProfileService.GetUniqueName(profile.Name, merged),
                });
                added++;
            }
            else if (mode == ImportConflictMode.Overwrite)
            {
                merged[index] = profile with { LastUsedAt = merged[index].LastUsedAt };
                overwritten++;
            }
            else
            {
                skipped++;
            }
        }

        // Categories first: if the second write fails, no profile refers to a category that does not exist.
        await categories.ReplaceAllAsync(mergedCategories).ConfigureAwait(false);
        await profiles.ReplaceAllAsync(merged).ConfigureAwait(false);
        return new(added, overwritten, skipped, package.Profiles.Count - valid.Count);
    }

    /// <summary>Replaces all profiles and categories with those of a complete backup.</summary>
    public async Task RestoreAllAsync(ExportPackage package)
    {
        var (restored, categoryMap) = MergeCategories(package, []);
        await categories.ReplaceAllAsync(restored).ConfigureAwait(false);
        await profiles.ReplaceAllAsync(GetValidProfiles(package)
            .Select(p => p with { CategoryId = MapCategory(p.CategoryId, categoryMap) })).ConfigureAwait(false);
    }

    private static List<NetworkProfile> GetValidProfiles(ExportPackage package) =>
        [.. package.Profiles
            .Where(p => p.Id != Guid.Empty && !ProfileValidator.Validate(p).HasErrors())
            .DistinctBy(p => p.Id)];

    private static Guid? MapCategory(Guid? id, Dictionary<Guid, Guid> map) =>
        id is { } value && map.TryGetValue(value, out var mapped) ? mapped : null;

    /// <summary>A category that exists under the same ID or name is reused instead of being duplicated.</summary>
    private static (List<ProfileCategory> Categories, Dictionary<Guid, Guid> Map) MergeCategories(
        ExportPackage package, IReadOnlyList<ProfileCategory> existing)
    {
        var merged = existing.ToList();
        var map = new Dictionary<Guid, Guid>();
        foreach (var category in package.Categories)
        {
            var name = category.Name.Trim();
            if (category.Id == Guid.Empty || name.Length is 0 or > ProfileValidator.MaxNameLength)
            {
                continue;
            }

            var match = merged.FirstOrDefault(c => c.Id == category.Id) ?? merged.FirstOrDefault(c => CategoryService.HasName(c, name));
            if (match is null)
            {
                match = category with { Name = name };
                merged.Add(match);
            }

            map[category.Id] = match.Id;
        }

        return (merged, map);
    }

    private ExportPackage Create(IReadOnlyList<NetworkProfile> exported, IReadOnlyList<ProfileCategory> exportedCategories) => new()
    {
        Kind = ExportPackage.ExpectedKind,
        ExportedAt = timeProvider.GetUtcNow(),
        Profiles = exported,
        Categories = exportedCategories,
    };
}
