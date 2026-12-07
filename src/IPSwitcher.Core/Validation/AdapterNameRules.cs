namespace IPSwitcher.Core.Validation;

public static class AdapterNameRules
{
    /// <summary>Windows rejects connection names containing one of these characters.</summary>
    private const string ForbiddenCharacters = "\\/:*?\"<>|";

    public static bool IsValid(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 255
        && name.Trim() == name
        && !name.Any(c => char.IsControl(c) || ForbiddenCharacters.Contains(c));
}
