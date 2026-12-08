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

public enum ProfileSort
{
    Name,
    LastUsed,
    Modified,
}

public sealed record AppSettings
{
    public const int MinConfirmationSeconds = 10;

    public const int MaxConfirmationSeconds = 300;

    public AppTheme Theme { get; init; }

    public AppLanguage Language { get; init; }

    public bool ShowVirtualAdapters { get; init; } = true;

    /// <summary>Disabled adapters and adapters whose hardware is missing.</summary>
    public bool ShowInactiveAdapters { get; init; }

    public ProfileSort ProfileSort { get; init; }

    /// <summary>Undo a change unless it is confirmed in time.</summary>
    public bool ConfirmChanges { get; init; }

    public int ConfirmationSeconds { get; init; } = 30;

    /// <summary>Closing the window keeps the app running in the notification area.</summary>
    public bool CloseToTray { get; init; }

    /// <summary>Look for updates once a day. Off by default: without consent the app does not connect to anything.</summary>
    public bool CheckForUpdates { get; init; }

    /// <summary>Null as long as the user has not decided: then only those who already use a preview are offered others.</summary>
    public bool? IncludePreReleases { get; init; }

    public DateTimeOffset LastUpdateCheck { get; init; }
}
