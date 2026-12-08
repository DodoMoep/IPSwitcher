using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Core.Models;

/// <summary>Content of an export file. It consists of data only; nothing in it is ever executed.</summary>
public sealed record ExportPackage
{
    public const string ExpectedKind = "IPSwitcher.Export";

    /// <summary>Tells an export from any other JSON file.</summary>
    public required string Kind { get; init; }

    public DateTimeOffset ExportedAt { get; init; }

    public IReadOnlyList<NetworkProfile> Profiles { get; init; } = [];

    public IReadOnlyList<ProfileCategory> Categories { get; init; } = [];

    /// <summary>Own port profiles of the scanner. They have their own import and export.</summary>
    public IReadOnlyList<PortProfile> PortProfiles { get; init; } = [];

    /// <summary>Only contained in a complete backup, like the following ones.</summary>
    public IReadOnlyList<ScanProfile> ScanProfiles { get; init; } = [];

    public IReadOnlyList<DeviceNote> DeviceNotes { get; init; } = [];

    /// <summary>Null in backups of versions without a scanner.</summary>
    public ScannerSettings? ScannerSettings { get; init; }

    /// <summary>Only contained in a complete backup of the application.</summary>
    public AppSettings? Settings { get; init; }
}
