using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Scanning;

/// <summary>Everything that has to be chosen for a scan.</summary>
public sealed record ScanConfiguration
{
    /// <summary>Null means whatever is chosen at the moment.</summary>
    public InterfaceIdentity? Interface { get; init; }

    /// <summary>Null or an address the interface no longer has means its first one.</summary>
    public string? SourceAddress { get; init; }

    /// <summary>In the notation of <see cref="ScanRanges"/>; empty means the subnet of the source address.</summary>
    public string Ranges { get; init; } = string.Empty;

    public ScanOptions Options { get; init; } = new();

    /// <summary>The port profile the ports come from; null if they were typed in.</summary>
    public Guid? PortProfileId { get; init; }

    public bool IsValid =>
        (Ranges.Length == 0 || ScanRanges.TryParse(Ranges, out _, out _))
        && (!Options.ChecksPorts || PortList.TryParse(Options.Ports, out _, out _));
}

/// <summary>A scan to be repeated. Stored in scanner\scan-profiles.json.</summary>
public sealed record ScanProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>One of the categories that network profiles use as well.</summary>
    public Guid? CategoryId { get; init; }

    public bool IsFavorite { get; init; }

    public ScanConfiguration Configuration { get; init; } = new();

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ModifiedAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }
}
