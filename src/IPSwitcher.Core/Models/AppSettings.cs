namespace IPSwitcher.Core.Models;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

public enum AppLanguage
{
    System,
    German,
    English,
}

public sealed record AppSettings
{
    public AppTheme Theme { get; init; }

    public AppLanguage Language { get; init; }

    public bool ShowVirtualAdapters { get; init; } = true;

    /// <summary>Disabled adapters and adapters whose hardware is missing.</summary>
    public bool ShowInactiveAdapters { get; init; }
}
