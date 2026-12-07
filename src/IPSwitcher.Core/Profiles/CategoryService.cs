using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Profiles;

public sealed class CategoryService(IDocumentStore<List<ProfileCategory>> store, ProfileService profiles)
    : CachedCollection<ProfileCategory>(store)
{
    public IReadOnlyList<ProfileCategory> Categories => Items;

    public string? GetName(Guid? id) => Items.FirstOrDefault(c => c.Id == id)?.Name;

    /// <param name="ignoredId">The category being renamed, which may keep its name.</param>
    public ValidationCode? ValidateName(string name, Guid? ignoredId = null) => name.Trim() switch
    {
        "" => ValidationCode.NameRequired,
        { Length: > ProfileValidator.MaxNameLength } => ValidationCode.NameTooLong,
        var trimmed when Items.Any(c => c.Id != ignoredId && HasName(c, trimmed)) => ValidationCode.NameInUse,
        _ => null,
    };

    public async Task<ProfileCategory> AddAsync(string name)
    {
        ThrowIfInvalid(name, null);
        var category = new ProfileCategory { Name = name.Trim() };
        await UpdateAsync(list => list.Add(category)).ConfigureAwait(false);
        return category;
    }

    public Task RenameAsync(Guid id, string name)
    {
        ThrowIfInvalid(name, id);
        return UpdateAsync(list =>
        {
            var index = list.FindIndex(c => c.Id == id);
            if (index >= 0)
            {
                list[index] = list[index] with { Name = name.Trim() };
            }
        });
    }

    /// <summary>The profiles in the category are kept without one.</summary>
    public async Task DeleteAsync(Guid id)
    {
        await profiles.ClearCategoryAsync(id).ConfigureAwait(false);
        await UpdateAsync(list => list.RemoveAll(c => c.Id == id)).ConfigureAwait(false);
    }

    internal static bool HasName(ProfileCategory category, string name) =>
        category.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase);

    private void ThrowIfInvalid(string name, Guid? id)
    {
        if (ValidateName(name, id) is { } code)
        {
            throw new ArgumentException($"The category name is invalid: {code}", nameof(name));
        }
    }
}
