using System.Globalization;
using System.Resources;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.Localization;

/// <summary>Access to the texts in Strings.resx. Enum values use the key "EnumType_Value".</summary>
public static class Loc
{
    /// <summary>
    /// Null follows Windows. Kept here because CurrentUICulture set in an async method is lost once the method returns.
    /// </summary>
    private static CultureInfo? _culture;

    public static ResourceManager Resources { get; } = new("IPSwitcher.App.Localization.Strings", typeof(Loc).Assembly);

    public static string Get(string key) =>
        Resources.GetString(key, _culture ?? CultureInfo.CurrentUICulture) ?? throw new MissingManifestResourceException($"Missing text '{key}'.");

    public static string Format(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public static string Of(Enum value, params object?[] args) => Format($"{value.GetType().Name}_{value}", args);

    public static void SetLanguage(AppLanguage language) => _culture = language switch
    {
        AppLanguage.German => CultureInfo.GetCultureInfo("de"),
        AppLanguage.English => CultureInfo.GetCultureInfo("en"),
        _ => null,
    };
}
