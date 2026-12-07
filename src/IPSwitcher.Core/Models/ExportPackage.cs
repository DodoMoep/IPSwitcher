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

    /// <summary>Only contained in a complete backup of the application.</summary>
    public AppSettings? Settings { get; init; }
}
