using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Profiles;

internal static class UniqueName
{
    /// <summary>Returns the name itself if it is free, otherwise "Name (2)", "Name (3)" and so on.</summary>
    public static string Create(string name, IReadOnlyCollection<string> existing)
    {
        var candidate = name;
        for (var number = 2; existing.Contains(candidate, StringComparer.CurrentCultureIgnoreCase); number++)
        {
            var suffix = $" ({number})";
            candidate = name[..Math.Min(name.Length, ProfileValidator.MaxNameLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    public static ValidationCode? Validate(string name, IEnumerable<string> others) => name.Trim() switch
    {
        "" => ValidationCode.NameRequired,
        { Length: > ProfileValidator.MaxNameLength } => ValidationCode.NameTooLong,
        var trimmed when others.Contains(trimmed, StringComparer.CurrentCultureIgnoreCase) => ValidationCode.NameInUse,
        _ => null,
    };
}
