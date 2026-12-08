using System.Text.Json;
using IPSwitcher.Core.Serialization;

namespace IPSwitcher.Core.Scanning;

public enum ScanExportFormat
{
    Csv,
    Json,
    Html,
}

/// <summary>One device in a JSON export. Names and meaning of the fields must stay the same for other programs.</summary>
public sealed record ExportedDevice
{
    public required string Address { get; init; }

    public int? PrefixLength { get; init; }

    public required HostStatus Status { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public string? HostName { get; init; }

    public string? FullName { get; init; }

    public string? MacAddress { get; init; }

    public string? Vendor { get; init; }

    public long? Milliseconds { get; init; }

    public string? NetBiosName { get; init; }

    public string? NetBiosGroup { get; init; }

    public string? MdnsName { get; init; }

    public IReadOnlyList<AnnouncedService> Services { get; init; } = [];

    public PortResults? Ports { get; init; }

    public IReadOnlyList<DetectionMethod> DetectedBy { get; init; } = [];

    public required string InterfaceName { get; init; }

    public DateTimeOffset? FirstSeenAt { get; init; }

    public DateTimeOffset? LastSeenAt { get; init; }

    public DateTimeOffset CheckedAt { get; init; }
}

public sealed record ScanExport
{
    public const string ExpectedKind = "IPSwitcher.Scan";

    public int SchemaVersion { get; init; } = 1;

    public string Kind { get; init; } = ExpectedKind;

    public DateTimeOffset ExportedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public string? Ranges { get; init; }

    public IReadOnlyList<ExportedDevice> Devices { get; init; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, JsonDefaults.Storage);
}
